from fastapi import FastAPI, HTTPException, UploadFile

from app import model

MAX_IMAGE_BYTES = 10 * 1024 * 1024

app = FastAPI(title="테트리스 추론 서버")


@app.get("/health")
def health():
    return {"status": "ok", "model": model.MODEL_NAME}


@app.post("/predict")
async def predict(image: UploadFile):
    if not (image.content_type or "").startswith("image/"):
        raise HTTPException(415, "이미지 파일만 받습니다")
    # 한도보다 1바이트만 더 읽어서, 큰 파일을 메모리에 다 올리지 않고 초과 여부를 안다.
    data = await image.read(MAX_IMAGE_BYTES + 1)
    if len(data) > MAX_IMAGE_BYTES:
        raise HTTPException(413, "이미지는 10MB 이하여야 합니다")
    if not data:
        raise HTTPException(400, "빈 파일입니다")
    return model.predict(data)
