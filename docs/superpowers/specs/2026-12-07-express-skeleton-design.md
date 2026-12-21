# Express 서버 뼈대 설계

## 목적

Unity 물류창고 시뮬레이터(WebGL)가 브라우저에서 돌면서 MySQL의 창고 데이터를 API로 읽고 쓴다. 그 API를 내주는 Express 서버의 뼈대를 만든다. 테이블과 실제 API는 데이터 항목이 정해진 뒤에 추가한다.

## 구조

```
브라우저 ─▶ Express ─┬─ Unity WebGL 빌드 파일 (server/public/)
  (Unity 실행)        └─ /api/... ─▶ MySQL
```

## 목표

- `docker compose up -d` 한 번으로 DB와 웹 서버가 함께 뜬다.
- 웹 서버는 DB가 준비된 뒤 시작한다.
- `GET /api/health`로 서버와 DB 상태를 확인한다.
- Unity 빌드를 `server/public/`에 넣으면 같은 주소에서 열린다.

## 하지 않는 것

- 테이블, 창고 데이터 API (나중에 정할 것: 선반의 남은 공간, 물품 크기 등)
- 로그인, 권한
- CORS 설정 (Unity 빌드를 같은 서버에서 내주므로 불필요)

## 접근 방식

| 방식 | 장단점 | 결정 |
|------|--------|------|
| Express + `mysql2`, SQL 직접 작성 | 의존성이 둘뿐이고 테이블이 정해지지 않은 지금 고칠 것이 없다 | 선택 |
| ORM(Prisma 등) | 스키마가 없는 상태에서 설정만 늘어난다 | 제외 |
| Unity 빌드를 별도 호스팅 | CORS 설정과 배포 대상이 하나 더 생긴다 | 제외 |

## 만들 것

- `server/src/app.js`: `createApp(pool)`. `/api/health`, 정적 파일 제공
- `server/src/index.js`: 환경 변수로 DB 연결을 만들고 서버를 시작
- `server/test/app.test.js`: health 정상/DB 장애, 정적 파일 제공
- `server/public/index.html`: Unity 빌드가 들어갈 자리의 안내 페이지
- `server/Dockerfile`, `docker-compose.yml`의 `web` 서비스
- `.env.example`에 `WEB_PORT`, `.gitignore`에 `node_modules`, `README.md` 갱신

## 만드는 사람에게 맡긴 것

- Node 이미지 버전(현재 LTS), 응답 JSON의 세부 모양
