# 모델 넣는 곳

학습한 Keras 모델을 `vision_model.keras` 이름으로 여기에 넣으세요.
(다른 이름이면 `.env` 의 `MODEL_FILE` 을 바꾸면 됨)

- 파일을 넣은 뒤: `docker compose restart backend` 또는 `curl -X POST localhost:8000/api/model/reload`
- 확인: http://localhost:8000/api/model → `"mode": "model"` 이면 성공
- 파일이 없으면 서버는 `heuristic`(바닥 색 규칙) 모드로 동작합니다.

서버가 기대하는 입출력 형태는 `app/vision.py` 맨 위 설명 참고.
형태를 맞춰 보는 예시 모델: `python tools/make_dummy_model.py`
