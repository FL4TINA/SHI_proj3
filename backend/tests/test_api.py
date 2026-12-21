"""SQLite로 API 전체 흐름 확인:  cd backend && pytest -q"""
import io
import os
import tempfile

import numpy as np
from PIL import Image, ImageDraw

_tmp = tempfile.mkdtemp()
os.environ["DATABASE_URL"] = f"sqlite:///{_tmp}/test.db"
os.environ["IMAGE_DIR"] = f"{_tmp}/images"
os.environ.setdefault("MODEL_PATH", f"{_tmp}/none.keras")

from fastapi.testclient import TestClient  # noqa: E402

from app.candidates import find_candidates  # noqa: E402
from app.main import app  # noqa: E402


def _yard_png() -> bytes:
    """100x60 m 적치장, 1 px = 0.5 m. 왼쪽 위에 블록 하나(20x10 m)."""
    img = Image.new("RGB", (200, 120), (120, 120, 120))
    d = ImageDraw.Draw(img)
    d.rectangle([0, 0, 39, 19], fill=(200, 60, 40))
    buf = io.BytesIO()
    img.save(buf, "PNG")
    return buf.getvalue()


def test_candidate_search_hugs_existing_block():
    mask = np.ones((60, 100), np.float32)
    mask[0:10, 0:20] = 0  # 기존 블록
    cands, free_area, ratio = find_candidates(
        mask, view_w=100, view_h=60, center_x=0, center_z=0, block_w=10, block_l=10, top_k=3
    )
    assert free_area == 100 * 60 - 200
    assert len(cands) == 3
    best = cands[0]
    # 가장 좋은 자리는 기존 블록 옆 구석 (경계 + 블록에 붙음)
    assert best["score"] > 0.5
    for c in cands:  # 기존 블록과 겹치지 않음 (월드 좌표: 왼쪽 위 = (-50, +30))
        left, top = c["x"] - c["width"] / 2 + 50, 30 - (c["z"] + c["length"] / 2)
        assert not (left < 20 and top < 10)


def test_full_flow():
    with TestClient(app) as client:
        assert client.get("/api/health").json()["ok"]
        assert client.get("/api/model").json()["mode"] == "heuristic"

        run = client.post("/api/runs", json={"name": "t1", "placement_mode": "area", "rule": "ours", "seed": 1}).json()
        rid = run["id"]

        r = client.post(
            "/api/predict",
            files={"image": ("yard.png", _yard_png(), "image/png")},
            data={"view_width_m": 100, "view_height_m": 60, "block_width_m": 12, "block_length_m": 8,
                  "run_id": rid, "sim_day": 3, "block_id": "B001"},
        )
        assert r.status_code == 200, r.text
        pred = r.json()
        assert pred["mode"] == "heuristic" and len(pred["candidates"]) == 5
        assert 0.9 < pred["free_ratio"] < 1.0

        # 크기 없이 + 크기 예측 모델도 없음 → 400
        r = client.post("/api/predict", files={"image": ("y.png", _yard_png(), "image/png")},
                        data={"view_width_m": 100, "view_height_m": 60})
        assert r.status_code == 400

        c0 = pred["candidates"][0]
        r = client.post(f"/api/runs/{rid}/placements", json={"items": [
            {"sim_day": 3, "block_id": "B001", "yard": "정규-서쪽", "x": c0["x"], "z": c0["z"],
             "width": c0["width"], "length": c0["length"], "rotated": c0["rotated"],
             "prediction_id": pred["prediction_id"], "candidate_rank": 0},
            {"sim_day": 3, "block_id": "B002", "yard": "임시", "x": 1, "z": 2, "width": 5, "length": 5,
             "prediction_id": 0, "candidate_rank": -1},  # Unity에서 '없음'
        ]})
        assert r.json()["saved"] == 2

        client.post(f"/api/runs/{rid}/metrics", json={"items": [
            {"sim_day": 3, "blocks_in_yard": 2, "utilization": 0.1, "temp_yard_blocks": 1, "penalty": 1, "rehandles": 0},
            {"sim_day": 4, "blocks_in_yard": 2, "utilization": 0.1, "temp_yard_blocks": 1, "penalty": 1, "rehandles": 2},
        ]})
        # 같은 날 다시 보내면 덮어씀
        client.post(f"/api/runs/{rid}/metrics", json={"items": [{"sim_day": 4, "penalty": 11, "paint_wait_blocks": 1, "temp_yard_blocks": 1, "rehandles": 2}]})
        assert len(client.get(f"/api/runs/{rid}/metrics").json()) == 2

        # 재배치: B001이 5일에 다른 자리로, B002는 6일에 반출
        client.post(f"/api/runs/{rid}/placements", json={"items": [
            {"sim_day": 5, "block_id": "B001", "yard": "정규-동쪽1", "x": 9, "z": 9, "width": 12, "length": 8}]})
        assert client.post(f"/api/runs/{rid}/departures", json={"items": [{"block_id": "B002", "sim_day": 6}]}).json()["saved"] == 1
        on4 = client.get(f"/api/runs/{rid}/placements?on_day=4").json()
        on6 = client.get(f"/api/runs/{rid}/placements?on_day=6").json()
        assert sorted(p["block_id"] for p in on4) == ["B001", "B002"]
        assert [(p["block_id"], p["yard"]) for p in on6] == [("B001", "정규-동쪽1")]

        client.post(f"/api/runs/{rid}/finish", json={"last_sim_day": 4})
        s = client.get("/api/compare").json()[0]
        assert s["status"] == "finished" and s["placements"] == 3
        assert s["total_penalty"] == 12 and s["temp_yard_block_days"] == 2 and s["total_rehandles"] == 2
        assert abs(s["candidate_pick_rate"] - 1 / 3) < 1e-9

        preds = client.get(f"/api/predictions?run_id={rid}").json()
        assert preds[0]["has_image"]
        assert client.get(f"/api/predictions/{preds[0]['id']}/image").status_code == 200
