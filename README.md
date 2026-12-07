# SHI_proj3

Unity 물류창고 시뮬레이터(WebGL)와 웹이 함께 쓰는 서버입니다.

```
브라우저 ─▶ Express ─┬─ Unity WebGL 빌드 파일 (server/public/)
  (Unity 실행)        └─ /api/... ─▶ MySQL
```

Unity는 MySQL에 직접 접속하지 않고 Express의 API만 호출합니다.

## 실행

```bash
cp .env.example .env   # 복사한 뒤 비밀번호 두 개를 채웁니다
docker compose up -d --build
docker compose ps      # mysql이 healthy, web이 running이면 준비 완료
```

- 웹: http://localhost:3000
- 상태 확인: http://localhost:3000/api/health → `{"status":"ok"}`

3000이나 3306 포트를 이미 쓰고 있으면 `.env`의 `WEB_PORT`, `MYSQL_PORT`를 바꿉니다.

## Unity 빌드 넣기

Unity WebGL 빌드 결과물(`index.html`, `Build/`, `TemplateData/`)을 `server/public/`에 넣고 `docker compose up -d --build`를 다시 실행합니다.

Unity에서 **Player Settings → Publishing Settings → Decompression Fallback**을 켜고 빌드하세요. 끄면 압축된 빌드 파일(`.br`, `.gz`)을 브라우저가 읽지 못해 로딩에서 멈춥니다.

Unity에서 API를 부를 때는 `/api/health`처럼 주소 없이 경로만 쓰면 됩니다. 같은 서버에서 내주기 때문입니다.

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

## 초기 SQL

`init/` 폴더에 넣은 `.sql` 파일은 **DB를 처음 실행할 때 한 번만** 파일 이름 순서대로 실행됩니다.

## 배포

서버에서 저장소를 받고, 서버용 비밀번호로 `.env`를 새로 만든 뒤 `docker compose up -d --build`를 실행합니다. 웹 포트(`WEB_PORT`)만 외부에 열리고 DB 포트는 서버 자신(`127.0.0.1`)에게만 열립니다.

## 주의

- `.env`의 비밀번호와 DB 이름은 DB를 처음 실행할 때만 적용됩니다. 나중에 바꾸려면 MySQL 안에서 직접 바꿔야 합니다.
- `docker compose down`은 데이터를 남깁니다. `docker compose down -v`는 **데이터를 모두 지웁니다.**
