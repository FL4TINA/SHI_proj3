"""가상 적치장 데이터셋(yard_synth_v2, 설명서 v0.4) → COCO JSON + 라벨 검사.

Unity(YardSynthRunner)가 만든 마스크와 표(tables/*.csv)를 읽어
annotations/{split}_coco.json 을 만들고, 데이터 설명서 9장 체크리스트 중 자동으로 볼 수 있는 것을 검사한다.

    python tools/yard_synth/to_coco.py data/yard_synth_v2

COCO:
  category 1 block         인스턴스 마스크에서. segmentation = 압축 안 한 RLE (보이는 부분), area = 마스크 픽셀 수
  category 2 storage_area  zones.csv 구역 폴리곤 (블록에 가려진 부분까지 포함한 구역 전체 경계)
  annotation id = 이미지 번호 × 100 + instance_id (설명서 예시 12307 = 123 × 100 + 7), 구역은 10,000,000 + 이미지 번호 × 100 + 구역 순번
"""
import csv
import json
import sys
from collections import defaultdict
from pathlib import Path

import numpy as np
from PIL import Image

SPLITS = ["train", "val", "test", "test_ood"]
CLASS_NAMES = ["background", "storage_free", "block", "road", "equipment", "aisle", "no_storage"]
CLASSES = set(range(len(CLASS_NAMES)))


def read_csv(path):
    with open(path, encoding="utf-8", newline="") as f:
        return list(csv.DictReader(f))


def rle(binary):
    """COCO 압축 안 한 RLE: 열 우선(column-major) 순서, 0부터 시작하는 길이 목록"""
    flat = binary.flatten(order="F").astype(np.uint8)
    if flat.size == 0:
        return []
    edges = np.flatnonzero(np.diff(flat)) + 1
    bounds = np.concatenate(([0], edges, [flat.size]))
    counts = np.diff(bounds).tolist()
    if flat[0] == 1:
        counts = [0] + counts
    return counts


def inside(pt, poly):
    """점이 다각형 안인가 (반직선 교차)"""
    x, y = pt
    c = False
    for i in range(len(poly)):
        x1, y1 = poly[i]
        x2, y2 = poly[i - 1]
        if (y1 > y) != (y2 > y) and x < (x2 - x1) * (y - y1) / (y2 - y1) + x1:
            c = not c
    return c


def zone_alignment(sem, pts):
    """구역 폴리곤 안쪽 격자점 중 마스크에서 구역 클래스(빈 공간·블록·장비·통로·금지)인 비율. 위아래가 뒤집히면 크게 떨어진다"""
    return class_alignment(sem, pts, (1, 2, 4, 5, 6))


def class_alignment(sem, pts, classes):
    """폴리곤 안쪽 격자점 중 마스크 값이 classes에 드는 비율 (이미지 밖 점은 뺀다)"""
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    h, w = sem.shape
    hits = total = 0
    for gx in np.linspace(min(xs), max(xs), 12)[1:-1]:
        for gy in np.linspace(min(ys), max(ys), 12)[1:-1]:
            if not inside((gx, gy), pts):
                continue
            xi, yi = int(gx), int(gy)
            if not (0 <= xi < w and 0 <= yi < h):
                continue
            total += 1
            hits += sem[yi, xi] in classes
    return hits / total if total else 1.0


def px_to_yard(u, v, img):
    """설명서 v0.4 식: 픽셀 (u, v) → 적치장 좌표 (m)"""
    g = float(img["gsd_cm_per_px"]) / 100.0
    th = np.radians(float(img["cam_yaw_deg"]))
    dx = (u - int(img["width"]) / 2) * g
    dy = (int(img["height"]) / 2 - v) * g
    return (float(img["cam_x_m"]) + dx * np.cos(th) - dy * np.sin(th),
            float(img["cam_y_m"]) + dx * np.sin(th) + dy * np.cos(th))


def poly_area(pts):
    x = np.array([p[0] for p in pts])
    y = np.array([p[1] for p in pts])
    return float(abs(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1))) / 2)


