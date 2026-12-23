# Express 서버 뼈대 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** DB 상태를 확인하는 API 하나와 Unity 빌드 제공 기능을 가진 Express 서버를 compose에 추가한다.

**Architecture:** `createApp(pool)`이 Express 앱을 만들고 `index.js`가 `mysql2` 풀을 넣어 실행한다. compose의 `web` 서비스는 `mysql`이 healthy가 된 뒤 시작한다.

**Tech Stack:** Node 24, Express 5, mysql2 3, node:test

**Spec:** `docs/superpowers/specs/2026-12-07-express-skeleton-design.md`

## Global Constraints

- 의존성은 `express`, `mysql2` 둘만 쓴다.
- DB 접속 정보는 MySQL 서비스와 같은 `.env` 변수(`MYSQL_USER`, `MYSQL_PASSWORD`, `MYSQL_DATABASE`, `MYSQL_PORT`)에 `DB_HOST`만 더해 쓴다.
- API 경로는 `/api/`로 시작한다.

## Review Focus

- DB가 죽어 있을 때 `/api/health`: 서버가 죽지 않고 503을 준다. (Step 1 테스트)
- `docker stop`: 10초를 기다리지 않고 바로 끝난다. (SIGTERM 처리, Step 5에서 `down` 시간으로 확인)
- 3000 포트가 이미 사용 중: `WEB_PORT`로 바꿀 수 있다. (Step 5에서 다른 포트로 실행)
- Unity 압축 빌드(`.br`, `.gz`): 헤더가 없어 로드에 실패한다. README에 Decompression Fallback 안내를 적는다.
- 없는 `/api/...` 경로: 404를 준다. (Step 1 테스트)

---

### Task 1: Express 뼈대

**Files:**
- Create: `server/package.json`, `server/src/app.js`, `server/src/index.js`, `server/test/app.test.js`, `server/public/index.html`, `server/Dockerfile`
- Modify: `docker-compose.yml`, `.env.example`, `.gitignore`, `README.md`

**Interfaces:**
- Produces: `createApp(pool): express.Application` (`pool`은 `query(sql)`을 가진 mysql2 promise 풀), 환경 변수 `PORT`(기본 3000), `DB_HOST`(기본 `127.0.0.1`), `WEB_PORT`(기본 3000)

- [ ] **Step 1: 실패하는 테스트 작성** (`server/test/app.test.js`)

  - `pool.query`가 성공하면 `GET /api/health` → 200, `{ status: 'ok' }`
  - `pool.query`가 실패하면 → 503, `{ status: 'error' }`
  - `GET /` → 200, `public/index.html` 내용
  - `GET /api/none` → 404

- [ ] **Step 2: 실패 확인** — Run: `npm test` (in `server/`), Expected: `app.js`가 없어 FAIL

- [ ] **Step 3: `createApp(pool)`과 `index.js` 구현**

- [ ] **Step 4: 통과 확인** — Run: `npm test`, Expected: 4 pass

- [ ] **Step 5: compose로 실제 확인**

Run: `docker compose -p shi_proj3_verify --env-file <테스트용 env, WEB_PORT=33000> up -d --build --wait`
Expected: `curl localhost:33000/api/health` → `{"status":"ok"}`, `curl localhost:33000/` → 안내 페이지. `mysql`만 멈추면 503.

- [ ] **Step 6: 정리** — Run: `docker compose -p shi_proj3_verify down -v --rmi local`
