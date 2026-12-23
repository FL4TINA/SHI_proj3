import io
import os
import time
import uuid

from fastapi import APIRouter, Depends, File, Form, HTTPException, Query, UploadFile
from fastapi.concurrency import run_in_threadpool
from fastapi.responses import FileResponse
from PIL import Image, UnidentifiedImageError
from sqlalchemy import select
from sqlalchemy.orm import Session

from ..candidates import find_candidates
from ..config import settings
from ..db import get_db
from ..models import Prediction, SimulationRun
from ..schemas import PredictionOut, PredictOut
from ..vision import vision_service

router = APIRouter(prefix="/api", tags=["vision"])

MAX_IMAGE_BYTES = 20 * 1024 * 1024


@router.get("/model")
def model_status():
    return vision_service.status()


@router.post("/model/reload")
def model_reload():
    """backend/models/ 의 모델 파일을 바꾼 뒤 컨테이너 재시작 없이 다시 읽기."""
    vision_service.load()
    return vision_service.status()


@router.post("/predict", response_model=PredictOut)
async def predict(
    image: UploadFile = File(..., description="Unity 드론뷰(직교 카메라) PNG/JPG"),
    view_width_m: float = Form(..., gt=0, description="이미지 가로가 덮는 실제 거리(m)"),
    view_height_m: float = Form(..., gt=0, description="이미지 세로가 덮는 실제 거리(m)"),
    center_x: float = Form(0.0, description="카메라 중심 월드 X"),
    center_z: float = Form(0.0, description="카메라 중심 월드 Z"),
    block_width_m: float = Form(0.0, description="놓을 블록 가로(m). 0이면 모델 예측값 사용"),
    block_length_m: float = Form(0.0, description="놓을 블록 세로(m). 0이면 모델 예측값 사용"),
    run_id: int = Form(0),
    sim_day: int = Form(-1),
    block_id: str = Form(""),
    cell_m: float = Form(1.0, gt=0),
    margin_m: float = Form(0.0, ge=0),
    top_k: int = Form(5, ge=1, le=50),
    db: Session = Depends(get_db),
):
    t0 = time.perf_counter()
    data = await image.read()
    if len(data) > MAX_IMAGE_BYTES:
        raise HTTPException(413, "이미지가 너무 큽니다 (20MB 이하)")
    try:
        img = Image.open(io.BytesIO(data))
        img.load()
    except UnidentifiedImageError:
        raise HTTPException(400, "이미지를 읽을 수 없습니다")

    run_ref = run_id if run_id > 0 else None
    if run_ref is not None and db.get(SimulationRun, run_ref) is None:
        raise HTTPException(404, f"run {run_id} 없음")

    out = await run_in_threadpool(vision_service.infer, img)

    if block_width_m > 0 and block_length_m > 0:
        bw, bl, src = block_width_m, block_length_m, "request"
    elif out.block_size_m:
        (bw, bl), src = out.block_size_m, "model"
    else:
        raise HTTPException(400, "블록 크기를 알 수 없습니다: block_width_m/block_length_m 를 보내거나 크기를 예측하는 모델을 넣으세요")

    cands, free_area, free_ratio = await run_in_threadpool(
        find_candidates,
        out.free_mask,
        view_w=view_width_m,
        view_h=view_height_m,
        center_x=center_x,
        center_z=center_z,
        block_w=bw,
        block_l=bl,
        cell_m=cell_m,
        margin_m=margin_m,
        top_k=top_k,
    )

    image_path = None
    if settings.save_images:
        os.makedirs(settings.image_dir, exist_ok=True)
        image_path = os.path.join(settings.image_dir, f"{uuid.uuid4().hex}.png")
        img.convert("RGB").save(image_path)

    latency = round((time.perf_counter() - t0) * 1000, 1)
    row = Prediction(
        run_id=run_ref,
        sim_day=sim_day if sim_day >= 0 else None,
        block_id=block_id,
        mode=vision_service.mode,
        model_version=vision_service.version,
        image_path=image_path,
        view_width_m=view_width_m,
        view_height_m=view_height_m,
        center_x=center_x,
        center_z=center_z,
        block_width_m=bw,
        block_length_m=bl,
        block_size_source=src,
        free_area_m2=free_area,
        free_ratio=free_ratio,
        candidates=cands,
        latency_ms=latency,
    )
    db.add(row)
    db.commit()

    return PredictOut(
        prediction_id=row.id,
        mode=row.mode,
        model_version=row.model_version,
        block_width_m=bw,
        block_length_m=bl,
        block_size_source=src,
        free_area_m2=free_area,
        free_ratio=free_ratio,
        candidates=cands,
        latency_ms=latency,
    )


def _pred_out(p: Prediction) -> PredictionOut:
    o = PredictionOut.model_validate(p)
    o.has_image = bool(p.image_path and os.path.exists(p.image_path))
    return o


@router.get("/predictions", response_model=list[PredictionOut])
def list_predictions(run_id: int | None = None, limit: int = Query(20, le=500), db: Session = Depends(get_db)):
    q = select(Prediction)
    if run_id is not None:
        q = q.where(Prediction.run_id == run_id)
    return [_pred_out(p) for p in db.scalars(q.order_by(Prediction.id.desc()).limit(limit)).all()]


@router.get("/predictions/{pred_id}/image")
def prediction_image(pred_id: int, db: Session = Depends(get_db)):
    p = db.get(Prediction, pred_id)
    if p is None or not p.image_path or not os.path.exists(p.image_path):
        raise HTTPException(404, "이미지 없음")
    return FileResponse(p.image_path, media_type="image/png")
