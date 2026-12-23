# SHI_proj3 — 테트리스 (SHI_DT_3rd_Project)

발표 자료 「05 · 시스템 구성과 데이터 흐름」을 그대로 코드로 옮긴 구성입니다.

```
브라우저 ─ 웹 대시보드 (Vite + React)          frontend/
   ├─ Unity 시뮬레이터 (Unity Web Player)       frontend/public/unity/Build/  ← WebGL 빌드
   │    ├─ 드론뷰 카메라 ── 드론뷰 이미지 ──▶   (다음 단계)
   │    ├─ 배치 알고리즘(C#) ◀── 후보 자리 추천  (다음 단계)
   │    └─ 시뮬레이션 결과 ── 배치 결과·지표 ──▶  (DB에 저장)
   └─ 대시보드 화면: Unity 시뮬레이터 / 배치 결과 / 지표 / 빈자리 찾기
        └─ 배치 결과·지표·빈자리 찾기는 저장된 파일(frontend/src/data/)만 읽음 → 백엔드가 꺼져 있어도 작동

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

http://localhost:8000/api/compare 에서 확인한 뒤 `curl -X DELETE localhost:8000/api/runs/1` 처럼 지우면 됩니다.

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

Unity 프로젝트는 `Unity/SHI_Proj3/`, 연결 코드는 그 안의 `Assets/_Project/Scripts/Api/` 에 있습니다. **장면에 붙일 것은 없습니다.** `ShipyardApiBridge` 가 실행 때 스스로 생겨 `ShipyardSim` 을 따라다니며 보냅니다.

| 언제 | 보내는 것 |
|---|---|
| 시뮬레이션 시작 (규칙을 바꿔 다시 시작할 때도) | `POST /api/runs` |
| 블록이 적치장 자리에 놓임 / 나감 | `placements` / `departures` |
| 5초마다, 하루가 끝날 때 | `metrics` (벌점 · 거리 · 다시 옮김은 그날 늘어난 만큼) |
| 다시 시작 | `finish` (탭을 그냥 닫으면 `running` 으로 남음) |

- 웹 빌드는 페이지와 같은 주소의 `/api` 로 보냅니다. 서버가 없는 페이지에서는 기록만 멈추고 시뮬레이션은 계속됩니다.
- Unity 에디터에서는 보내지 않습니다. 메뉴 `SHI ▸ Web ▸ 에디터 실행도 서버에 기록` 을 켜면 `http://localhost:8000` 으로 보냅니다.
- 아직 안 된 것: 드론뷰 이미지 전송(`/api/predict`)과 후보 자리 표시. `DroneCapture`, `CandidateMarkers` 만 준비되어 있습니다.

**웹 화면이 Unity 빌드를 찾는 순서**
1. `frontend/public/unity/Build/` 에 넣은 빌드
2. `VITE_UNITY_PAGE_URL` 의 빌드 (기본값: 팀 데모 https://fl4tina.github.io/SHI_proj3-demo/shipyard/). 새 빌드를 데모에 올리면 이 사이트에도 바로 바뀝니다.

## 4. API 요약

| 메서드 | 경로 | 보내는 쪽 | 내용 |
|---|---|---|---|
| POST | `/api/runs` | Unity | 시뮬레이션 시작 `{name, placement_mode: grid/area, rule: baseline/ours, seed, sim_days}` |
| POST | `/api/runs/{id}/finish` | Unity | 끝 `{status, last_sim_day}` |
| POST | `/api/predict` | Unity | multipart: `image`, `view_width_m`, `view_height_m`, `center_x`, `center_z`, `block_width_m`, `block_length_m`, `run_id`, `sim_day`, `block_id` → 후보 자리 |
| POST | `/api/runs/{id}/placements` | Unity | 최종 자리 `{items:[...]}` (같은 블록이 다시 오면 이전 자리는 그날 떠난 것으로 처리) |
| POST | `/api/runs/{id}/departures` | Unity | 반출 `{items:[{block_id, sim_day}]}` |
| POST | `/api/runs/{id}/metrics` | Unity | 하루 지표 `{items:[...]}` (같은 날은 덮어씀) |
| GET | `/api/runs`, `/api/runs/{id}` | - | 목록·상세 |
| GET | `/api/runs/{id}/placements?on_day=N` | - | N일차에 적치장에 있던 블록 |
| GET | `/api/runs/{id}/metrics` | - | 일별 지표 |
| GET | `/api/predictions?run_id=`, `/api/predictions/{id}/image` | - | 모델 호출 기록·드론뷰 이미지 |
| GET | `/api/compare` | - | 실험별 합계 (벌점, 임시 적치, 도장 대기, 막힘 이동, 거리, 이용률, 모델 후보 채택률) |
| GET/POST | `/api/model`, `/api/model/reload` | - | 모델 상태·다시 읽기 |

Unity `JsonUtility` 에 맞춰, 묶음은 `{items:[...]}` 이고 `prediction_id: 0`, `candidate_rank: -1` 은 "없음"으로 처리합니다.

**DB 테이블** (`backend/app/models.py`, 서버가 시작할 때 자동 생성): `simulation_runs`, `predictions`, `placements`, `daily_metrics`

## 5. 배포 (웹은 Vercel, 서버와 DB는 내 PC)

```
브라우저 ─▶ Vercel (React 화면) ─ /api/* ─▶ Tailscale Funnel ─▶ 내 PC Docker: nginx(8080) ─▶ FastAPI ─▶ MySQL
         └▶ GitHub Pages (Unity 웹 빌드)
```

**1) PC에서 서버 열기**

