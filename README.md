# SHI_proj3 — 테트리스 (SHI_DT_3rd_Project)

발표 자료 「05 · 시스템 구성과 데이터 흐름」을 그대로 코드로 옮긴 구성입니다.

```
브라우저 ─ 웹 대시보드 (Vite + React)          frontend/
   ├─ Unity 시뮬레이터 (Unity Web Player)       frontend/public/unity/Build/  ← WebGL 빌드
   │    ├─ 드론뷰 카메라 ── 드론뷰 이미지 ──▶   unity/Scripts/DroneCapture.cs
   │    ├─ 배치 알고리즘(C#) ◀── 후보 자리 추천  unity/Scripts/TetrisApiClient.cs
   │    └─ 시뮬레이션 결과 ── 배치 결과·지표 ──▶
   └─ 대시보드 화면: Unity 시뮬레이터 / 배치 결과 / 지표

Docker
   ├─ backend  FastAPI + 비전 모델(TensorFlow·Keras)   backend/
   └─ db       MySQL 8.4
```

## 1. 실행

필요한 것: Docker Desktop, Node.js 20 이상

```bash
cp .env.example .env            # 처음 한 번, 비밀번호 두 개를 채움
docker compose up -d --build    # MySQL + FastAPI

cd frontend
npm install
npm run dev                     # 대시보드 → http://localhost:5173
```

| 주소 | 내용 |
|---|---|
| http://localhost:5173 | 대시보드 (개발 서버) |
| http://localhost:8000/docs | API 문서 (Swagger, 여기서 바로 호출해 볼 수 있음) |
| http://localhost:8000/api/model | 비전 모델 상태 |
| localhost:3306 | MySQL (DBeaver 등으로 접속, 계정은 `.env`, 이 컴퓨터에서만 열림) |

발표·시연용으로 대시보드까지 Docker로 띄우려면:

```bash
docker compose --profile web up -d --build   # 대시보드 빌드본 → http://localhost:8080
```

끄기: `docker compose down` (DB 데이터는 남음) · 데이터까지 지우기: `docker compose down -v`

### Unity 없이 먼저 확인하기

```bash
cd backend
pip install pillow
python tools/seed_demo.py       # [데모] 실험 4개를 API로 넣음 (무작위 숫자, 실제 결과 아님)
```

대시보드에서 확인한 뒤 `curl -X DELETE localhost:8000/api/runs/1` 처럼 지우면 됩니다.

## 2. 비전 모델 넣기

지금은 빌드를 가볍게 하려고 TensorFlow를 빼 두었습니다. 모델을 넣을 때 `backend/requirements.txt`의 `# tensorflow==2.21.*` 줄에서 `#`을 지우고 `docker compose up -d --build`로 다시 빌드하세요.

1. 학습한 모델을 `backend/models/vision_model.keras` 로 저장
2. `docker compose restart backend` (또는 `curl -X POST localhost:8000/api/model/reload`)
3. http://localhost:8000/api/model 에서 `"mode": "model"` 확인

모델 파일이 없으면 서버는 **임시 규칙(heuristic)** 모드로 돕니다. 이미지에서 가장 흔한 색을 바닥으로 보고 빈 땅을 찾는 방식이라, 모델 학습 전에도 전체 흐름을 시험할 수 있습니다. 대시보드 오른쪽 위에 어느 모드인지 표시됩니다.

**서버가 가정한 모델 입출력** (팀 모델이 다르면 `backend/app/vision.py` 의 `_preprocess`, `_parse_outputs` 만 고치면 됨)

- 입력: 모델 `input_shape` 크기로 줄인 RGB 드론뷰, 0~1 정규화
- 출력 `free_space`: (1, H, W, 1) 시그모이드 — 픽셀별 빈 땅 확률 *(여러 클래스면 `FREE_CLASS_INDEX` 번이 빈 땅)*
- 출력 `block_size` (선택): (1, 2) — 블록 가로·세로(m). Unity가 크기를 보내면 그 값을 우선 사용

형태만 맞춘 예시 모델: `python backend/tools/make_dummy_model.py` (학습 안 된 껍데기)

**후보 자리 계산** (`backend/app/candidates.py`): 빈 공간 마스크를 1 m 격자로 바꾸고, 블록이 들어가는 모든 위치(0°/90°)를 찾은 뒤, 블록 둘레가 다른 블록·경계에 많이 붙는 자리일수록 높은 점수를 줍니다(빈틈 줄이기). 납기·반출 순서를 따져 **최종 자리를 정하는 것은 Unity 안의 배치 알고리즘**입니다.

## 3. Unity 연결