def main(root):
    root = Path(root)
    tables = root / "tables"
    images = read_csv(tables / "images.csv")
    blocks_by_img = defaultdict(list)
    for b in read_csv(tables / "blocks.csv"):
        blocks_by_img[b["image_id"]].append(b)
    zones_by_img = defaultdict(list)
    for z in read_csv(tables / "zones.csv"):
        zones_by_img[z["image_id"]].append(z)
    logs_by_img = defaultdict(list)
    for lg in read_csv(tables / "transport_log.csv"):
        logs_by_img[lg["image_id"]].append(lg)

    problems = []
    area_err = []          # 가림 없는 블록: (마스크 면적 − 실제 면적) / 실제 면적
    occ_err = []           # 구역 적치율: 표 값 − (적치 ÷ 전체) 재계산
    sem_hist = np.zeros(len(CLASS_NAMES), dtype=np.int64)
    coord_err = []         # 구역 꼭짓점: 픽셀 → 식으로 바꾼 m vs zone_polygon_m
    center_err = []        # 가림 없는 사각 블록: 마스크 박스 가운데 → m vs (x_m, y_m)
    log_err = []           # 운반 기록 위치 vs 정답 위치
    n_blocks_total = n_logs_total = 0
    dims_bad = 0
    images_by_id = {r["image_id"]: r for r in images}
    (root / "annotations").mkdir(exist_ok=True)

    for split in SPLITS:
        rows = [r for r in images if r["split"] == split]
        if not rows:
            continue
        coco = {
            "info": {"description": "yard_synth_v2 " + split},
            "images": [],
            "annotations": [],
            "categories": [{"id": 1, "name": "block"}, {"id": 2, "name": "storage_area"}],
        }
        for r in rows:
            iid = r["image_id"]
            num = int(iid)
            w, h = int(r["width"]), int(r["height"])
            gsd = float(r["gsd_cm_per_px"]) / 100.0
            coco["images"].append({"id": num, "file_name": f"{iid}.png", "width": w, "height": h})

            inst = np.array(Image.open(root / split / "instance_masks" / f"{iid}.png"))
            sem = np.array(Image.open(root / split / "semantic_masks" / f"{iid}.png"))
            if inst.shape != (h, w) or sem.shape != (h, w):
                problems.append(f"{iid}: 마스크 크기 {inst.shape} / {sem.shape}")
                continue

            # 의미 분할: 0 ~ 4 밖의 값이 있으면 오류
            vals = set(np.unique(sem).tolist())
            if not vals <= CLASSES:
                problems.append(f"{iid}: 의미 분할에 모르는 값 {sorted(vals - CLASSES)}")
            sem_hist += np.bincount(sem.ravel(), minlength=len(CLASS_NAMES))[:len(CLASS_NAMES)]

            # 인스턴스: 마스크에 있는 id가 모두 blocks.csv에 있고, 픽셀 수·박스가 표와 같은지
            ids, counts = np.unique(inst, return_counts=True)
            mask_count = dict(zip(ids.tolist(), counts.tolist()))
            rows_b = {int(b["instance_id"]): b for b in blocks_by_img[iid]}
            extra = set(mask_count) - {0} - set(rows_b)
            if extra:
                problems.append(f"{iid}: 표에 없는 instance_id {sorted(extra)}")
            # 블록 픽셀은 의미 분할에서도 block(2)이어야 한다
            if np.any((inst > 0) != (sem == 2)):
                problems.append(f"{iid}: 인스턴스 마스크와 의미 분할의 블록 픽셀이 다름 ({int(np.sum((inst > 0) != (sem == 2)))} px)")

            for k, b in rows_b.items():
                px = int(b["mask_area_px"])
                if mask_count.get(k, 0) != px:
                    problems.append(f"{iid}_B{k:02d}: mask_area_px {px} ≠ 마스크 {mask_count.get(k, 0)}")
                if px == 0:
                    continue
                if float(b["occluded_ratio"]) == 0.0:
                    true_a = float(b["footprint_area_m2"])
                    area_err.append((px * gsd * gsd - true_a) / true_a)
                binary = inst == k
                ys, xs = np.nonzero(binary)
                bbox = [int(xs.min()), int(ys.min()), int(xs.max() - xs.min() + 1), int(ys.max() - ys.min() + 1)]
                if b["outline"] == "rect" and float(b["occluded_ratio"]) == 0.0:
                    cx, cy = px_to_yard(bbox[0] + bbox[2] / 2, bbox[1] + bbox[3] / 2, r)
                    center_err.append(np.hypot(cx - float(b["x_m"]), cy - float(b["y_m"])))
                if bbox != [int(b["bbox_x"]), int(b["bbox_y"]), int(b["bbox_w"]), int(b["bbox_h"])]:
                    problems.append(f"{iid}_B{k:02d}: 박스가 표와 다름 {bbox}")
                coco["annotations"].append({
                    "id": num * 100 + k,
                    "image_id": num,
                    "category_id": 1,
                    "bbox": bbox,
                    "segmentation": {"size": [h, w], "counts": rle(binary)},
                    "area": px,
                    "iscrowd": 0,
                    "block_id": b["block_id"],
                })

            # 블록 치수 범위 (상부구조는 높이 범위 밖이 정상)
            for b in rows_b.values():
                L, W, H = float(b["length_m"]), float(b["width_m"]), float(b["height_m"])
                if not (11.99 <= L <= 20.01 and 9.99 <= W <= 16.01 and W <= L + 0.01) or (b["block_type"] != "superstructure" and not 1.99 <= H <= 5.01):
                    dims_bad += 1
            # 운반 기록: 같은 장면 블록과 (호선, 번호)로 연결, 위치 오차
            truth = {(b["ship_id"], b["block_no"]): b for b in rows_b.values()}
            n_blocks_total += len(rows_b)
            for lg in logs_by_img[iid]:
                n_logs_total += 1
                b = truth.get((lg["ship_id"], lg["block_no"]))
                if b is None:
                    problems.append(f"{lg['log_id']}: blocks.csv에 없는 블록 {lg['ship_id']} {lg['block_no']}")
                    continue
                log_err.append(np.hypot(float(lg["x_m"]) - float(b["x_m"]), float(lg["y_m"]) - float(b["y_m"])))

            for zi, z in enumerate(zones_by_img[iid]):
                pts = json.loads(z["zone_polygon_px"])
                pts_m = json.loads(z["zone_polygon_m"])
                for (u, v), (xm, ym) in zip(pts, pts_m):
                    x, y = px_to_yard(u, v, r)
                    coord_err.append(np.hypot(x - xm, y - ym))
                # 통로·금지 구역 안쪽은 마스크에서 그 클래스(또는 그 위의 장비)
                for key, cls in (("aisle_polygons_px", 5), ("no_storage_polygons_px", 6)):
                    for poly in json.loads(z[key]):
                        a = class_alignment(sem, poly, (cls, 4))
                        if a < 0.95:
                            problems.append(f"{iid} 구역 {z['zone_id']} {key}: 안쪽의 {a * 100:.0f}%만 클래스 {cls}")
                # 면적 관계: 적치 가능 = 전체 − 통로 − 금지, 빈 = 적치 가능 − 적치, 적치율 = 적치 ÷ 적치 가능
                za, aa, na = float(z["zone_area_m2"]), float(z["aisle_area_m2"]), float(z["no_storage_area_m2"])
                st, oc, fr = float(z["storable_area_m2"]), float(z["occupied_area_m2"]), float(z["free_area_m2"])
                if abs(za - aa - na - st) > 0.05 or abs(st - oc - fr) > 0.05:
                    problems.append(f"{iid} 구역 {z['zone_id']}: 면적 관계가 안 맞음")
                align = zone_alignment(sem, pts)
                if align < 0.95:
                    problems.append(f"{iid} 구역 {z['zone_id']}: 폴리곤 안쪽의 {align * 100:.0f}%만 마스크와 맞음 (위아래 뒤집힘?)")
                xs = [p[0] for p in pts]
                ys = [p[1] for p in pts]
                occ_err.append(float(z["occupancy_rate"]) - oc / st)
                coco["annotations"].append({
                    "id": 10_000_000 + num * 100 + zi,
                    "image_id": num,
                    "category_id": 2,
                    "bbox": [min(xs), min(ys), max(xs) - min(xs), max(ys) - min(ys)],
                    "segmentation": [[c for p in pts for c in p]],
                    "area": poly_area(pts),
                    "iscrowd": 0,
                    "zone_id": z["zone_id"],
                })

        out = root / "annotations" / f"{split}_coco.json"
        out.write_text(json.dumps(coco), encoding="utf-8")
        n_blocks = sum(1 for a in coco["annotations"] if a["category_id"] == 1)
        print(f"{split}: 이미지 {len(rows)} · 블록 주석 {n_blocks} → {out}")

    print()
    if area_err:
        e = np.abs(np.array(area_err))
        print(f"면적 검산 (가림 없는 블록 {len(e)}개, 마스크 px × GSD² vs footprint): 평균 {e.mean() * 100:.2f}% · 95% {np.percentile(e, 95) * 100:.2f}% · 최대 {e.max() * 100:.2f}%")
    if occ_err:
        print(f"구역 적치율 재계산 차이 최대 {np.max(np.abs(occ_err)):.5f}")
    tot = sem_hist.sum()
    if tot:
        print("의미 분할 픽셀 비율: " + " · ".join(f"{n} {c / tot * 100:.1f}%" for n, c in zip(CLASS_NAMES, sem_hist)))
    if coord_err:
        print(f"좌표 식 검산 (구역 꼭짓점 {len(coord_err)}개, 픽셀 → m vs zone_polygon_m): 평균 {np.mean(coord_err):.3f} m · 최대 {np.max(coord_err):.3f} m")
        if np.max(coord_err) > 1.0:
            problems.append(f"픽셀 → 적치장 좌표 식 오차가 큼 (최대 {np.max(coord_err):.2f} m)")
    if center_err:
        print(f"블록 위치 검산 (가림 없는 사각 블록 {len(center_err)}개, 박스 가운데 → m vs x_m, y_m): 평균 {np.mean(center_err):.3f} m · 95% {np.percentile(center_err, 95):.3f} m")
    if log_err:
        print(f"운반 기록 위치 오차: 평균 {np.mean(log_err):.2f} m · 95% {np.percentile(log_err, 95):.2f} m · 3 m 넘음 {np.mean(np.array(log_err) > 3) * 100:.1f}% · 기록 누락 {(1 - n_logs_total / max(1, n_blocks_total)) * 100:.1f}%")
    print(f"블록 치수 범위 밖 {dims_bad}개")
    if dims_bad:
        problems.append(f"블록 치수 범위 밖 {dims_bad}개")
    n_img = len(images)
    if n_img:
        crane = sum(1 for r in images if "crane" in r["equipment"]) / n_img
        extreme = sum(1 for r in images if r["extreme_condition"]) / n_img
        ref = sum(1 for r in images if r["split"] == "train" and r["layout_type"] == "reference") / max(1, sum(1 for r in images if r["split"] == "train"))
        print(f"크레인 장면 {crane * 100:.1f}% (≤ 5%) · 극단 조건 {extreme * 100:.1f}% (≤ 10%) · train 기준 적치장 {ref * 100:.1f}% (약 20%)")
        if n_img >= 200 and (crane > 0.05 or extreme > 0.10):
            problems.append("크레인 또는 극단 조건 비율이 설명서 기준을 넘음")
    print(f"문제 {len(problems)}건")
    for p in problems[:30]:
        print("  " + p)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1] if len(sys.argv) > 1 else "data/yard_synth_v2"))