```powershell
docker compose --profile web up -d --build --wait
tailscale funnel --bg 8080      # 나온 https://….ts.net 주소가 PC의 고정 주소
```

**2) 주소 적기**: `frontend/vercel.json` 에 아래를 더하고 커밋한 뒤 다시 배포한다. 이것이 없으면 화면과 Unity만 뜨고 「백엔드 연결 안 됨」으로 나온다.

```json
"rewrites": [{ "source": "/api/:path*", "destination": "https://내주소.ts.net/api/:path*" }]
```

**3) 웹 올리기**

```powershell
cd frontend
npx vercel --prod
```

**4) 자동 배포 (선택)**: 저장소 Settings ▸ Secrets and variables ▸ Actions 에 등록하면 push할 때마다 검사 후 Vercel에 올린다.
- Variables: `VERCEL_ORG_ID`, `VERCEL_PROJECT_ID` (3번을 하면 생기는 `frontend/.vercel/project.json` 의 `orgId`, `projectId`)
- Secrets: `VERCEL_TOKEN` (Vercel ▸ Account Settings ▸ Tokens)
- Vercel 무료(Hobby) 요금제는 비공개 저장소에서 Vercel 계정 주인이 쓴 커밋만 배포할 수 있다.

**서버 코드를 바꿨을 때**: PC에서 `git pull` 후 `docker compose --profile web up -d --build --wait`

**알아둘 것**
- PC가 꺼지거나 절전에 들어가면 화면과 Unity는 뜨지만 데이터는 안 나온다.
- 밖에서 닿는 것은 8080(nginx)뿐이고, 삭제와 모델 다시 읽기는 막혀 있다. 로그인은 없어서 주소를 아는 사람이 시뮬레이션을 열면 그 결과도 DB에 쌓인다.
- 외부 공개 끄기: `tailscale funnel --https=443 off`

## 6. 테스트

```bash
cd backend
pip install -r requirements.txt pytest httpx   # 모델 모드까지 시험하려면 tensorflow도 설치
pytest -q          # SQLite로 API 전체 흐름 확인

cd ../frontend
node src/lib/placementRules.check.mjs   # 배치 규칙이 팀 Python 결과와 같은지
node src/lib/yard.check.mjs             # 화면에 쓰는 계산 확인
```

## 폴더

`docs/` 의 설계 문서와 Docker 구조도는 이전 구성(Express + 추론 서버 + WMS DB) 기준입니다.

```
docker-compose.yml   .env.example
backend/   Dockerfile  requirements.txt  app/(main, db, models, schemas, vision, candidates, routers/)  models/  tools/  tests/
frontend/  Dockerfile  nginx.conf  vite.config.js  src/(App, api, components/, lib/, data/)  public/unity/Build/
Unity/SHI_Proj3/Assets/_Project/Scripts/Api/   ShipyardApiBridge.cs(전송)  TetrisApiClient.cs  TetrisApiModels.cs  Plugins/ShipyardWeb.jslib
.github/workflows/web.yml   frontend/vercel.json
```
