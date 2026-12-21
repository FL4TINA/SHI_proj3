from fastapi import APIRouter, Depends, HTTPException, Query
from sqlalchemy import func, select
from sqlalchemy.orm import Session

from ..db import get_db
from ..models import DailyMetric, Placement, SimulationRun, utcnow
from ..schemas import (
    DepartureBatch,
    MetricBatch,
    MetricOut,
    PlacementBatch,
    PlacementOut,
    RunCreate,
    RunFinish,
    RunOut,
    RunSummary,
    SavedCount,
)

router = APIRouter(prefix="/api", tags=["runs"])


def _run_or_404(db: Session, run_id: int) -> SimulationRun:
    run = db.get(SimulationRun, run_id)
    if run is None:
        raise HTTPException(404, f"run {run_id} 없음")
    return run


@router.post("/runs", response_model=RunOut, status_code=201)
def create_run(body: RunCreate, db: Session = Depends(get_db)):
    run = SimulationRun(**body.model_dump())
    db.add(run)
    db.commit()
    db.refresh(run)
    return run


@router.get("/runs", response_model=list[RunOut])
def list_runs(limit: int = Query(100, le=1000), db: Session = Depends(get_db)):
    return db.scalars(select(SimulationRun).order_by(SimulationRun.id.desc()).limit(limit)).all()


@router.get("/runs/{run_id}", response_model=RunOut)
def get_run(run_id: int, db: Session = Depends(get_db)):
    return _run_or_404(db, run_id)


@router.post("/runs/{run_id}/finish", response_model=RunOut)
def finish_run(run_id: int, body: RunFinish, db: Session = Depends(get_db)):
    run = _run_or_404(db, run_id)
    run.status = body.status
    run.finished_at = utcnow()
    if body.last_sim_day is not None:
        run.last_sim_day = body.last_sim_day
    db.commit()
    return run


@router.delete("/runs/{run_id}", status_code=204)
def delete_run(run_id: int, db: Session = Depends(get_db)):
    db.delete(_run_or_404(db, run_id))
    db.commit()


# ---------- placements ----------
@router.post("/runs/{run_id}/placements", response_model=SavedCount)
def add_placements(run_id: int, body: PlacementBatch, db: Session = Depends(get_db)):
    """같은 블록이 아직 적치장에 있는데 새 자리가 오면 (재배치·막힘 이동) 이전 자리는 그날 떠난 것으로 처리."""
    run = _run_or_404(db, run_id)
    for p in body.items:
        _close_open(db, run_id, p.block_id, p.sim_day)
        db.add(Placement(run_id=run_id, **p.model_dump()))
        db.flush()
    if body.items:
        run.last_sim_day = max(run.last_sim_day or 0, max(p.sim_day for p in body.items))
    db.commit()
    return SavedCount(saved=len(body.items))


def _close_open(db: Session, run_id: int, block_id: str, day: int) -> int:
    rows = db.scalars(
        select(Placement).where(
            Placement.run_id == run_id, Placement.block_id == block_id, Placement.removed_day.is_(None)
        )
    ).all()
    for r in rows:
        r.removed_day = day
    return len(rows)


@router.post("/runs/{run_id}/departures", response_model=SavedCount)
def add_departures(run_id: int, body: DepartureBatch, db: Session = Depends(get_db)):
    _run_or_404(db, run_id)
    n = sum(_close_open(db, run_id, d.block_id, d.sim_day) for d in body.items)
    db.commit()
    return SavedCount(saved=n)


@router.get("/runs/{run_id}/placements", response_model=list[PlacementOut])
def list_placements(
    run_id: int,
    day_from: int | None = None,
    day_to: int | None = None,
    on_day: int | None = Query(None, description="이 날 적치장에 있던 블록만"),
    limit: int = Query(5000, le=50000),
    db: Session = Depends(get_db),
):
    _run_or_404(db, run_id)
    q = select(Placement).where(Placement.run_id == run_id)
    if day_from is not None:
        q = q.where(Placement.sim_day >= day_from)
    if day_to is not None:
        q = q.where(Placement.sim_day <= day_to)
    if on_day is not None:
        q = q.where(Placement.sim_day <= on_day).where(
            (Placement.removed_day.is_(None)) | (Placement.removed_day > on_day)
        )
    return db.scalars(q.order_by(Placement.id.desc()).limit(limit)).all()


# ---------- metrics ----------
@router.post("/runs/{run_id}/metrics", response_model=SavedCount)
def add_metrics(run_id: int, body: MetricBatch, db: Session = Depends(get_db)):
    """같은 날짜를 다시 보내면 덮어씀."""
    run = _run_or_404(db, run_id)
    for m in body.items:
        row = db.scalar(select(DailyMetric).where(DailyMetric.run_id == run_id, DailyMetric.sim_day == m.sim_day))
        if row is None:
            db.add(DailyMetric(run_id=run_id, **m.model_dump()))
        else:
            for k, v in m.model_dump().items():
                setattr(row, k, v)
    if body.items:
        run.last_sim_day = max(run.last_sim_day or 0, max(m.sim_day for m in body.items))
    db.commit()
    return SavedCount(saved=len(body.items))


@router.get("/runs/{run_id}/metrics", response_model=list[MetricOut])
def list_metrics(run_id: int, db: Session = Depends(get_db)):
    _run_or_404(db, run_id)
    return db.scalars(select(DailyMetric).where(DailyMetric.run_id == run_id).order_by(DailyMetric.sim_day)).all()


# ---------- 실험 비교 ----------
@router.get("/compare", response_model=list[RunSummary])
def compare(run_ids: str | None = Query(None, description="쉼표로 구분, 비우면 전체"), db: Session = Depends(get_db)):
    q = select(SimulationRun).order_by(SimulationRun.id)
    if run_ids:
        ids = [int(x) for x in run_ids.split(",") if x.strip()]
        q = q.where(SimulationRun.id.in_(ids))
    runs = db.scalars(q).all()

    out = []
    for r in runs:
        m = db.execute(
            select(
                func.coalesce(func.sum(DailyMetric.penalty), 0),
                func.coalesce(func.sum(DailyMetric.temp_yard_blocks), 0),
                func.coalesce(func.sum(DailyMetric.paint_wait_blocks), 0),
                func.coalesce(func.sum(DailyMetric.rehandles), 0),
                func.coalesce(func.sum(DailyMetric.distance_m), 0),
                func.avg(DailyMetric.utilization),
            ).where(DailyMetric.run_id == r.id)
        ).one()
        n_place, n_from_cand = db.execute(
            select(func.count(Placement.id), func.count(Placement.candidate_rank)).where(Placement.run_id == r.id)
        ).one()
        out.append(
            RunSummary(
                run_id=r.id,
                name=r.name,
                placement_mode=r.placement_mode,
                rule=r.rule,
                status=r.status,
                last_sim_day=r.last_sim_day,
                placements=n_place,
                total_penalty=float(m[0]),
                temp_yard_block_days=int(m[1]),
                paint_wait_total=int(m[2]),
                total_rehandles=int(m[3]),
                total_distance_m=float(m[4]),
                avg_utilization=float(m[5]) if m[5] is not None else None,
                candidate_pick_rate=(n_from_cand / n_place) if n_place else None,
            )
        )
    return out
