"""요청·응답 형식.

Unity JsonUtility 제약에 맞춤:
- 최상위 배열을 못 보내므로 묶음 전송은 {"items": [...]} 형태
- null을 못 보내므로 prediction_id 0 이하, candidate_rank 음수는 '없음'으로 처리
"""
from datetime import datetime
from typing import Literal

from pydantic import BaseModel, ConfigDict, Field, field_validator


class ORM(BaseModel):
    model_config = ConfigDict(from_attributes=True)


# ---------- runs ----------
class RunCreate(BaseModel):
    name: str = Field(min_length=1, max_length=100)
    placement_mode: Literal["grid", "area"]
    rule: Literal["baseline", "ours"]
    seed: int = 0
    sim_days: int = 0
    note: str = ""


class RunFinish(BaseModel):
    status: Literal["finished", "failed"] = "finished"
    last_sim_day: int | None = None


class RunOut(ORM):
    id: int
    name: str
    placement_mode: str
    rule: str
    status: str
    seed: int
    sim_days: int
    note: str
    last_sim_day: int | None
    started_at: datetime
    finished_at: datetime | None


# ---------- predict ----------
class Candidate(BaseModel):
    rank: int
    x: float  # 블록 중심 (Unity 월드 좌표)
    z: float
    width: float  # x 방향 길이(m)
    length: float  # z 방향 길이(m)
    rotated: bool
    score: float  # 0~1, 주변(다른 블록·경계)에 붙어 있을수록 높음


class PredictOut(BaseModel):
    prediction_id: int
    mode: str
    model_version: str
    block_width_m: float
    block_length_m: float
    block_size_source: str
    free_area_m2: float
    free_ratio: float
    candidates: list[Candidate]
    latency_ms: float


class PredictionOut(ORM):
    id: int
    run_id: int | None
    sim_day: int | None
    block_id: str
    mode: str
    model_version: str
    has_image: bool = False
    view_width_m: float
    view_height_m: float
    center_x: float
    center_z: float
    block_width_m: float | None
    block_length_m: float | None
    free_area_m2: float
    free_ratio: float
    candidates: list[Candidate]
    latency_ms: float
    created_at: datetime


# ---------- placements ----------
class PlacementIn(BaseModel):
    sim_day: int
    block_id: str = Field(min_length=1, max_length=50)
    yard: str = Field(min_length=1, max_length=50)
    x: float
    z: float
    width: float = Field(gt=0)
    length: float = Field(gt=0)
    rotated: bool = False
    prediction_id: int | None = None
    candidate_rank: int | None = None

    @field_validator("prediction_id")
    @classmethod
    def _pid(cls, v):
        return v if v and v > 0 else None

    @field_validator("candidate_rank")
    @classmethod
    def _rank(cls, v):
        return v if v is not None and v >= 0 else None


class PlacementBatch(BaseModel):
    items: list[PlacementIn]


class PlacementOut(ORM):
    id: int
    run_id: int
    sim_day: int
    block_id: str
    yard: str
    x: float
    z: float
    width: float
    length: float
    rotated: bool
    prediction_id: int | None
    candidate_rank: int | None
    removed_day: int | None
    created_at: datetime


class DepartureIn(BaseModel):
    block_id: str
    sim_day: int


class DepartureBatch(BaseModel):
    """블록이 적치장을 떠남 (선행탑재 공장으로 반출 등)."""
    items: list[DepartureIn]


# ---------- metrics ----------
class MetricIn(BaseModel):
    sim_day: int
    blocks_in_yard: int | None = None
    utilization: float | None = Field(default=None, ge=0, le=1)
    temp_yard_blocks: int | None = None
    paint_wait_blocks: int | None = None
    penalty: float | None = None
    rehandles: int | None = None
    distance_m: float | None = None
    extra: dict | None = None


class MetricBatch(BaseModel):
    items: list[MetricIn]


class MetricOut(ORM):
    sim_day: int
    blocks_in_yard: int | None
    utilization: float | None
    temp_yard_blocks: int | None
    paint_wait_blocks: int | None
    penalty: float | None
    rehandles: int | None
    distance_m: float | None
    extra: dict | None


class SavedCount(BaseModel):
    saved: int


class RunSummary(BaseModel):
    run_id: int
    name: str
    placement_mode: str
    rule: str
    status: str
    last_sim_day: int | None
    placements: int
    total_penalty: float
    temp_yard_block_days: int
    paint_wait_total: int
    total_rehandles: int
    total_distance_m: float
    avg_utilization: float | None
    candidate_pick_rate: float | None  # 최종 자리가 모델 후보 중 하나였던 비율
