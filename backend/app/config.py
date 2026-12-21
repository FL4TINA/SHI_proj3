import os


def _list(value: str) -> list[str]:
    return [v.strip() for v in value.split(",") if v.strip()]


class Settings:
    # Docker에서는 docker-compose.yml 이 MySQL 주소를 넣어 줌. 로컬 테스트 기본값은 SQLite.
    database_url: str = os.getenv("DATABASE_URL", "sqlite:///./tetris.db")
    model_path: str = os.getenv("MODEL_PATH", "models/vision_model.keras")
    image_dir: str = os.getenv("IMAGE_DIR", "data/images")
    save_images: bool = os.getenv("SAVE_IMAGES", "1") == "1"
    cors_origins: list[str] = _list(
        os.getenv("CORS_ORIGINS", "http://localhost:5173,http://127.0.0.1:5173,http://localhost:8080")
    )
    # 모델 출력이 여러 클래스(softmax)일 때 '빈 땅' 클래스 번호
    free_class_index: int = int(os.getenv("FREE_CLASS_INDEX", "0"))
    # 모델이 없을 때 쓰는 임시 규칙: 바닥 색과 이 값 이상 차이 나면 '차 있음'
    heuristic_tolerance: int = int(os.getenv("HEURISTIC_TOLERANCE", "18"))


settings = Settings()
