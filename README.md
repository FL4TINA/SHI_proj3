# SHI_proj3

사진으로 물류 상자의 크기를 추정해 필요한 창고 공간을 계산하는 "테트리스" 프로젝트의 서버입니다.

```
브라우저                              Docker
┌──────────────────────┐   API 요청   ┌─ web (Express) ──▶ inference (FastAPI, 추론)
│ 웹 대시보드           │ ───────────▶ │        │
│   └ SendMessage ▶ Unity │             │        └─────────▶ mysql (simulator, wms)
└──────────────────────┘             └─
```

API는 대시보드만 부릅니다. Unity에는 대시보드가 `SendMessage`로 데이터를 넘겨주므로, Unity 안에는 통신 코드가 없고 API가 바뀌어도 Unity를 다시 빌드하지 않습니다.

## 실행

```bash
cp .env.example .env   # 복사한 뒤 비밀번호 두 개를 채웁니다
docker compose up -d --build
docker compose ps      # mysql과 inference가 healthy, web이 running이면 준비 완료
```

- 웹: http://localhost:3000
- 상태 확인: http://localhost:3000/api/health → `{"status":"ok"}`
- 추론 서버 문서: http://localhost:8000/docs (이 컴퓨터에서만 열림)

3000, 3306, 8000 포트를 이미 쓰고 있으면 `.env`의 `WEB_PORT`, `MYSQL_PORT`, `INFERENCE_PORT`를 바꿉니다.

## 대시보드와 Unity 빌드 넣기

대시보드 빌드 결과물(Unity WebGL 빌드 포함)을 `server/public/`에 넣고 `docker compose up -d --build`를 다시 실행합니다.

Unity에서 **Player Settings → Publishing Settings → Decompression Fallback**을 켜고 빌드하세요. 끄면 압축된 빌드 파일(`.br`, `.gz`)을 브라우저가 읽지 못해 로딩에서 멈춥니다.

대시보드에서 API를 부를 때는 `/api/health`처럼 주소 없이 경로만 쓰면 됩니다. 같은 서버에서 내주기 때문입니다.

## 추론 서버

`inference/`는 사진 한 장을 받아 크기 등급, 부피, 박스 치수를 돌려주는 FastAPI 서버입니다. **지금은 학습된 모델이 없어서 항상 같은 값을 돌려주며**, 응답의 `"model": "stub"`이 그 표시입니다.

```bash
curl -F "image=@상자.jpg" http://localhost:8000/predict
# {"model":"stub","size_class":3,"volume_cm3":12000.0,"box_cm":{"width":30.0,"depth":20.0,"height":20.0}}
```

- 다른 컨테이너(Express)에서는 `http://inference:8000`으로 접속합니다. Express가 이 서버를 부르는 API는 아직 없습니다.
- 모델이 생기면 `inference/app/model.py`의 `predict()`만 바꾸고 `requirements.txt`에 TensorFlow를 추가합니다.
- 이미지가 아니면 415, 10MB를 넘으면 413을 돌려줍니다.

테스트:

```bash
cd inference
pip install -r requirements-dev.txt
python -m pytest
```

## API 추가

`server/src/app.js`의 표시된 자리에 `/api/...` 경로로 추가합니다. DB는 `pool.query(sql, [값])`으로 조회합니다.

## 서버 코드 개발

```bash
docker compose up -d mysql   # DB만 실행
cd server
npm install
npm run dev                  # 파일을 고치면 자동으로 다시 시작
npm test
```

## 데이터베이스

MySQL 컨테이너 하나에 데이터베이스가 둘 있습니다. 앱 계정(`MYSQL_USER`)은 둘 다 쓸 수 있습니다.

| 데이터베이스 | 용도 |
|---|---|
| `simulator` | 시뮬레이터 전용 데이터 (`MYSQL_DATABASE`) |
| `wms` | 창고관리: 기준정보, 재고, 입고, 출고, 이력 |

`wms`의 테이블은 `init/01-wms-schema.sql`에 한글 설명과 함께 있습니다. 칸별 남은 공간은 뷰로 조회합니다.

```sql
SELECT location_code, capacity_cm3, used_cm3, free_cm3 FROM wms.v_location_usage;
```

`init/` 폴더의 파일은 **DB를 처음 만들 때 한 번만** 이름 순서대로 실행됩니다. 이미 떠 있는 DB에 스키마 변경을 적용하려면 직접 실행합니다. 여러 번 실행해도 안전합니다.

```bash
docker compose exec -T mysql sh -c 'MYSQL_PWD="$MYSQL_ROOT_PASSWORD" mysql -uroot' < init/01-wms-schema.sql
docker compose exec -T mysql sh -c 'bash /docker-entrypoint-initdb.d/02-wms-grant.sh'
```

확인:

```bash
docker compose exec -T mysql sh -c 'MYSQL_PWD="$MYSQL_PASSWORD" mysql -u"$MYSQL_USER" -t wms' < test/wms-smoke.sql
```

두 줄 모두 `PASS`가 나오면 정상입니다.

## 배포

서버에서 저장소를 받고, 서버용 비밀번호로 `.env`를 새로 만든 뒤 `docker compose up -d --build`를 실행합니다. 서버의 `.env`에는 `WEB_BIND=0.0.0.0`을 넣어야 밖에서 웹에 접속됩니다. 기본값(`127.0.0.1`)은 그 컴퓨터 자신만 접속할 수 있습니다. DB와 추론 서버 포트는 항상 서버 자신에게만 열립니다.

## 주의

- `.env`의 비밀번호와 DB 이름은 DB를 처음 실행할 때만 적용됩니다. 나중에 바꾸려면 MySQL 안에서 직접 바꿔야 합니다.
- `docker compose down`은 데이터를 남깁니다. `docker compose down -v`는 **데이터를 모두 지웁니다.**
