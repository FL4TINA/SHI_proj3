"""Unity 없이 대시보드를 확인하기 위한 '연결 테스트용' 가짜 데이터 넣기.

    python tools/seed_demo.py                 # http://localhost:8000
    python tools/seed_demo.py http://host:8000

실험 4가지(칸/면적 × 기존/우리)를 흉내 내 API로 보낸다. 숫자는 무작위이며 실제 결과가 아님.
이름에 [데모]가 붙어 있으니 확인 후 대시보드나 DELETE /api/runs/{id} 로 지우면 된다.
"""
import io
import json
import random
import sys
import urllib.request
import uuid

from PIL import Image, ImageDraw

BASE = (sys.argv[1] if len(sys.argv) > 1 else "http://localhost:8000").rstrip("/")
YARDS = ["정규-서쪽", "정규-동쪽1", "정규-동쪽2", "임시"]
VIEW_W, VIEW_H, PX = 120.0, 80.0, 8  # 120 x 80 m, 1 m = 8 px


def post_json(path, body):
    req = urllib.request.Request(BASE + path, json.dumps(body).encode(), {"Content-Type": "application/json"})
    return json.load(urllib.request.urlopen(req))


def post_form(path, fields, png):
    b = uuid.uuid4().hex
    parts = []
    for k, v in fields.items():
        parts.append(f'--{b}\r\nContent-Disposition: form-data; name="{k}"\r\n\r\n{v}\r\n'.encode())
    parts.append(f'--{b}\r\nContent-Disposition: form-data; name="image"; filename="d.png"\r\nContent-Type: image/png\r\n\r\n'.encode() + png + b"\r\n")
    parts.append(f"--{b}--\r\n".encode())
    req = urllib.request.Request(BASE + path, b"".join(parts), {"Content-Type": f"multipart/form-data; boundary={b}"})
    return json.load(urllib.request.urlopen(req))


def drone_png(blocks):
    img = Image.new("RGB", (int(VIEW_W * PX), int(VIEW_H * PX)), (118, 122, 120))
    d = ImageDraw.Draw(img)
    for x, z, w, l in blocks:  # 월드 중심 좌표 → 픽셀 (카메라 중심 0,0)
        left = (x - w / 2 + VIEW_W / 2) * PX
        top = (VIEW_H / 2 - (z + l / 2)) * PX
        d.rectangle([left, top, left + w * PX - 1, top + l * PX - 1], fill=(196, 92, 52), outline=(60, 40, 30))
    buf = io.BytesIO()
    img.save(buf, "PNG")
    return buf.getvalue()


def main():
    rnd = random.Random(7)
    for mode, rule, quality in [("grid", "baseline", 1.0), ("grid", "ours", 0.75), ("area", "baseline", 0.9), ("area", "ours", 0.6)]:
        run = post_json("/api/runs", {"name": f"[데모] {mode}-{rule}", "placement_mode": mode, "rule": rule, "seed": 7, "sim_days": 30})
        rid, placed, n = run["id"], [], 0
        for day in range(1, 31):
            for _ in range(rnd.randint(0, 2)):
                n += 1
                w, l = rnd.choice([(12, 8), (16, 10), (20, 14), (10, 10)])
                p = post_form("/api/predict", {"view_width_m": VIEW_W, "view_height_m": VIEW_H, "block_width_m": w,
                                               "block_length_m": l, "run_id": rid, "sim_day": day, "block_id": f"B{n:03d}"},
                              drone_png([b[1:] for b in placed]))
                if not p["candidates"]:
                    continue
                c = p["candidates"][0 if rule == "ours" else min(len(p["candidates"]) - 1, rnd.randint(0, 4))]
                post_json(f"/api/runs/{rid}/placements", {"items": [{
                    "sim_day": day, "block_id": f"B{n:03d}", "yard": rnd.choice(YARDS[:3]) if rnd.random() > 0.1 else "임시",
                    "x": c["x"], "z": c["z"], "width": c["width"], "length": c["length"], "rotated": c["rotated"],
                    "prediction_id": p["prediction_id"], "candidate_rank": c["rank"]}]})
                placed.append((f"B{n:03d}", c["x"], c["z"], c["width"], c["length"]))
            if placed and rnd.random() < 0.35:  # 반출
                bid = placed.pop(0)[0]
                post_json(f"/api/runs/{rid}/departures", {"items": [{"block_id": bid, "sim_day": day}]})
            temp = rnd.randint(0, 2) if quality > 0.8 else rnd.randint(0, 1)
            wait = 1 if rnd.random() < 0.08 * quality else 0
            post_json(f"/api/runs/{rid}/metrics", {"items": [{
                "sim_day": day, "blocks_in_yard": len(placed),
                "utilization": min(1, sum(b[3] * b[4] for b in placed) / (VIEW_W * VIEW_H)),
                "temp_yard_blocks": temp, "paint_wait_blocks": wait, "penalty": temp + 10 * wait,
                "rehandles": int(rnd.random() < 0.3 * quality) * rnd.randint(1, 2),
                "distance_m": round(rnd.uniform(300, 600) * quality, 1)}]})
        post_json(f"/api/runs/{rid}/finish", {"last_sim_day": 30})
        print(f"run #{rid} {mode}-{rule}: 블록 {n}개")


if __name__ == "__main__":
    main()
