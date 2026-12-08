from fastapi.testclient import TestClient

from app.main import MAX_IMAGE_BYTES, app

client = TestClient(app)

# 1×1 PNG
PNG = bytes.fromhex(
    "89504e470d0a1a0a0000000d49484452000000010000000108060000001f15c489"
    "0000000d49444154789c6300010000000500010d0a2db40000000049454e44ae426082"
)


def test_health_says_stub():
    res = client.get("/health")
    assert res.status_code == 200
    assert res.json() == {"status": "ok", "model": "stub"}


def test_predict_returns_class_volume_and_box():
    res = client.post("/predict", files={"image": ("box.png", PNG, "image/png")})
    assert res.status_code == 200
    body = res.json()
    assert body["model"] == "stub"
    assert 1 <= body["size_class"] <= 6
    box = body["box_cm"]
    assert body["volume_cm3"] == box["width"] * box["depth"] * box["height"]


def test_predict_rejects_non_image():
    res = client.post("/predict", files={"image": ("a.txt", b"hello", "text/plain")})
    assert res.status_code == 415


def test_predict_rejects_too_large():
    big = b"\0" * (MAX_IMAGE_BYTES + 1)
    res = client.post("/predict", files={"image": ("big.png", big, "image/png")})
    assert res.status_code == 413


def test_predict_rejects_empty_file():
    res = client.post("/predict", files={"image": ("empty.png", b"", "image/png")})
    assert res.status_code == 400


def test_predict_requires_file():
    res = client.post("/predict")
    assert res.status_code == 422
