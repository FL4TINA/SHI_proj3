# WMS 데이터베이스 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 같은 MySQL 컨테이너에 독립된 `wms` 데이터베이스(테이블 10개, 뷰 1개)를 만든다.

**Architecture:** `init/01-wms-schema.sql`이 DB와 테이블을 만들고 `init/02-wms-grant.sh`가 앱 계정에 권한을 준다. 둘 다 여러 번 실행해도 안전하게 쓴다.

**Tech Stack:** MySQL 8.4

**Spec:** `docs/superpowers/specs/2026-12-07-wms-database-design.md`

## Global Constraints

- 데이터베이스 이름은 `wms`.
- 길이 단위는 cm, 무게 단위는 kg.
- `.sh` 파일은 줄바꿈이 LF여야 한다(`.gitattributes`).

## Review Focus

- 이미 떠 있는 DB: `init/`이 다시 실행되지 않는다. 같은 파일을 직접 적용하는 명령을 README에 적고 실제로 적용한다. (Step 4)
- Windows에서 받은 `.sh`의 CRLF: 컨테이너에서 실행이 깨진다. `.gitattributes`로 막는다. (Step 1)
- 마이너스 재고, 보유보다 큰 할당: DB가 거절한다. (Step 3)
- 재고가 있는 칸이나 품목 삭제: DB가 거절한다. (Step 3)
- 같은 칸·품목·로트의 재고 행 중복: DB가 거절한다. (Step 3)

---

### Task 1: wms 스키마

**Files:**
- Create: `init/01-wms-schema.sql`, `init/02-wms-grant.sh`, `test/wms-smoke.sql`
- Modify: `.gitattributes`, `README.md`, `docs/architecture.html`
- Delete: `init/.gitkeep`

**Interfaces:**
- Produces: 데이터베이스 `wms`, 뷰 `v_location_usage(location_id, location_code, zone_code, capacity_cm3, used_cm3, free_cm3, used_weight_kg, max_weight_kg)`

- [ ] **Step 1: SQL과 권한 스크립트 작성**

- [ ] **Step 2: 새 볼륨에서 자동 생성 확인**

Run: `docker compose -p shi_proj3_verify --env-file <테스트용 env> up -d --wait mysql`
Expected: `SHOW TABLES IN wms`가 테이블 10개와 뷰 1개를 보여 주고, 앱 계정으로 조회된다.

- [ ] **Step 3: 동작 확인** (`test/wms-smoke.sql`, 앱 계정으로 실행)

  - 100×100×100 칸에 10×10×10 품목 5개 → `free_cm3 = 995000`
  - 수량 -1, 할당 > 보유, 중복 재고 행, 재고 있는 품목 삭제 → 각각 오류

- [ ] **Step 4: 떠 있는 DB(`shi_proj3`)에 적용하고 같은 확인을 반복**

- [ ] **Step 5: 정리** — Run: `docker compose -p shi_proj3_verify down -v`
