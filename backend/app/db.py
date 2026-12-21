import logging
import time

from sqlalchemy import create_engine, text
from sqlalchemy.exc import OperationalError
from sqlalchemy.orm import DeclarativeBase, sessionmaker

from .config import settings

log = logging.getLogger("tetris.db")

_connect_args = {"check_same_thread": False} if settings.database_url.startswith("sqlite") else {}
engine = create_engine(settings.database_url, pool_pre_ping=True, pool_recycle=3600, connect_args=_connect_args)
SessionLocal = sessionmaker(bind=engine, autoflush=False, expire_on_commit=False)


class Base(DeclarativeBase):
    pass


def get_db():
    db = SessionLocal()
    try:
        yield db
    finally:
        db.close()


def init_db(retries: int = 30, delay: float = 2.0) -> None:
    """DB가 뜰 때까지 기다렸다가 테이블을 만든다 (이미 있으면 그대로 둠)."""
    from . import models  # noqa: F401  (테이블 등록)

    for attempt in range(1, retries + 1):
        try:
            with engine.connect() as conn:
                conn.execute(text("SELECT 1"))
            Base.metadata.create_all(bind=engine)
            log.info("DB ready")
            return
        except OperationalError as e:
            log.warning("DB not ready (%d/%d): %s", attempt, retries, e.__class__.__name__)
            time.sleep(delay)
    raise RuntimeError("DB에 연결하지 못했습니다. DATABASE_URL과 db 컨테이너 상태를 확인하세요.")
