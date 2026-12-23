# Python 추론 서버 뼈대 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 사진을 받아 고정값 예측을 돌려주는 FastAPI 컨테이너 `inference`를 compose에 추가한다.

**Architecture:** `app/main.py`가 업로드를 검증하고 `app/model.py`의 `predict(image_bytes)`를 부른다. 모델이 생기면 `model.py`만 바꾼다.

**Tech Stack:** Python 3.12, FastAPI 0.165, uvicorn, pytest

**Spec:** `docs/superpowers/specs/2026-12-07-inference-server-design.md`

## Global Constraints

- TensorFlow는 넣지 않는다.
- 응답에는 항상 `"model": "stub"`이 들어간다.
- 포트는 `127.0.0.1`에만 연다.
- 업로드 한도는 10MB.

## Review Focus

- 이미지가 아닌 파일: 415로 거절한다. (Step 1 테스트)
- 10MB 초과: 메모리에 다 올리지 않고 413으로 거절한다. (Step 1 테스트)
- 빈 파일, 파일 없는 요청: 400, 422. (Step 1 테스트)
- 고정값을 실제 결과로 오해: 응답과 `/health`에 `stub` 표시. (Step 1 테스트)
- 8000 포트가 이미 사용 중: `INFERENCE_PORT`로 바꿀 수 있다. (Step 4에서 다른 포트로 실행)

---

### Task 1: 추론 서버 뼈대

**Files:**
- Create: `inference/app/__init__.py`, `inference/app/main.py`, `inference/app/model.py`, `inference/tests/test_main.py`, `inference/requirements.txt`, `inference/requirements-dev.txt`, `inference/Dockerfile`
- Modify: `docker-compose.yml`, `.env.example`, `.gitignore`, `README.md`, `docs/architecture.html`

**Interfaces:**
- Produces: `predict(image_bytes: bytes) -> dict` (`model`, `size_class`, `volume_cm3`, `box_cm{width,depth,height}`), 서비스 이름 `inference`, 내부 주소 `http://inference:8000`, 환경 변수 `INFERENCE_PORT`(기본 8000)

- [ ] **Step 1: 실패하는 테스트 작성** (`inference/tests/test_main.py`)

  - `GET /health` → 200, `model == "stub"`
  - PNG 업로드 → 200, `volume_cm3 == width × depth × height`, `1 <= size_class <= 6`
  - `text/plain` → 415, 10MB+1 → 413, 빈 파일 → 400, 파일 없음 → 422

- [ ] **Step 2: 실패 확인** — Run: `python -m pytest` (in `inference/`, Python 3.12 컨테이너), Expected: `app.main`이 없어 FAIL

- [ ] **Step 3: 구현**

- [ ] **Step 4: 통과 확인** — Expected: 6 passed

- [ ] **Step 5: compose로 실제 확인**

Run: `docker compose -p shi_proj3_verify --env-file <테스트용 env, INFERENCE_PORT=38000> up -d --build --wait`
Expected: `curl -F image=@사진 localhost:38000/predict` → stub JSON, `web` 컨테이너 안에서 `http://inference:8000/health` → 200

- [ ] **Step 6: 정리 후 떠 있는 구성에 반영** — Run: `docker compose up -d --build`
