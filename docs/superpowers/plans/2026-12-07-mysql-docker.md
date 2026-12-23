# MySQL Docker 설정 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `docker compose up -d` 한 번으로 PC와 서버에서 똑같이 뜨는 MySQL 설정을 만든다.

**Architecture:** 공식 `mysql:8.4` 이미지를 `docker-compose.yml` 하나로 띄운다. 환경별 차이는 git에서 제외한 `.env`에만 둔다.

**Tech Stack:** Docker Compose, MySQL 8.4

**Spec:** `docs/superpowers/specs/2026-12-07-mysql-docker-design.md`

## Global Constraints

- 이미지는 `mysql:8.4`로 고정한다.
- 포트는 `127.0.0.1`에만 연다.
- 비밀번호는 `.env`에만 두고 `.env`는 git에서 제외한다.
- 문자셋은 `utf8mb4` (8.4 기본값이므로 별도 설정 없음).

## Review Focus

- `.env`가 없거나 비밀번호가 비어 있음: 빈 비밀번호로 뜨지 않고 어떤 값이 빠졌는지 알려 주며 멈춘다. (Step 3)
- 3306 포트가 이미 사용 중: `MYSQL_PORT`만 바꿔서 띄울 수 있다. (Step 4에서 다른 포트로 실행)
- `down` 후 다시 `up`: 데이터가 남아 있다. (Step 5)
- 첫 실행 후 `.env`의 비밀번호 변경: 적용되지 않는다. 이미지의 동작이므로 README에 적는다.
- 한글 데이터: 깨지지 않는다. (Step 5)

---

### Task 1: compose 설정과 문서

**Files:**
- Create: `docker-compose.yml`, `.env.example`, `.gitignore`, `init/.gitkeep`, `README.md`

**Interfaces:**
- Produces: 서비스 이름 `mysql`, 볼륨 `mysql_data`, 환경 변수 `MYSQL_ROOT_PASSWORD`, `MYSQL_DATABASE`, `MYSQL_USER`, `MYSQL_PASSWORD`, `MYSQL_PORT`(기본 3306)

- [ ] **Step 1: 파일 작성**

`docker-compose.yml`: `restart: unless-stopped`, 필수 변수는 `${VAR:?메시지}`, 볼륨 `mysql_data:/var/lib/mysql`, `./init:/docker-entrypoint-initdb.d:ro`, 상태 점검은 `mysqladmin ping -h 127.0.0.1`.

- [ ] **Step 2: 설정 문법 확인**

Run: `docker compose --env-file <테스트용 env> config --quiet`
Expected: 출력 없이 종료 코드 0

- [ ] **Step 3: 비밀번호가 없으면 멈추는지 확인**

Run: `docker compose --env-file <빈 env> config --quiet`
Expected: `MYSQL_ROOT_PASSWORD` 메시지와 함께 실패

- [ ] **Step 4: 실행 후 상태 확인**

Run: `docker compose -p shi_proj3_verify --env-file <테스트용 env, MYSQL_PORT=33306> up -d --wait`
Expected: `mysql` 서비스가 `Healthy`

- [ ] **Step 5: 한글 저장과 데이터 보존 확인**

앱 계정으로 테이블을 만들고 한글 한 줄을 넣는다. `down` 후 `up -d --wait` 하고 다시 조회한다.
Expected: 넣은 한글이 그대로 나온다.

- [ ] **Step 6: 정리**

Run: `docker compose -p shi_proj3_verify down -v`
