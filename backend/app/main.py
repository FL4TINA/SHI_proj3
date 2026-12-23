import logging
from contextlib import asynccontextmanager

from fastapi import FastAPI
from fastapi.middleware.cors import CORSMiddleware

from .config import settings
from .db import init_db
from .routers import predict, runs
from .vision import vision_service

logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s: %(message)s")


@asynccontextmanager
async def lifespan(app: FastAPI):
    init_db()
    vision_service.load()
    yield


app = FastAPI(
    title="테트리스 적치장 API",
    description="Unity 시뮬레이터 ↔ 비전 모델(TensorFlow·Keras) ↔ MySQL ↔ 대시보드",
    version="0.1.0",
    lifespan=lifespan,
)

app.add_middleware(
    CORSMiddleware,
    allow_origins=settings.cors_origins,
    allow_credentials=False,
    allow_methods=["*"],
    allow_headers=["*"],
)

app.include_router(runs.router)
app.include_router(predict.router)


@app.get("/api/health", tags=["health"])
def health():
    return {"ok": True, "vision_mode": vision_service.mode}