1. `unity/Scripts/` 의 파일 5개를 Unity 프로젝트 `Assets/Scripts/Api/` 등에 복사
2. 씬에 빈 GameObject → `TetrisApiClient` 붙이기 (`apiBaseUrl = http://localhost:8000`)
3. 드론뷰 카메라: Projection **Orthographic**, Rotation **(90, 0, 0)** → `DroneCapture` 붙이기
4. 후보 표시용 빈 GameObject → `CandidateMarkers`
5. 흐름은 `TetrisSimBridgeExample.cs` 참고 — 팀 시뮬레이터의 해당 지점에서 같은 순서로 호출

```
시뮬레이션 시작   CreateRun
블록 도착        CapturePng → Predict → markers.Show → (배치 알고리즘) → PostPlacements
블록 반출        PostDepartures
하루 끝          PostMetrics   (벌점은 Unity에서 계산해서 보냄)
시뮬레이션 끝     FinishRun
```

**WebGL로 대시보드에 넣기**
- Player Settings → Publishing Settings → Compression Format: **Disabled** (`npm run dev` 용). Gzip/Brotli 빌드는 nginx 빌드본(:8080)에서만 열림 → `frontend/.env` 에 `VITE_UNITY_COMPRESSION_EXT=.gz`
- 빌드 결과의 `Build/` 안 파일 4개를 `frontend/public/unity/Build/` 에 복사
- 파일 이름이 `Build.*` 가 아니면 `frontend/.env` 의 `VITE_UNITY_BUILD_NAME` 수정

## 4. API 요약

| 메서드 | 경로 | 보내는 쪽 | 내용 |
|---|---|---|---|
| POST | `/api/runs` | Unity | 시뮬레이션 시작 `{name, placement_mode: grid/area, rule: baseline/ours, seed, sim_days}` |
| POST | `/api/runs/{id}/finish` | Unity | 끝 `{status, last_sim_day}` |
| POST | `/api/predict` | Unity | multipart: `image`, `view_width_m`, `view_height_m`, `center_x`, `center_z`, `block_width_m`, `block_length_m`, `run_id`, `sim_day`, `block_id` → 후보 자리 |
| POST | `/api/runs/{id}/placements` | Unity | 최종 자리 `{items:[...]}` (같은 블록이 다시 오면 이전 자리는 그날 떠난 것으로 처리) |
| POST | `/api/runs/{id}/departures` | Unity | 반출 `{items:[{block_id, sim_day}]}` |
| POST | `/api/runs/{id}/metrics` | Unity | 하루 지표 `{items:[...]}` (같은 날은 덮어씀) |
| GET | `/api/runs`, `/api/runs/{id}` | 대시보드 | 목록·상세 |
| GET | `/api/runs/{id}/placements?on_day=N` | 대시보드 | N일차에 적치장에 있던 블록 |
| GET | `/api/runs/{id}/metrics` | 대시보드 | 일별 지표 |
| GET | `/api/predictions?run_id=`, `/api/predictions/{id}/image` | 대시보드 | 모델 호출 기록·드론뷰 이미지 |
| GET | `/api/compare` | 대시보드 | 실험별 합계 (벌점, 임시 적치, 도장 대기, 막힘 이동, 거리, 이용률, 모델 후보 채택률) |
| GET/POST | `/api/model`, `/api/model/reload` | - | 모델 상태·다시 읽기 |

Unity `JsonUtility` 에 맞춰, 묶음은 `{items:[...]}` 이고 `prediction_id: 0`, `candidate_rank: -1` 은 "없음"으로 처리합니다.

**DB 테이블** (`backend/app/models.py`, 서버가 시작할 때 자동 생성): `simulation_runs`, `predictions`, `placements`, `daily_metrics`

## 5. 테스트

```bash
cd backend
pip install -r requirements.txt pytest httpx   # 모델 모드까지 시험하려면 tensorflow도 설치
pytest -q          # SQLite로 API 전체 흐름 확인
```

## 폴더

`docs/` 의 설계 문서와 Docker 구조도는 이전 구성(Express + 추론 서버 + WMS DB) 기준입니다.

```
docker-compose.yml   .env.example
backend/   Dockerfile  requirements.txt  app/(main, db, models, schemas, vision, candidates, routers/)  models/  tools/  tests/
frontend/  Dockerfile  nginx.conf  vite.config.js  src/(App, api, components/)  public/unity/Build/
unity/Scripts/  TetrisApiClient.cs  TetrisApiModels.cs  DroneCapture.cs  CandidateMarkers.cs  TetrisSimBridgeExample.cs
```
