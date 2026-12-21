"""DB 테이블.

simulation_runs  시뮬레이션 1회 (배치 방식 × 규칙 = 실험 4가지)
predictions      비전 모델 호출 1회 (드론뷰 이미지 → 예측 + 후보 자리)
placements       배치 알고리즘이 최종 결정한 자리
daily_metrics    시뮬레이션 하루치 지표
"""
from datetime import datetime, timezone

from sqlalchemy import JSON, Boolean, DateTime, Float, ForeignKey, Integer, String, UniqueConstraint
from sqlalchemy.orm import Mapped, mapped_column, relationship

from .db import Base


def utcnow() -> datetime:
    return datetime.now(timezone.utc).replace(tzinfo=None)


class SimulationRun(Base):
    __tablename__ = "simulation_runs"

    id: Mapped[int] = mapped_column(primary_key=True)
    name: Mapped[str] = mapped_column(String(100))
    placement_mode: Mapped[str] = mapped_column(String(10))  # grid(칸 배치) | area(면적 배치)
    rule: Mapped[str] = mapped_column(String(10))  # baseline(기존·단순 규칙) | ours(우리 알고리즘)
    status: Mapped[str] = mapped_column(String(20), default="running")  # running | finished | failed
    seed: Mapped[int] = mapped_column(Integer, default=0)
    sim_days: Mapped[int] = mapped_column(Integer, default=0)
    note: Mapped[str] = mapped_column(String(255), default="")
    last_sim_day: Mapped[int | None] = mapped_column(Integer, nullable=True)
    started_at: Mapped[datetime] = mapped_column(DateTime, default=utcnow)
    finished_at: Mapped[datetime | None] = mapped_column(DateTime, nullable=True)

    predictions = relationship("Prediction", back_populates="run", cascade="all, delete-orphan")
    placements = relationship("Placement", back_populates="run", cascade="all, delete-orphan")
    metrics = relationship("DailyMetric", back_populates="run", cascade="all, delete-orphan")


class Prediction(Base):
    __tablename__ = "predictions"

    id: Mapped[int] = mapped_column(primary_key=True)
    run_id: Mapped[int | None] = mapped_column(ForeignKey("simulation_runs.id", ondelete="CASCADE"), nullable=True, index=True)
    sim_day: Mapped[int | None] = mapped_column(Integer, nullable=True)
    block_id: Mapped[str] = mapped_column(String(50), default="")
    mode: Mapped[str] = mapped_column(String(20))  # model | heuristic
    model_version: Mapped[str] = mapped_column(String(120))
    image_path: Mapped[str | None] = mapped_column(String(255), nullable=True)
    # 이미지가 덮는 실제 범위 (후보 자리를 이미지 위에 겹쳐 그릴 때 사용)
    view_width_m: Mapped[float] = mapped_column(Float)
    view_height_m: Mapped[float] = mapped_column(Float)
    center_x: Mapped[float] = mapped_column(Float, default=0.0)
    center_z: Mapped[float] = mapped_column(Float, default=0.0)
    block_width_m: Mapped[float | None] = mapped_column(Float, nullable=True)
    block_length_m: Mapped[float | None] = mapped_column(Float, nullable=True)
    block_size_source: Mapped[str] = mapped_column(String(20), default="request")  # request | model
    free_area_m2: Mapped[float] = mapped_column(Float)
    free_ratio: Mapped[float] = mapped_column(Float)
    candidates: Mapped[list] = mapped_column(JSON)
    latency_ms: Mapped[float] = mapped_column(Float)
    created_at: Mapped[datetime] = mapped_column(DateTime, default=utcnow)

    run = relationship("SimulationRun", back_populates="predictions")


class Placement(Base):
    __tablename__ = "placements"

    id: Mapped[int] = mapped_column(primary_key=True)
    run_id: Mapped[int] = mapped_column(ForeignKey("simulation_runs.id", ondelete="CASCADE"), index=True)
    sim_day: Mapped[int] = mapped_column(Integer)
    block_id: Mapped[str] = mapped_column(String(50))
    yard: Mapped[str] = mapped_column(String(50))  # 예: 정규-서쪽, 정규-동쪽1, 정규-동쪽2, 임시
    x: Mapped[float] = mapped_column(Float)
    z: Mapped[float] = mapped_column(Float)
    width: Mapped[float] = mapped_column(Float)
    length: Mapped[float] = mapped_column(Float)
    rotated: Mapped[bool] = mapped_column(Boolean, default=False)
    prediction_id: Mapped[int | None] = mapped_column(ForeignKey("predictions.id", ondelete="SET NULL"), nullable=True)
    candidate_rank: Mapped[int | None] = mapped_column(Integer, nullable=True)  # 모델 후보 몇 번째를 골랐는지
    removed_day: Mapped[int | None] = mapped_column(Integer, nullable=True)  # 반출·재배치로 이 자리를 떠난 날
    created_at: Mapped[datetime] = mapped_column(DateTime, default=utcnow)

    run = relationship("SimulationRun", back_populates="placements")


class DailyMetric(Base):
    __tablename__ = "daily_metrics"
    __table_args__ = (UniqueConstraint("run_id", "sim_day", name="uq_metric_run_day"),)

    id: Mapped[int] = mapped_column(primary_key=True)
    run_id: Mapped[int] = mapped_column(ForeignKey("simulation_runs.id", ondelete="CASCADE"), index=True)
    sim_day: Mapped[int] = mapped_column(Integer)
    blocks_in_yard: Mapped[int | None] = mapped_column(Integer, nullable=True)
    utilization: Mapped[float | None] = mapped_column(Float, nullable=True)  # 0~1
    temp_yard_blocks: Mapped[int | None] = mapped_column(Integer, nullable=True)  # 그날 임시 적치장에 있는 블록 수
    paint_wait_blocks: Mapped[int | None] = mapped_column(Integer, nullable=True)  # 자리가 없어 도장 셀에서 기다린 블록 수
    penalty: Mapped[float | None] = mapped_column(Float, nullable=True)  # 그날 벌점 (Unity가 계산해서 보냄)
    rehandles: Mapped[int | None] = mapped_column(Integer, nullable=True)  # 앞 블록에 막혀 먼저 옮긴 횟수
    distance_m: Mapped[float | None] = mapped_column(Float, nullable=True)  # 그날 운반 거리 합
    extra: Mapped[dict | None] = mapped_column(JSON, nullable=True)
    created_at: Mapped[datetime] = mapped_column(DateTime, default=utcnow)

    run = relationship("SimulationRun", back_populates="metrics")
