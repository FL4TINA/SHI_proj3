# 진행 상황 / 세션 인계 노트

새 세션은 이 문서부터 읽는다. 과제별 상세 기록(배운 것·막힌 것)은 [practice-log.md](practice-log.md).
마지막 갱신: 2026-12-14

**지금 작업 주제는 가상 조선소 블록 적치장이다** (브랜치 `feature/yard-synth`, 장면 `Assets/_Project/Scenes/ShipyardSite.unity`, 코드 `Scripts/ShipyardSite/`).
CLAUDE.md의 물류센터 설명(레이아웃·JSON 4종)은 앞 주제의 기준이고, 조선소 쪽 기준은 이 문서와 코드 안의 표(`ShipyardSiteLayout`, `SiteRoutes`, `Core/BlockCatalog`)다.
물류센터 작업 기록은 아래 「이전 기록: 물류센터」에 그대로 둔다.

문서 순서: 1 가상 조선소 (D 최신 → A ~ C · 합성 데이터) → 2 환경 · Git · 작업 방식 → 3 이전 기록: 물류센터

---

## 1. 가상 조선소 (지금 작업)

단계: 조선소 블록 배치 시험(12-10) → 적치장 합성 데이터 v1 · v2(12-11) → 조선소 장면 A 그레이박스 → B 블록이 움직임 → 굽기 → C 계획 JSON · 지표 · 규칙 비교(12-11, 커밋 `db210a5`) → D 블렌더 블록 · 장비 · 날씨 · 크기 카탈로그 · 적치장 52칸(12-13) → E 적치장 점검 드론(12-14) → **F 배치도대로 다시 짬(12-14)**. 장비 교체 목록은 [shipyard-equipment-swap.md](shipyard-equipment-swap.md)

### Q — 트랜스포터 겹침 다시 줄임 (2026-12-15)

- 원인 (겹침 기록 켜고 확인): 겹침 14번이 모두 「60초 막히면 그냥 지나감」 안전장치 바로 뒤. 막힌 까닭 3가지
  1) 칸 앞 통로에서 골리앗을 기다리는 차(몇 분씩 서 있음)가 1차로 야적장 통로를 막음 — 골리앗 작업을 넣으며 새로 생김
  2) 동쪽 야적장 1 출입구(E1_G0) 1차로에서 마주침
  3) 대기 자리로 가는 빈 차끼리: 자리 간격 14 m < 차 길이 22 m, 임시 야적장 동쪽 통로(통로 20 m로 넓혀 x 54) 바로 밑
- 고침
  - **돌아가기** (`TryReroute`): 막히고 12초 지나면 막은 차가 선 노드 · 가려던 노드를 빼고 목적지까지 다시 길 찾기 (남은 길 3배 + 400 m 이내, 한 번 달리는 동안 3번까지). `SiteGraph.Path(from, to, avoid)` 추가
  - **골리앗 기다리는 차는 그냥 지나가지 않음** (`working`): 그 차에 막히면 기다린 시간을 20초에서 멈춤 → 돌아가거나 기다림. 짐칸까지 내린 뒤에 working에서 뺌 (먼저 빼면 뒤차가 곧바로 지나갔음)
  - **대기 자리** x 14 ~ 84 (14 m 간격) → 100 ~ 220 (24 m 간격), z −16 → −20
- 확인 (300배속 20.9 h): 겹침 21(17 h) → **2** (한 번, 임시 야적장 통로에서 대기 자리로 가던 빈 차), 그냥 지나감 1 · 돌아감 31 · 비켜 줌 6, 생산 89 · 도크 42 (전과 비슷)

### P — 팀 답변 2차: 서쪽 가로 통로 · 동쪽 2 큰 블록 · 지그 (2026-12-15)

- **서쪽 야적장 가운데 통로 세로 → 가로** (팀 답): 줄이 2줄뿐이라 가운데 줄 통로(15 m)를 그대로 가로 통로로 씀 (등을 맞댄 줄 사이가 없으면 `midLaneAt`). 세로 통로가 빠져 칸 12 → **14** (7열 × 2줄). 전체 38 → **40**칸
- **동쪽 2 = 큰 블록 위주, 서쪽 = 작은 블록 위주** (팀 답, `YardSizeClass`). 임시 야적장은 세 곳이 다 찼을 때만 (그대로)
- **지그** (팀 답: 곡블록 · 대형 메가 블록을 받치는 H빔 · 두꺼운 강관 고정식 · 조절식 지그): 곡블록은 밑면이 뜬 자리, 큰 블록(바닥 300 m² 이상)은 모든 받침 자리를 지그(325 kg, H빔 기둥 모양)로. 평블록은 반목 + 잭 그대로, 세운 블록 서포트도 지그 무게로 셈 (`SiteSupports.Kind`, `JigStand`). 무게 상한 검사의 받침 상한도 모두 지그로 봄. TODO(팀 확정): 지그 높이 한계 6 m · 간격
- 확인 (300배속 17 h): 생산 83 · 도크 35, 하중 초과 0 · 겹침 21 · 오류 0. 야적장 블록 크기(작은/중간/큰): 서 7/4/3(큰 = B22x14) · 동1 4/6/0 · 동2 1/7/4 · 임시 0/0/4

### O — 팀 답변 반영: 통로 폭 · 이격 · 무게 · 골리앗 작업 (2026-12-15)

- **통로 · 출입구 폭** (팀 답): 서쪽 · 동쪽 1 = 15 m, 동쪽 2 · 임시 = 20 m. 안쪽 줄 통로 · 가운데 통로도 같은 폭, 사람과 트랜스포터가 같이 씀 (`SiteStation.YardAisleWidth`). 블록 폭(짧은 변)이 통로 폭보다 작아야 그 야적장에 둠 (`ShipyardSim.FitsAisle`) → 폭 16 · 18 m 블록은 동쪽 2 · 임시에만
- **블록 사이 이격 1 m** (팀 답, 전엔 2 m): 칸 = 그 야적장에 들어갈 가장 넓은 블록 + 사방 0.5 m (`ShipyardSiteLayout.BlockGap`). 울타리와는 1 m, 공장 건물 벽 쪽 끝 줄만 벽에 붙임 (`SiteRoutes.WallBeyond`)
- 칸 수 50 → **38** (서 12 · 동1 10 · 동2 12 · 임시 4): 20 m 통로가 넓어 동쪽 2 · 임시가 크게 줆
- **그랜드 블록 없음** (팀 답): 선행탑재 공정장은 블록을 하나씩 받아 선행 의장 작업(peJoinTime)만 하고 도크로
- **1대가 블록 하나** (팀 답, 합동 운반 지움). 무게 = 블록 + 받침(반목 55 kg · 잭 95 kg · 지그 325 kg, `SiteSupports.CountYard`), 가장 작은 맞는 등급이 맡음. 블록은 뽑을 때 블록 + 받침 상한이 350 t를 넘으면 다시 뽑음 (`BlockCatalog.MaxCarryT`, 사용자 선택). TODO(팀 확정): 지그 = 세운 블록 서포트로 봄
- **골리앗이 실제로 듦** (팀 답 + 사용자 선택 「싣기 · 내리기 둘 다」): 800 t급, 인양 장구 8 t(와이어 3 + 스프레더 빔 5). 트랜스포터는 칸 앞 통로에 서고 골리앗이 칸 ↔ 짐칸을 옮김 (`YardGoliath`, `ShipyardSim.GoliathLoop`). 들 때 블록을 차 방향(긴 변이 진행 방향)으로 돌림. 야적장마다 1대라 차가 골리앗을 기다림. 모델에 트롤리 · 로프 · 훅 · 스프레더를 붙이고 앞뒤 다리 벌림을 26 m로 줄임(끝 줄까지 닿게). `GoliathTravel` 지움
- 천장 크레인 하중은 안 봄 (팀 답)
- 확인 (300배속 19 h): 생산 86 · 선행탑재 40 · 도크 40, 골리앗 들기 W 26 · E1 38 · E2 46 · T 10, 하중 초과 0 · 겹침 13 · 오류 0. 13 h쯤부터 야적장 38칸이 꽉 찬 채로 계속 돎

### N — 웹 도로 깨짐 · 배속 버튼 · 골리앗 · 트랜스포터 등급 · 야적장 통로 (2026-12-15)

- **웹에서 도로가 깨져 보임**: WebGL은 역방향 Z가 없어 깊이 정밀도가 낮음 (near 0.3 / far 4000 m에서 도로가 땅보다 2 cm 위). 카메라 near를 높이에 맞춰 키움(높이 × 0.02, 0.3 ~ 8 m, 1인칭 0.3 m, `ShipyardSiteHud.LateUpdate`) + 도로 0.02 → 0.08 m, 표시선 0.04 → 0.14 m, 흐름 화살표 0.2 m. 웹 빌드에서 깨짐 없는 것 확인
- **300× 버튼 잘림** (웹 960 폭): 오른쪽 패널이 없으면 시각 막대를 넓게(오른쪽 여유 120), 좁으면 버튼 폭을 줄임
- **모든 야적장에 골리앗** (팀 요청, 임시 야적장 포함): `ShipyardFleetImport.PlaceYardGoliath`가 야적장마다 SHI 800 t 골리앗을 폭에 맞춰 줄여 레일 위에. 다리는 바깥이 비면 4 m 밖, 공장 벽이면 1 m 안. 경간 W 148 · E1 131 · E2 103 · T 99 m
- **트랜스포터 등급** (팀 요청): 150 t급 3대(T1 ~ T3, 초록 표시판) · 250 t급 2대(T4 · T5, 파랑) · 350 t급 1대(T6, 빨강), 대기 자리 P6 추가 (`ShipyardSiteLayout.TransporterCapacityT`). 일감은 블록 중량 이상인 차 중 가장 작은 등급이 맡음. 블록 중량 분포: 150 t 이하 52.5 % · 150 ~ 250 t 40.3 % · 250 ~ 350 t 7.0 % · 350 t 초과 0.13 %
- **합동 운반** (사용자 선택): 350 t보다 무거운 블록(대부분 그랜드 블록 = 이어 붙인 블록 중량 합)은 2 ~ 3대(대수 · 합이 가장 작은 조합)가 출발지 앞에 모여 앞뒤 일렬(22.5 m 간격)로 붙어 옮김 (`PickTeam` · `RunTeamTask` · `SyncFollowers`). 필요한 차는 찜해 두어 다른 일감이 못 가져감. TODO(팀 확정): 받침대 · 인양 장구 무게는 아직 안 넣음
- **야적장 가운데** (팀 요청): 서쪽 = 가운데 세로 통로 12 m(북쪽 도로로 나감), 동쪽 1 = 가운데 관측 건물 16 × 16 m · 높이 20 m(그 자리 칸 · 통로 뺌), 동쪽 2 = 가운데 가로 통로 12 m. 노란 테두리 + 점선. 통로 폭 `MidPassageWidth` TODO(팀 확정). 칸 54 → **50** (서 10 · 동1 8 · 동2 20 · 임시 12)
- 블록 패널에 「운반 ○ t급 / 2대 이상 합동」 줄 추가
- 확인 (300배속 10.5 h): 생산 78 · 그랜드 12 만들고 11 반출 · 합동 운반 9번 · 하중 초과 0 · 겹침 11 · 오류 0, 모든 칸에 길 있음

### M — 블록 클릭하면 크기 · 높이 · 무게 패널 (2026-12-15)

- 시뮬레이션 중 블록을 클릭하면 오른쪽 위에 패널: 크기 코드(작은 · 중간 · 큰), 모양 · 곡블록, 길이 × 폭(바닥 면적), 높이, 무게, 지금 상태, 칸 (`ShipyardSiteHud.HandleWorldClick` · `PickBlock` · `DrawBlockPanel`). 고른 블록 위에 노란 이름표
- 콜라이더 없이 블록마다 상자(폭 × 높이 × 길이)와 광선을 계산해 가장 가까운 것을 고름. 드래그(카메라 회전)는 고르지 않음, 빈 곳을 누르면 닫힘. 1인칭에서 시선 잠금 중이면 화면 가운데로 고름
- 「화면(U)」에서 공정 패널을 꺼도 블록 패널은 보임 (직접 누른 것이라서)
- 확인: Play에서 E2-C01 블록 B-037(B12x10, 12 × 10 m, 2.0 m, 70.2 t)을 골라 패널 표시, 빈 곳 광선은 안 고름. 실제 마우스 클릭은 못 해 봄

### L — 안쪽 도로 4개 지우고 야적장을 건물 벽까지 넓힘 (2026-12-15)

사용자가 배치도에 검은색으로 표시한 도로를 지움: 서쪽 안길(z 279), 도크 서쪽 길(x −152), 동쪽 안길(z 283), 동쪽 야적장 2 서쪽 길(x 236). 남은 도로 = 남쪽 · 큰길 · 해안 · 서쪽 끝 · 도크 동쪽 · 동쪽 끝
- 야적장: 서쪽 R(−280, 268, −140, 376) (선행탑재 벽 · 도크 앞마당까지), 동쪽 1 R(−28, 272, 100, 376) (조립 공장 · 도장 공장 벽까지), 동쪽 2 R(228, 166, 328, 376) (공장 벽까지). 칸 43 → **54** (서 12 · 동1 10 · 동2 20 · 임시 12)
- 문 앞마당 (사용자 선택, 도로 표시 없는 콘크리트, `ShipyardSiteLayout.Aprons` · 길 찾기용 `ApronLanes`): 선행탑재 동문 앞 x −166 ~ −140 (큰길 ↔ 반입·반출대 ↔ 서쪽 야적장 동쪽 통로), 도장 남문 앞 z 272 ~ 292 (동쪽 야적장 2 서쪽 통로 ↔ 셀 4개)
- 조립 공장 동문 반출대 → 동쪽 야적장 2 서쪽 통로(x 232) → 도장 앞마당. 동쪽 야적장 1은 남쪽 출구 대신 줄 통로 서쪽 끝을 도크 동쪽 길에 이음 (`YardWestRoadX`). 서쪽 야적장은 동쪽 통로만 남쪽(앞마당)으로 나감 (`YardSouthSides`)
- 왕복 2차로는 도로 · 앞마당 길을 따라가는 길만 (`SiteRoutes.IsTwoLane`). 흐름 화살표 다시 그림
- 확인: 모든 받침대끼리 길 있음, 300배속 10.4 h 생산 90 · 야적 47 · 그랜드 12, 겹침 10, 오류 0
- 제약 조건 점검 (팀 문서 3가지): ① 출입구 폭 ≥ 가장 넓은 블록 폭 — **안 맞음** (출입구 = 통로 끝 8 m, 가장 넓은 블록 폭 18 m) ② 크레인 · 트랜스포터 허용 하중 — **없음** (코드에 하중 값 없음, 가장 무거운 블록 387 t) ③ 블록 간 1 m 이격 · 출입구와 이어진 통로 — **맞음** (칸 = 가장 큰 블록 + 사방 1 m → 블록 사이 최소 2 m, 줄 통로가 세로 통로 → 도로로 이어짐. 벽에 붙여 두기는 안 씀)

### K — 트랜스포터 겹침 고침 (2026-12-15)

사용자: 「트랜스포터가 한번씩 겹친다」. `ShipyardSim`에 겹침 검사(차체 22 × 6.5 m 사각형, 분리축)와 지표 `OverlapEvents` · `TimeoutPasses` · `YieldCount`를 넣고 300배속 10.4 h로 원인을 찾음 (Inspector `logOverlaps` 켜면 「[겹침]」 로그)
- 원인: ① 양방향 길 한가운데를 마주 달려 서로 막고 10초 뒤 그냥 통과 ② 대기 자리(z −9, 간격 14 m)가 도로에 붙어 있고 차를 옆으로(90°) 세워 서로 · 지나가는 차와 겹침 ③ 앞차 검사가 앞쪽만 봐서 옆 · 교차 · 제자리 회전을 못 봄 ④ 300배속에서 한 프레임에 10 m 넘게 가는데 1.5 m 앞만 검사
- 고침
  - 도로 노드끼리 길은 **왕복 2차로**: 오른쪽으로 `LaneOffset` 4 m 비켜 달림 (`SiteRoutes.IsRoad`, `ShipyardSim.Waypoints`)
  - 1차로(야적장 통로 · 받침대 진입로)는 길 찾기 비용 5배 (`SiteGraph.EdgeFactor`) → 지나가는 차는 도로로
  - 움직이거나 돌기 전에 그 자세로 다른 차와 겹치는지 검사 (`WouldHit`, 이번 프레임 실제 이동 거리로)
  - 서로 막는 고리(교착)면 20초 뒤 우선순위 낮은 차(대기 자리로 가는 차 < 빈 차 < 실은 차)가 왔던 길로 26 m 물러나 비켜 줌 (`BackOff`). 막은 차가 일하는 중이면 그냥 기다림. 60초 넘으면 마지막 안전장치로 통과
  - 대기 자리 z −9 → −16, 차를 도로 쪽(북쪽)으로 세움
- 결과 (300배속 10.4 h): 겹침 197 → **8**, 그냥 통과 282 → 8, 비켜 주기 35회. 생산 87 · 그랜드 반출 14로 흐름은 그대로. 남은 8건은 서 있는 차(대기 자리 · 반출대)를 꺾으며 스치는 경우

### J — 임시 야적장 · 트랜스포터 대기 자리 옮김 (2026-12-14)

사용자: 「노란 트랜스포터 지우고 그 빈 직사각형을 임시 야적장으로」 → 노란 차는 시뮬레이션 트랜스포터 T1 ~ T5(대기 자리)라 지우지 않고 대기 자리만 옮김 (사용자 선택), 임시 야적장 = **넘칠 때만 쓰는 대기장** (사용자 선택)

- **임시 야적장** (8번 공정, 코드 `T`, `ShipyardSiteLayout.TempYardCode`): 큰길 남쪽 빈 땅 R(−32, 16, 64, 128) (도크 동쪽 길 ~ 식당 사이, 예전 블록 견본 자리). 같은 칸 생성기 → 3줄 × 4열 = **12칸** (`T-A01` ~ `T-C04`), 양끝 통로가 남쪽 도로 · 큰길에 이어짐. 전체 칸 31 → 43
  - 칸 고르기: 임시 야적장 칸은 거리 벌점 10만 m (`ShipyardSim.tempYardPenalty`) + 크기 구분 없음 → 정규 야적장 3곳에 빈 칸이 없을 때만. 처음 적치장에서는 비워 둠
  - 드론 촬영 구역(`YardBounds`)에서는 뺌 (정규 야적장 3곳만)
  - 확인 (Play 300×, 4.6시간): 처음에 정규 칸이 꽉 차 있어 첫 도장 블록부터 임시 야적장으로 감, 정규 27/31 · 임시 8/12, 반목·잭 위에 놓임, 오류 0
- **트랜스포터 대기 자리**: 큰길 남쪽 z 133 → 남쪽 도로 남쪽 z −9 (x 14 ~ 70 그대로, `SiteRoutes`)
- **드론 스테이션**: (58, 0, 141) → (90, 0, 141) (임시 야적장 동쪽 통로 x 60을 비킴, `DroneSetup.ShipyardDockPos`, 메뉴 `SHI/Drone/3 Place In Shipyard Site`)
- **모든 야적장을 빈 채로 시작** (같은 날 사용자 요청): `ShipyardSim.startWithBlocks = false` → `SpawnInitialYard`가 아무것도 안 놓음, Put Blocks In Stockyard로 장면의 처음 블록을 지움. 다시 채우려면 인스펙터에서 켜고 같은 메뉴. 확인 (Play 300×, 3.7시간): 정규 22 · 임시 0, 오류 0
- 야적장 면적 (사각형 그대로): 서쪽 W 114 × 84 = 9,576 m² (8칸) · 동쪽 1 E1 112 × 84 = 9,408 m² (8칸) · 동쪽 2 E2 82 × 210 = 17,220 m² (15칸) · 임시 T 96 × 112 = 10,752 m² (12칸) → 합 46,956 m², 43칸. 칸 하나 20 × 32 m = 640 m² (칸 합 27,520 m², 나머지는 통로 8 m · 가장자리)
- **선행탑재 공정장 (PE)** (같은 날 사용자 요청): 서쪽 조립 공장(No 1)을 바꿈 (`SiteStation.PreErection`, Code `PE`). 블록 조립은 동쪽 공장만
  - 흐름: 야적장 → 트랜스포터 → 반입·반출대(동문 안, 하나) → 천장 크레인이 정반 칸 2개 중 하나에 길이 방향으로 이어 놓음 → 붙이기(`peJoinTime` 900 s) → 그랜드 블록 `G-001` → 반출대 → 도크(탑재)
  - 칸 하나에 블록 2개, 처음 두 블록이 모두 20 m(`peShortLength`) 이하면 3개. 길이 합은 60 m(최대 길이 × 2) 안: 맞는 블록이 없으면 2개로 닫음. PE 정반은 두 배 길이, 칸 가운데 x −205(크레인 범위)
  - 반출 = 야적장 → 선행탑재(계획 납기에 반입대 도착). 도크 패널 「탑재 누계」는 그랜드 블록 수
  - 흐름 화살표: 야적장 → 도크, 서쪽 공장 → 도장 뺌. 서쪽 야적장 → 선행탑재, 선행탑재 → 도크 추가
  - 확인 (Play 300×, 7.9시간): 조립 73 · 적치 41/43 · 선행탑재로 26 · 그랜드 9 · 도크로 8, 오류 0. 조립 칸이 4 → 2로 줄었는데도 야적장이 거의 참 (계획 납기 전에는 안 나가므로)
  - TODO(팀 확정): 그랜드 블록 중량(최대 약 770 t)이 트랜스포터 400 t급을 넘음 → 실제는 여러 대 합동·골리앗. 지금은 한 대가 실어 감
- 야적장 이름표 아래에 가로 × 세로 · 넓이 (HUD `DrawLabels`)
- **블록 뽑기 점검 · Play마다 다른 블록** (2026-12-15): 10만 개 표본에서 허용 안 된 크기 코드 · 높이 · 중량 범위 밖 0, 코드 출현 비율 ±0.1 %p, 곡블록 15.0 %. Play에서 만든 블록 36개도 허용 코드 · 코드 길이·폭 그대로 (세운 선수는 폭·높이가 바뀌어 보임)
  - 높이 2 ~ 5 m 자르기 때문에 RB11 · 12 · 29(원래 4.9 ~ 5.0 m)는 4.6 ~ 5.0, RB15 · 30(2.0 ~ 2.1 m)은 2.0 ~ 2.4만 나옴
  - `ShipyardSim.randomSeed`(기본 켬): Play마다 시드를 새로 뽑음, HUD 아래 줄에 「시드 N」. 칸 고르기 규칙을 바꿔 다시 돌릴 때는 같은 시드(규칙만 비교). 같은 결과를 보려면 끄고 `seed`에 그 값
- **동쪽 야적장 1 ↔ 도장 공장 사이 남북 도로(x 92) 뺌** (2026-12-15 사용자 요청, `ShipyardSiteLayout.Roads`). 다시 구운 뒤 자리 49곳 사이 · 도크 · 대기 자리 길 모두 있음, Play 5.4시간 오류 0
- **안벽 하나 추가** (2026-12-15 팀 요청): 제일 왼쪽 FLNG선 바로 오른쪽 x −198 ~ −176, z 400 ~ 615 (`ShipyardSiteLayout.Jetties`, 배 쪽 가장자리에 계선주). 해안 난간은 안벽 자리마다 비움. 장식이라 길 그래프에는 없음
- **흐름 화살표 추가** (같은 요청): 정문(검문소) → 동쪽 도로 → 큰길 → 동쪽 조립 공장 서문(강재 야적장), 동쪽 야적장 1 → 선행탑재, 동쪽 야적장 2 → 큰길 → 선행탑재. 이제 정문 → 조립 → 도장 → 정규 야적장 3곳 → 선행탑재 (→ 도크)가 모두 이어짐 (임시 야적장은 화살표 없음)
- **흐름 화살표 단계별 색** (2026-12-15 사용자 요청, 겹치면 못 알아봄): 자재 반입 파랑 · 조립→도장 초록 · 도장→야적장 보라 · 야적장→선행탑재 주황 · 선행탑재→도크 진분홍 (`ShipyardSiteLayout.FlowStages` / `FlowStage`). 화면 아래 도움말 줄 위에 「바닥 화살표」 범례 세 줄 (오빗 보기에서만, 웹 화면 960 × 600에서도 안 잘림)
- 웹 배포 (2026-12-15): 선행탑재 · 야적장 크기 · 시드 · 도로 제거 → 데모 91b6b29, 안벽 · 단계별 색 화살표 · 범례 → 데모 919476b (Pages 파일 크기 맞음, 로컬에서 범례 세 줄 다 보임)
- 다시 실행: Bake Scene → Put Blocks In Stockyard → Place Showcase → Fleet Place → Drone 3 Place → Bake Bottom Profiles

### I — 핀 지그 · 반목 · 서포트/스크류 잭 (2026-12-14)

팀 요청: 「핀 지그 (Pin Jig), 반목 (Keel Block / Support Block), 서포트 / 잭 (Support / Screw Jack)도 구현」 + 평블록 vs 곡블록 표(평블록 = 평평한 정반, 곡블록 = 높이 조절식 핀 지그)

- **조립 칸 두 종류** (`SiteStand.PinJig`, 공장마다 두 번째 칸): 첫 칸 = **평블록 정반**(강판 바닥 윗면 1.6 m + 콘크리트 기둥, 빌더 `Platen`), 둘째 칸 = **핀 지그**(`PinJigBed`: 2 m 간격 핀 10 × 16 = 160개, 하우징은 구운 메시 하나, 핀 막대는 `Dynamic`)
  - 핀 높이 = 조립 중인 블록 밑면 높이 (`PinJig.Step`, 0.05 m/s, 블록이 자라는 배율까지 반영). 블록이 없는 자리 핀은 내려감. 평블록이 오면 핀이 모두 같은 높이 → 정반처럼
  - 블록 뽑기 (`ShipyardSim.DrawBlock`): 카탈로그 순서 그대로 뽑고, 정반 칸이 **곡블록(세우지 않는 것)**을 뽑으면 그 공장 핀 지그 대기 줄로 넘기고 다시 뽑음 → 출현 비율은 그대로, 곡블록은 핀 지그에서만. 핀 지그 칸은 대기 줄이 있으면 그것부터, 없으면 아무 블록. 공정 패널에 칸 종류 · 대기 수 표시
- **블록 밑면 지도** (`BlockBottomProfiles`, `Art/ShipyardBlocks/BlockBottomProfiles.asset`): 모양마다 폭 16 × 길이 24 칸, 위로 쏜 선이 처음 닿는 메시 높이 ÷ 블록 높이. 메뉴 `SHI/Shipyard Blocks/Bake Bottom Profiles`가 계산해 `ShipyardSim.bottomProfiles`에 넣음 (WebGL은 메시를 못 읽어서 미리 계산). 세우는 선수·선미 6종은 뺌 → 38종. RB 곡블록은 밑면이 U자로 휘어 가장자리가 3 ~ 4 m 높음
- **적치장 받침** (`SiteSupports.BuildYard`, 블록마다 메시 하나): 블록이 칸에 내려질 때 만들고 실려 나가면 지움. 받침 자리 = 폭 방향 2 ~ 6줄 × 길이 3 m 간격 (넓은 블록은 트랜스포터가 들어가는 가운데 ± 3.4 m를 비움)
  - **반목**: 밑면이 바닥(최저점)에서 0.3 m 안인 곳. 콘크리트 0.7 m + 나무 덧판, 윗면 = **KeelTop 1.0 m** (적치장 블록 바닥 높이가 0 → 1.0 m로 바뀜, `SiteStand.Top`)
  - **스크류 잭**: 밑면이 더 높은 곳(곡면), 5.5 m까지. 바닥판 · 노란 몸통 · 나사 기둥 · 윗판
  - **서포트**: 세운 선수·선미 블록 양옆에 3개씩 비스듬히 (블록 높이 절반을 받침) + 밑 모서리 반목 한 줄
  - 처음 적치장 31개: 반목 158 · 잭 226 · 서포트 18 (평블록도 밑이 트인 곳은 잭이 받침)
- **도크 반목**: 짓는 중인 선체 밑 받침을 가운데 용골 줄 + 양옆 빌지 줄, 콘크리트 + 나무 덧판으로 바꿈
- TODO(팀 확정): 핀 간격 2 m, 반목 크기, 받침 간격 3 m, 잭 최대 5.5 m, 서포트 각도, 정반 칸 · 핀 지그 칸을 공장마다 하나씩 둔 것
- **블록 견본 44종 옮김** (같은 날 사용자 요청): `BlockShowcase`를 큰길 남쪽(부지 안)에서 조선소 남쪽 밖, 회사별 장비 전시(FleetPark) 오른쪽 x −50 ~ 110 · z −205 ~ −71로. 묶음 두 개(앞 = 팀 RB 30종, 뒤 = 옛 Blender 블록 14종), 이름표에 모양 번호(RB01 · #101) · 이름 · 곡블록 표시. Play에서도 보임 (장비 전시는 Play 때 숨김 그대로)
- 다시 실행: Bake Scene → Put Blocks In Stockyard → Place Showcase → Fleet Place In Shipyard Site → **Bake Bottom Profiles** (굽기가 ShipyardSim 값을 지우지는 않지만 순서상 마지막에)

### H — 팀 요청 반영: 골리앗 · 크기별 야적장 · 울타리 제거 · 선수·선미 세움 · 트랜스포터 5대 (2026-12-14)

- **서쪽 야적장 골리앗** (`ShipyardFleetImport.PlaceYardGoliath`, 메뉴 `SHI/Shipyard Fleet/Place In Shipyard Site`가 같이 놓음 → 장면 루트 `YardGoliath`): SHI 800 t 모델(`shi_goliath_800`, 원래 경간 195 m · 높이 100 m)을 야적장 폭 + 양옆 4 m에 맞춰 같은 비율 0.63으로 줄임 → 경간 122 m · 높이 63 m. 양옆 레일 위를 z로 오감(`GoliathTravel`, 0.4 m/s, 끝에서 10분 멈춤). 블록은 들지 않음 (보여 주기용). TODO(팀 확정): 실제 경간은 야적장보다 넓음
- **크기별 야적장** (`BlockCatalog.SizeClass`: 180 m² 이하 작은 · 300 m² 이상 큰, `ShipyardSiteLayout.YardSizeClass`: 서쪽 = 큰, 동쪽 1 = 중간, 동쪽 2 = 작은): 칸 고르기에 등급 한 단계 차이마다 거리 벌점 1000 m (`ShipyardSim.sizeMismatchPenalty`) → 맞는 야적장이 차면 다른 곳에도 둠. 처음 적치장도 큰 블록부터 맞는 야적장에 (서쪽 큰 8 / 동쪽 2 작은 6 · 중간 9 · 큰 0)
- **울타리 뺌**: 굽기만 하고 `Fence Stockyard` 메뉴는 더 안 돌림 (메뉴는 남겨 둠). 야적장 노란 테두리 선은 그대로
- **선수·선미 세움** (`Shape.StandDeg`): RB11 · RB12 · RB19 · RB29는 길이 축으로 90°, 옛 111 · 112는 눕힌 것을 되돌림. 크기는 눕힌 자세에서 코드 L × B · 높이 h로 맞춘 뒤 세움 → 바닥 L × h, 높이 B (최대 18 m). 블록 구조 `B-001 → Stand(세움 회전) → Size(배율) → 모델`. 조립부터 반출까지 계속 선 자세
- **트랜스포터 5대** (`SiteRoutes.Parking` P1 ~ P5, 큰길 남쪽 x 14 · 28 · 42 · 56 · 70): SHI 400 t급 차대 메시 그대로
- 다시 실행: Bake Scene → Put Blocks In Stockyard → Place Showcase → Fleet Place In Shipyard Site (Fence Stockyard는 빼기)

### G — 블록을 팀 RB 30종으로 바꿈 (2026-12-14)

팀 답(2026-12-14): 1 크기 코드 표를 새 블록에 맞춰 넓힘 · 2 야적장 칸 키움 · 3 크기에 따라 보정한 중량 · 4 크기 코드에 맞춰 늘이고 줄임 · 5 새 블록은 RB(SB `Assets/Ship_block30`은 안 씀)

- **모델**: 팀 blend(`data/조선소_블록_RB01-RB30.blend`)를 `Models/ship_blocks_rb30.blend`로 복사 → `Models/tools/export_rb_blocks.py`(Blender CLI)로 `Art/ShipyardBlocks/ModelsRB/RB01_open.fbx` … `RB30_deck.fbx` + `rb_blocks.json`(치수·중량·삼각형 수)
  - 원점 = 바닥 가운데, 길이 = Unity x. 재질 381개 → 블록마다 역할 4개로 합침(`Paint_Skin`·`Paint_Deck`·`Paint_Frame`·`Weld`, 색은 평균). 이름에 Paint가 든 슬롯만 도장 때 강재색 → 원래 색
  - 색: 팀 blend의 Base Color 값을 sRGB로 보고 선형으로 바꿔 넣음 (그대로면 Unity에서 옅게 보임, 사용자 요청으로 진하게). 더 어둡게 하려면 스크립트 `DARKEN`
  - 주의: Blender `mesh.materials.clear()`는 면의 재질 번호를 모두 0으로 되돌린다 (스크립트에서 다시 넣음)
  - 옛 블록 14종(`Art/ShipyardBlocks/Models/Blk_*`)은 더 안 씀 (파일은 남겨 둠). 선수·선미 눕히기(`SiteBlock.Lie`)도 없앰 (RB는 이미 눕힌 자세)
- **크기 카탈로그 v2.0** (`Core/BlockCatalog.cs`): 크기 코드 15종 B10x6 ~ B28x18 + 긴 패널 B30x6 (B16x16은 맞는 모양이 없어 뺌). 모양마다 허용 코드 = 원래 크기와 가로세로 비율 ±20 %, 면적 0.7 ~ 1.45배 (+ 가장 가까운 코드)
  - 높이 = 모양 원래 높이 ± 0.3 m (2 ~ 5 m). 중량 = 모양 원래 중량 × (늘인 부피 / 원래 부피) × 0.95 ~ 1.05 → 1만 개 뽑으면 평균 154 t (37 ~ 379 t), 곡블록 14.5 %
  - TODO(팀 확정): 새 코드 출현 비율, RB15 ~ RB30 기본 가중치 · 곡면 여부는 우리 가정
- **야적장 칸**: 가장 큰 코드 + 사방 1 m → 32 × 20 m (전 22 × 18 m). 칸 수 54 → **31** (서쪽 8 · 동쪽 1 8 · 동쪽 2 15)
- **블록 전시**(`BlockShowcase`): 30종을 원래 크기로, 폭 넓은 순서로 줄 채움 6줄 (x −56 ~ 62, z 17 ~ 124)
- **자전거·오토바이 주차장**: 하늘색 지붕(위에서 물처럼 보임) → 회색 캐노피 두 줄 (한쪽 자전거·거치대, 한쪽 오토바이·흰 칸 선), 아스팔트 바닥, 통로 점선, HUD 이름표 「자전거·오토바이 주차장」
- 다시 실행: Bake Scene → `SHI/Shipyard Blocks/Put Blocks In Stockyard`(blockModels를 RB로 채움) → Fence Stockyard → Place Showcase → Fleet Place In Shipyard Site
- 확인 (Play, 300×): 1일차 10:39에 조립 19 · 도장 11 · 반출 10, 적치 30 / 31칸, 콘솔 오류 0. 웹 빌드 · 데모 배포함 (데모 커밋 `72d2830`, `4dac1c7`)
- **옛 블록 14종도 같이 씀** (같은 날 사용자 결정, 옵션 1): 모양 번호 101 ~ 114(`Blk_01 ~ 14`, `Art/ShipyardBlocks/Models`), 옛 기본 가중치 그대로 → 1만 개 뽑으면 옛 블록 34 %, 곡블록 14.4 %, 평균 150 t
  - 옛 모양은 v1 크기 코드만 (그래서 B16x16 다시 넣음, 비율 6 %: B18x12 14 → 12 %, B20x16 16 → 12 %에서 뺌). 높이 = 코드 기준 높이 ± 0.3 m (곡면 + 1 m), 중량 = 바닥 면적 × 0.576 ~ 0.633 t/m². 선수(111)·선미(112)는 눕힘(`SiteBlock.Lie`)
  - `Put Blocks In Stockyard`가 두 폴더 모델 44개를 `blockModels`에 넣음. 처음 적치장은 모양을 섞은 순서로 하나씩 (44종 > 31칸이라 일부만). 전시(`BlockShowcase`)는 자리가 없어 RB 30종만
  - TODO(팀 확정): 옛 블록을 섞어 쓰는 것 자체를 팀에 확인
  - 확인 (Play, 300×): 0.9 h에 조립 10 · 도장 4 · 반출 2, 블록 39개 중 옛 블록 11, 콘솔 오류 0. 웹 빌드 안 함
- **배포 주의**: 빌드를 복사하면 `shipyard/index.html`이 Unity 템플릿으로 덮이므로 loader · data · framework · wasm 주소 뒤에 `?v=<시각>`을 매번 다시 붙인다. 안 붙이면 이전 빌드를 캐시한 브라우저(Pages max-age 600)가 옛 파일과 새 파일을 섞어 시작할 때 `memory access out of bounds … callMain`으로 멈춤 (2026-12-14 겪음)

### F — 실제 야드 배치도대로 다시 짬 (2026-12-14)

사용자가 실제 야드를 보고 손으로 그린 배치도를 1 px ≈ 0.4 m로 옮김 (전체 약 700 × 460 m, 북쪽이 바다). 기준 표는 `ShipyardSiteLayout.cs` 한 곳. TODO(팀 확정): 축척 없는 그림이라 치수는 모두 추정

- **공정 7개** (`SiteStation.Role`): 1 서쪽 조립 공장 · 2 동쪽 조립 공장(강재·절단·소조립·대조립 베이, 지게차 2대) → 3 도장 공장(셀 4개, 남문으로 들어가 북문으로 나감) → 4 서쪽 야적장 · 5 동쪽 야적장 1 · 6 동쪽 야적장 2 → 7 도크(탑재). 공장 지붕은 초록 슬레이트색. 숫자키 1 ~ 7
- **그 밖**: 도크(구덩이 깊이 12 m · 갑문 · 짓는 중인 선체 · 골리앗 크레인), 도크 양옆 길은 차선 구분선(점선 두 줄 + 양끝 실선), 자전거 주차장 3곳, 큰 건물(용도 모름) · 식당 · 본관(이름표만), 남동쪽 검문소, 바다에 LNG선 3척 + 안벽(부두) 하나
- **길 그래프** (`SiteRoutes`): 도로 표(`SiteRoad`)의 교차점 + 받침대 · 통로가 닿는 점을 노드로 만들어 도로마다 차례로 잇는다. 조립 공장마다 반출대(`SiteShop`), 반출은 도크 동쪽 가장자리 OUT. 야적장은 같은 칸 생성기를 3곳에 (칸 22 × 18 m, 통로 8 m, 높이에 맞춰 줄 수 최대) → W 15 · E1 15 · E2 24 = **54칸**
- **시뮬레이션** (`ShipyardSim`): 천장 크레인 · 반출대가 공장마다 (`Rig.Cranes`), 반출대 → 셀은 오래 기다린 공장부터. 공정 패널 상태 줄은 `StationStatus(SiteStation)`
- 지게차 자리(`SiteForkRoutes`)는 동쪽 조립 공장 베이 사각형에서 계산. 드론 촬영 구역 = 야적장 3곳을 덮는 사각형(`YardBounds`: 줄 8개, 432장, 5.2 km). 울타리는 야적장마다 (출입구 12개). 블록 전시(`BlockShowcase`)는 큰길 남쪽(x −54 ~ 0), 장비 전시(`FleetPark`)는 남쪽 울타리 밖 · 해상 크레인은 서쪽 LNG선 너머로 옮김
- 다시 실행한 메뉴 (순서): `Tools/Shipyard Site/Bake Scene` → `SHI/Shipyard Fleet/Use SHI Equipment In Site` → `SHI/Shipyard Blocks/Refill Stockyard` → `SHI/Shipyard Site/Fence Stockyard` → `SHI/Shipyard Blocks/Place Showcase In Shipyard Site` → `SHI/Shipyard Fleet/Place In Shipyard Site`. 그 뒤 장면의 Player 위치 · 카메라 · HUD 전체 보기 값(바라보는 점 (35, 0, 190), 거리 640)을 직접 맞춤
- 확인 (Play, 300×): 1시간 남짓에 조립 12 · 도장 6 · 반출 2, 두 공장 · 셀 4개 · 야적장 3곳 · 도크까지 모든 길 이어짐(길 없음 0). 처음 적치장이 꽉 차 있어 반출로 칸이 빌 때까지 셀에서 기다리는 것은 전과 같음
- 웹 빌드 · 데모 배포함 (데모 커밋 `73ef50b`)
- 같은 날 뒤에 바꿈: 바다 LNG선 3척 → **FLNG선**(길이 210 m, 공정 모듈 두 줄 · 파이프 랙 · 선수 터렛 · 플레어 타워 70 m · 선미 거주구와 헬기 갑판 · 하역 크레인 2기, `ShipyardSiteBuilder.Flng`). 장비 전시의 골리앗 크레인은 부지 동쪽 밖(x 405 ~), 해상 크레인은 동쪽 FLNG선 너머 바다(x 340 ~)로 옮김. 다시 실행: Bake Scene → Refill Stockyard → Fence Stockyard → `SHI/Shipyard Fleet/Place In Shipyard Site`
- 알려진 문제: `Use SHI Equipment In Site`가 `shi_tp_400` 메시를 못 읽어 실패함 (Read/Write 꺼짐). 빌더에 저장된 차대·데크·받침 메시가 이미 있어서 굽기만 해도 SHI 장비로 나오므로 지금은 안 돌려도 됨

### E — 적치장 점검 드론 (2026-12-14)

요청: 팀에서 받은 「야드·적치장 점검용 산업 드론 시뮬레이터」 프롬프트 (Blender 모델링 → Unity 배치 → 비행·짐벌·스캔). 그대로 하면 프로젝트 규칙·기존 장면과 부딪히는 것(Input System 전용, 키 겹침, 폴더, FBX 축 설정, 좌표·건물 높이 등)을 고쳐서 진행

#### 만든 것
- 모델 `Models/drone.blend` → `Art/Models/SM_InspectionDrone.fbx`(삼각형 1,440), `SM_DroneDock.fbx`(632). 규격 `Core/DroneSpec.cs`, 임포트 규칙 `Editor/ShipyardDroneImport.cs` (재질은 `Art/Materials`의 `M_DroneDark`·`M_DroneLens`·`M_AGVOrange`·`M_AGVBlack` 등으로 연결)
  - **드론 기수 = Unity +z (transform.forward)**. 프로펠러·스키드 좌우 이름은 기수 기준 (FL = −x, +z)
  - FBX는 계층을 한 단계로 내보냄 (`bake_space_transform`이 2단계 자식 축을 틀어서). 짐벌 계층은 프리팹에서 묶음
- 프리팹 `Prefabs/Drone/InspectionDrone.prefab`: 루트(Rigidbody 중력 끔·감쇠 1.5/3, BoxCollider, 조종·라이다·HUD) ├ Frame(기울어지는 몸체 + 프로펠러) └ Gimbal_Yaw └ Gimbal_Pitch ├ Sensor_Pod └ Drone_Gimbal_Cam. `DroneDock.prefab`: 문 2짝·패드 리프트(`DroneDock`)
- 코드 `Scripts/Drone/`: 순수 C# `DronePatrolRoute`(대상 → 경유점, 줄마다 지그재그, 벽은 앞 10 m에서 수평으로) · `DroneAutopilot`(Idle → Takeoff → Patrol → Return → Land) · `ScanLog` / MonoBehaviour `DroneInspectorController` · `YardLidarScanner`(짐벌에서 부채꼴 광선 17개, LineRenderer) · `DroneDock` · `DroneChaseCamera` · `DroneHud`(IMGUI + UiFont: 왼쪽 위 스캔 로그, 오른쪽 아래 짐벌 PIP 512×288)
- 메뉴 `SHI/Drone/1 Build Prefabs` · `2 Build Test Scene`(`_Practice/Scenes/DroneTest.unity`: 바닥 100 m, 블록 5개, 외벽 15 m) · `3 Place In Shipyard Site`
- 조선소 통합 `ShipyardSite/SiteDroneMode.cs`: 스테이션 (58, 0, 141) = 큰길과 적치장 남쪽 울타리 사이. **F = 드론 모드** (조선소 HUD·Tab 전환을 끄고 3인칭 추적). 순찰 구역 = 적치장, 블록은 1초마다 `Inspectable` 태그 + 트리거 BoxCollider (`SiteBlockInfo.EnsureInspectable`), 스캔 로그에 칸·크기 코드·모양·치수·중량. 비·눈이면 비행 금지(이륙 거부, 날고 있으면 복귀)

#### 조작 (드론 모드)
W/S 앞뒤 · A/D 좌우 · Q/E 기수 · Space 상승(스테이션에서는 문 열고 이륙) · Ctrl 하강 · Shift 빠르게 · 오른쪽 드래그 짐벌 · 휠 줌 · 왼쪽 드래그 카메라 · Tab 자동 순찰 · H 복귀·착륙 · F 나가기

#### 확인 결과 (Play)
- 시험 장면: 이륙 → 블록 5개 → 벽 → 복귀 → 착륙 → 패드 내리고 문 닫힘, 6개 모두 스캔, 오류 0
- 조선소: 블록 53개 태그, 적치장 경유점 52개 (1,222 m). 순찰 중 비 → 복귀·착륙, 비 오는 동안 자동 이륙 거부. 수동 이륙·착륙, 드론 모드 나오면 HUD·오빗 복구
- **키보드로 직접 조종은 확인 못 함** (MCP로 키 입력을 넣으면 에디터가 바로 풀어 버림). 수동 경로는 코드로 이륙 요청·착륙 조건만 확인 → Play에서 손으로 확인할 것
- 웹 빌드 안 함

#### 바꿈 (같은 날 오후): 조선소 드론 = 정사영상 촬영, 화면 패널 켜고 끄기
요청: 「드론이 야적장 전체를 보게, 움직이는 기능 빼고, UI 별로 끄고 켜기」 → 이어서 팀 자료 「격자 경로로 겹치게 찍어 사진측량으로 정사영상(위에서 본 이미지)을 만들고, 지상기준점(GCP)으로 축척을 맞춘다」로 방향을 바꿈
- **조선소에서는 수동 조종을 뺌** (`DroneInspectorController.ManualControl = false`). 자동 비행만. 시험 장면은 예전 그대로 (수동 + Tab 순찰)
- `Drone/SurveyPlan.cs` (순수 C#): 구역 → 격자 경로. 사진 한 장 = 땅 L 46.6 × W 62.2 m (고도 50 m, 세로 화각 50°, 4:3), 앞뒤 겹침 75 % → 사진 간격 11.7 m, 옆 65 % → 줄 간격 21.8 m. 적치장(260 × 130 m) = 줄 5개 · 사진 120장 · 1.5 km. 줄은 긴 변(x) 방향 왕복, 양 끝 리드인 12 m
- `Drone/DroneSurvey.cs`: 사진 자리를 지나면 짐벌 카메라로 1024 × 768을 찍고, 네 모서리 광선을 땅(y 0)에 투영해 모자이크 RenderTexture(2048 × 1024, 6.1 cm/px 원본 → 12.7 cm/px 모자이크)에 바로 붙임. 사진 가운데만(겹침 빼고 + 15 %) 붙여 높은 블록 기울어 보임을 줄임 — 그래도 땅 기준이라 블록 옆면이 조금 보임(일반 정사영상의 한계, 3D 복원은 생략)
  - GPS 오차 흉내: 비행 전체 치우침 1.6 m + 사진마다 흔들림 0.25 m. GCP 판 5개(2 × 2 m 바둑판, 적치장 네 모서리 안쪽 8 m + 가운데)가 찍힌 사진으로 치우침을 추정해 보정 → 확인: 보정 전 평균 1.6 m → 보정 후 0.08 ~ 0.09 m
  - `exportPhotos`(인스펙터, 에디터·PC만): 사진 PNG + `poses.csv` + `gcp.csv`를 `Captures/Survey_시각/`에 저장 → WebODM 등에 넣어 볼 수 있음 (좌표는 장면 m, 위경도 아님)
  - 머티리얼 `Art/Materials/M_OrthoBlit.mat` (URP Unlit, 양면). GL로 RenderTexture에 그림 — **WebGL에서 위아래 뒤집힘 여부는 아직 확인 안 함**
- 화면: 드론 화면이 조선소 화면 위에 겹쳐 나옴 (`DroneHud.Overlay`: 정사영상 아래 가운데 + 「촬영 시작/중단」 버튼·GCP 보정 체크, 드론 카메라·스캔 로그 오른쪽 아래). F = 드론 시점(추적 카메라, Tab = 촬영 시작/중단)
- **패널 켜고 끄기** `UI/HudPanels.cs`(상태, PlayerPrefs 저장) + `UI/HudPanelMenu.cs`(오른쪽 위 「화면」 버튼 · U 키). 조선소 7개(왼쪽 메뉴·날씨, 시각 막대, 달력, 공정 설명, 지표, 이름표, 도움말) + 드론 6개(정사영상, 드론 카메라, 스캔 로그, 상태, 도움말, 라이다 광선). M·C 키도 같은 값
- 확인 (Play, 8배속): 촬영 120/120장, 줄 5/5, GCP 5/5, 착륙·스테이션 닫힘, 모자이크가 적치장 전체를 이음매 없이 덮음, 패널 모두 끄기·드론 시점 전환, 오류 0. `DroneTest` 장면에는 「화면」 메뉴가 없음 (메뉴 `2 Build Test Scene`을 다시 돌리면 생김)

#### 다음 할 일 / 정할 것
0. 정사영상 고도 50 m · 겹침 75/65 % · GCP 자리는 가정 `TODO(팀 확정)`. WebGL 빌드에서 모자이크 방향 확인
1. (시험 장면) 손으로 조종 확인 (WASD·짐벌 드래그·휠 줌의 감도, WebGL 휠 크기)
2. 이미지 5,000장 만들 때 드론·스테이션을 숨길지 (`ShipyardSim.hideInPlay`에 `DroneOps` 추가) 또는 짐벌 카메라를 촬영용으로 쓸지
3. 순찰 고도 15 m·속도 8 m/s·비행 금지 조건(안개 포함 여부)은 가정 `TODO(팀 확정)` (`DroneSpec`)
4. 공장 외벽 점검: 조선소 공장 벽에는 아직 `Inspectable` 없음 (벽 점검은 시험 장면만)

### D — 블렌더 블록·장비·날씨·적치장 (2026-12-13)

장면 `Assets/_Project/Scenes/ShipyardSite.unity`. 코드 `Scripts/ShipyardSite/`, 에디터 메뉴 `Scripts/Editor/`. 이 날 커밋 순서: `4a7377f` → `43a1247` → `7e48d7d` → `954f812` → `fa8e5a7` → `83206fa` → `5a853dc` (푸시 안 함)

#### 한 것
1. **장비 전시 (FleetPark)**: 조선 3사 장비 FBX 39종(HD현대 12 · 삼성 17 · 한화 10, Blender `yard_fleet.py` 출력) → `Art/ShipyardFleet/Models/`, 메뉴 `SHI/Shipyard Fleet/Place In Shipyard Site`. **Play 때는 숨김** (`ShipyardSim.hideInPlay` = `FleetPark`, 에디터에서는 보임). 이미지 5,000장 만들 때 조선소 현장만 나오게 하려는 것
2. **블록 = Blender 모델 14종만** (`Art/ShipyardBlocks/Models/Blk_01 ~ 14`). 예전 회색 평·곡블록 생성과 장식 블록은 없앰. 적치장 옆 `BlockShowcase`에 14종 견본(이름표) — 전시용
   - 색: 조립 중에는 강재색(`SiteBlock.Steel`), 도장 진행에 따라 모델 원래 색으로 (`BK_Paint_*` 슬롯만, MaterialPropertyBlock)
3. **공정 장비를 삼성중공업 모델로**: 트랜스포터 `shi_tp_400`(차대·데크 나눔, 데크만 오르내림), 받침대 = `shi_support_set` 기둥. 크레인·갠트리는 모델이 없어 그대로. 목록·근거 [shipyard-equipment-swap.md](shipyard-equipment-swap.md), 메뉴 `SHI/Shipyard Fleet/Use SHI Equipment In Site`
4. **대형 지게차 2대** (`SiteForklifts.cs`): F1 `shi_forklift_42` 강재 야적 → 절단 베이, F2 `shi_forklift_25` 부재 → 소조립 → 대조립. 연출이라 지표에 영향 없음
5. **날씨** (`SiteWeather.cs`, HUD 왼쪽 버튼, W 키): 맑음·흐림·비·안개·눈 + **달력** 모드(기본)
   - 달력: 시간 막대 아래 이번 달 달력(C 키), 날짜마다 거제 실제 기록 — 기상청 ASOS 거제(294) 1,838일을 하루 한 글자(C/O/R/S)로 `SiteWeatherRecord.cs`에 넣음. 기록 밖 날짜는 그 달 비율로 뽑음. 1일차 = **2024-06-18** (6/22부터 장마 비). 계절 이름(장마 6/19 ~ 7/26 등)은 평년 기준 가정 `TODO(팀 확정)`
   - **비·눈 = 공정 정지** (`ShipyardSim.WorkStop`): 시계·납기는 흐르고 장비는 그 자리에서 멈춤 → 비 오는 날만큼 반출이 늦어짐. 실내 공정(조립·도장·지게차)도 같이 멈춤
   - 안개는 관측 기록이 없어 달력에는 안 나옴 (버튼으로만). 사용자가 날씨 자료를 다시 조사 중
   - 기록 만드는 스크립트: 저장소 [`tools/weather/`](../tools/weather/README.md) (`weather_daily_kma.py` → `make_site_weather_record.py`, 원본 `Downloads/거제 장평동 5년치 날씨 통계 (1).html`은 저장소에 없음, 읽기만). 다시 만들면 `SiteWeatherRecord.cs`만 교체
6. **크기 카탈로그** (`Core/BlockCatalog.cs`): 팀 문서 「테트리스 블록 7종 · 야적장 배치 최적화용 블록 크기 정의」 v1.0 (`Downloads/테트리스_블록_크기_정의.html`, `block_catalog.json`)
   - 블록 = 크기 코드 7종(B12x10 ~ B20x16, 2 m 배수, 비율 17/6/7/18/12/12/28 %) + 모양 14종(= 모델 번호, 코드별 허용 목록). 높이 기준 ± 0.3 m, 곡면 + 1 m, 2 ~ 5 m. 중량 = 면적 × 0.576 ~ 0.633 t/m²
   - `SiteBlock.Create(parent, id, model, pick)`: 블록 → `Size`(배율) → 모델. 길이 L → 로컬 z(트랜스포터 진행 방향), 폭 B → x. `SiteBlockInfo`에 코드·모양·치수·중량 기록 (영상 정답용)
   - 20만 번 뽑아 문서 비율과 일치 확인, 장면 블록 52개 치수 오차 0 cm
   - **선수(11)·선미(12)는 옆으로 눕힘** (`SiteBlock.Lie`, 사용자 선택). 높이 상한 5 m 때문에 꽤 납작해짐. 눕히면 위에서 본 비율이 바뀌어 문서의 허용 코드(세운 모델 기준)와 12 % 넘게 차이 나는 코드가 있음 → 팀에 알릴 것
7. **적치장 배치** (`SiteRoutes.cs`): 48 → 90 → 75 → **52칸**으로 바뀜. 지금: 칸 = 가장 큰 블록 + 사방 여유 1 m = 22(z) × 18(x) m, 통로 8 m. z: 1줄 | 통로 A | 2·3줄 | 통로 B | 4줄 (5줄은 134 m 필요, 적치장 깊이 130 m), x: 양끝 세로 통로 사이 13열. 모든 칸이 울타리 안 통로에서 바로 들어감. 칸 이름 `A-01` ~ `D-13`
   - 처음 적치장은 **꽉 채움**: 14종을 하나씩 + 나머지는 카탈로그 비율 (시드 고정). 메뉴 `SHI/Shipyard Blocks/Refill Stockyard`
   - 작은 블록이 놓이면 칸 안에 빈 땅이 남음 (크기별 빈칸 채우기는 팀 적치 최적화의 몫)
8. **적치장 울타리** (`Editor/ShipyardYardFence.cs`, 메뉴 `SHI/Shipyard Site/Fence Stockyard`): 높이 2 m 철창(기둥·가로대 메시 + 창살 알파 텍스처), 출입구는 남·북 각각 양끝 세로 통로 2개(폭 9 m)만. 막힌 구간 BoxCollider → 1인칭으로 못 넘음
9. Play 중 스크립트가 다시 컴파일되면 시뮬레이션이 오류를 쏟지 않고 멈추고 경고 한 줄 ("Play를 다시 시작")

#### 칸 배치·블록을 바꾼 뒤 다시 실행할 메뉴 (순서대로, 전체는 F 참고)
1. `SHI/Shipyard Blocks/Refill Stockyard` — 적치장 블록 다시 채우기
2. `SHI/Shipyard Site/Fence Stockyard` — 울타리 (통로 위치를 따라감)
- 장면 전체 다시 굽기(`Tools ▸ Shipyard Site ▸ Bake Scene`)를 하면 울타리·장비 교체·블록이 지워지므로 그 뒤에 `Use SHI Equipment In Site` → 위 두 메뉴를 다시

#### 확인 결과 (Play, 300×, 08:00 → 약 11:50)
- 52칸 100 %에서 시작해 반출 17개, 빈 칸은 도장 끝난 블록이 다시 채움, 겹침 0, 모든 칸 도달 가능, 경로가 울타리를 가로지르지 않음, 오류 0
- 콘솔의 "PlayerLoop internal function has been called recursively"는 MCP 스크린샷 도구(`ScreenshotUtility.cs`)에서 나는 것 (프로젝트 코드 아님)

#### 다음 할 일 / 정할 것
1. **블록 생산일정 생성기** (사용자가 정리 요청, 아직 안 만듦): 탑재일에서 거꾸로 일정 짜기 → 일정 규칙 → 적치 우선순위. 기본값으로 만들지 사용자 결정 대기
2. 이미지 5,000장 생성: Play 화면(현장만)에서 찍기. 카메라 범위를 사용자가 표시한 영역(생산·도장 공장 + 적치장)에 맞추기, 영상 정답에 `SiteBlockInfo`의 크기 코드·모양 쓰기. 문서: 해치 코밍 구멍도 블록 마스크로 칠함, `footprint_area_m2`는 실제 윤곽
3. 팀에 확인: 데크하우스(14) 학습용 / test_ood 전용 (`BlockCatalog` TODO), 눕힌 선수·선미의 허용 크기 코드
4. 날씨 자료 다시 조사 후 `SiteWeatherRecord.cs` 다시 만들기 (안개 포함 여부). 방법은 [tools/weather/README.md](../tools/weather/README.md)
5. 계획 JSON(`site_plan.json`)의 블록 번호(B-0xx)가 처음 적치장 블록 번호(B-001 ~ B-052)와 겹칠 수 있음 → 번호 체계 정리
6. 트랜스포터가 8 m 통로에서 제자리 회전할 때 화면상 옆 블록과 겹쳐 보임 (시뮬레이션은 충돌 검사 없음)

#### 커밋하지 않는 것 (조선소 작업 기준)
- `Assets/_Project/Art/ShipyardSite/Materials/Site_*.mat` 변경(우리가 안 바꿈), `Models/*.blend`, `Assets/Settings/Build Profiles/Web1.asset`, `Unity/SHI_Proj3/Captures/`, `Assets/_Recovery/`, `data/yard_synth_v2.zip`, `warehouse_priority_datasets/`, `docs/*.png`, 외부 에셋 폴더
- 데이터 폴더 `D:\삼성중공업 가상 블럭 야적장 배치 프로젝트 가상 데이터\`는 읽기만 (우리 출력은 `yard_synth_v2_assets\`만). Downloads 파일은 `python -I` 스크립트로 데이터로만 읽음

### A ~ C와 합성 데이터 (2026-12-10 ~ 12-11)

D에서 바뀐 것: 적치장은 48칸 → 52칸(크기 카탈로그 기준), 블록은 회색 평·곡블록 → Blender 모델 14종 + 크기 코드 7종, 받침대·트랜스포터는 삼성 모델. 아래는 그때 기록 그대로

#### 조선소 블록 배치 시험 (2026-12-10, 브랜치 `feature/shipyard-blocks`)
- 주제 후보: 물류 대신 조선소 블록 데이터. 데이터는 저장소 안 `warehouse_priority_datasets/`(커밋 안 함): OGC 2026 대회(작업장 bay에 다각형 층 블록 배치 + 일정), 상하이 이송 일정, Mendeley 실제 블록 치수
- `Scripts/Shipyard/`: `ShipyardDto`(대회 JSON 그대로, Newtonsoft로 읽음), `ShipyardData`(StreamingAssets/shipyard 로딩), `BlockGeometry`(층 다각형 → 귀 자르기 삼각 분할 → 층 쌓은 메시, 층 높이 3 m 가정), `BaySchedule`(배치 결과 + 대회 목적함수 지연·불균형·선호 손실 + 외접 사각형 겹침 검사 + 대회 풀이 형식으로 내보내기), `GreedyBaySolver`(EDD 순, 들어올 수 있는 날부터 하루씩 늦추며 아래 왼쪽 자리), `ShipyardPlayer`(날짜 재생, 크레인처럼 내려오고 올라감, 색: 작업 중 적갈색·반출 대기 노랑·지연 빨강)
- 장면 `_Project/Scenes/Shipyard.unity`, 문제 `StreamingAssets/shipyard/example_B2_b10.json`(대회 예제, 블록 10개)
- 확인: 예제 + 예선 시험 6문제 모두 미배정 0·위반 0. 250블록 문제는 풀이 12초(나중에 빠르게). Play에서 블록이 날짜대로 들어오고 나감
- 12-11: 대회 예선 시험 문제 3개 추가(`pre_test_1~3`, 블록 100/150/200개, 1~4층, 압축 JSON). 숫자 키 1~4로 문제 바꾸기(앞 장면·메시 정리), 화면에 층 수 분포·방향 수 표시, 작업 중 블록 색 밝기를 블록마다 조금씩 다르게
- 단순화: 블록 전체 외접 사각형으로만 겹침을 봐서 층 끼워 맞추기는 안 함(늘 규칙은 지키지만 자리 덜 씀). 단위(1 = 1 m), 층 높이는 `TODO(팀 확정)`

#### 가상 적치장 합성 데이터 (2026-12-11, 브랜치 `feature/yard-synth`)
- 팀 「가상 조선소 블록 적치장 … 데이터 설명서 v0.3」 형식으로 위에서 본 적치장 이미지 + 정답 라벨 생성. 장면 `_Project/Scenes/YardSynth.unity`, 코드 `Scripts/YardSynth/`, 셰이더 `_Project/Shaders/YardId.shader`, 변환 `tools/yard_synth/to_coco.py`
- **Perception 패키지 대신 직접 만든 마스크 렌더**: Perception은 지원 중단 + Unity 6 미지원. 설명서 3장 대안대로 블록마다 id를 칠하는 셰이더를 커맨드 버퍼로 실수 텍스처에 그림 → 최종 형식(16bit 인스턴스, 8bit 의미 분할)을 바로 저장, raw_solo 없음
  - 역방향 Z(D3D): 커맨드 버퍼 직접 그리기는 깊이 지우기 0 + ZTest GEqual이어야 함 (Unity가 안 뒤집어 줌)
  - `EncodeArrayToPNG`는 배열 0행을 그림 맨 아래로 씀 → 저장할 때만 뒤집음
- 출력 `data/yard_synth_v1/` (git 제외, 장당 약 4.6 MB → 3,000장 약 14 GB): split별 images·instance_masks·semantic_masks, tables(images·blocks·zones.csv), generation_config.json, annotations(COCO, 파이썬)
- 3,000장 나눔: train 1910 · val 410 · test 410 · test_ood 270 (설명서 3500:750:750:500 비율). 이미지 i = 시드 20261211 + i로 재현
- 설명서와 다른 점: 적치율 실제 범위 10 ~ 80% (블록 간격 1 m·구역 경계 0.5 m 때문에 90%는 못 감), images.csv 끝에 yaw_deg·tilt_deg·sun_azimuth_deg·noise_sigma·ood_factors 열 추가, COCO 블록 segmentation은 RLE(보이는 부분)
- 검사(`to_coco.py`): 의미 분할 값 0~4, 마스크 id ↔ blocks.csv, 픽셀 수·박스 일치, 인스턴스↔의미 분할 블록 픽셀 일치, 구역 폴리곤 위치 ↔ 마스크(위아래 뒤집힘 검출), 가림 없는 블록 면적 오차(표본 20장: 평균 0.7%, 최대 7% — 카메라 기울기로 옆면이 보임)
- 실행: YardSynth 장면 Play → `YardSynthRunner.StartRun(시작 번호, 장수)` (0부터면 표 새로, 아니면 이어 붙임). 장당 약 1초

#### 가상 적치장 v2 — 설명서 v0.4, 5,000장 (2026-12-11)
- 출력 `data/yard_synth_v2/` (v1 3,000장은 그대로). 나눔 train 3182 · val 682 · test 682 · test_ood 454 (설명서 3500:750:750:500은 합이 5,500이라 비율만 맞춤)
- v0.4 반영: 의미 분할 5 aisle · 6 no_storage (빈 공간에서 제외), 블록 종류 flat·curved × 윤곽 rect·l_shape·chamfered·arc (12~20 × 10~16 × 2~5 m), 적치장 좌표(원점 = 적치장 바닥 왼쪽 아래)와 카메라 중심·회전, 기준 적치장 REF_A·REF_B (train 20 %, val·test 전부), `transport_log.csv` (위치 오차 1 m, 누락 2 %), 장비 0~4개 트랜스포터 위주(크레인 장면 약 4 %), 극단 조건 약 8 %, 블록·바닥 밝기 차 최솟값
- `cam_yaw_deg` = 이미지 위쪽이 +y에서 반시계로 돈 각도 = (360 − Unity 카메라 Y 회전) mod 360. 카메라 중심은 화면 가운데 광선이 바닥에 닿는 점(기울기 반영). 설명서 식으로 픽셀 → m 바꾸면 구역 꼭짓점 오차 평균 0.02 m
- rotation_deg: 사각·팔각 윤곽은 (−90, 90], L형·곡선은 방향이 있어 (−180, 180]. 운반 기록은 unload만
- 반복문마다 횟수 상한(`Guard`)을 둠: 줄 채우기에서 통로 건너뛰기가 부동소수 반올림으로 무한 반복해 편집기가 멈춘 적 있음 (+0.01 m로 해결)
- 5,000장 완료 (이미지·의미 마스크·인스턴스 마스크 각 3182/682/682/454, 23 GB). 검사 문제 0건: 면적 오차 평균 0.50 % (최대 2.64 %), 좌표 식 평균 0.02 m, 블록 위치 평균 0.045 m, 운반 기록 오차 평균 1.25 m · 누락 2.0 %, 크레인 장면 3.9 %, 극단 조건 8.1 %

#### 가상 조선소 그레이박스 A (2026-12-11, 장면 `ShipyardSite`)
- 공정 3단계: **1 블록 생산 공장**(안에 베이 3개: 절단·가공 → 소·중조립 → 대조립, 천장 크레인 3대, 서쪽 바깥 강재 야적 + 갠트리) → **2 블록 도장 공장**(셀 4개) → 큰길 건너 **3 블록 적치장**(구역 8개, 트랜스포터). 북쪽 끝 안벽 너머 바다·배는 배경
- 코드: `Scripts/ShipyardSite/` — `ShipyardSiteLayout`(배치·설명 표, 가상 배치라 `TODO(팀 확정)`), `ShipyardSiteBuilder`(Play 때 코드로 지음, 블록은 `YardBlockShape`·`YardMeshes` 재사용), `ShipyardSiteHud`(이름표·버튼·설명 패널). 장면은 `Tools ▸ Shipyard Site ▸ Create Scene`으로 다시 만듦
- 조작: 0 전체 보기, 1 ~ 3 공정으로 (오빗은 날아가고 1인칭은 순간이동), Tab 1인칭 ↔ 오빗, R 지붕. 오빗에서는 지붕과 벽 6 m 위(레이어 Roof)를 숨겨 안이 보임. 지붕·벽은 그림자를 안 드리움(공장 안이 어두워져서)
- 1인칭 달리기 20 m/s (물류센터 7.5보다 빠름, 조선소가 수백 m라서)
- Cesium for Unity(구글 실사 3D 타일)는 검토만: WebGL 빌드 미지원으로 알고 있음, 메시가 한 덩어리라 움직이거나 클릭할 수 없음, 구글 약관(측정·저장) 확인 필요 → 실제 조선소는 치수 참고용으로만

#### 가상 조선소 B — 블록이 움직이는 장면 (2026-12-11)
- 흐름: 대조립 칸 2개에서 블록이 자람(10분) → 천장 크레인이 동문 안 반출대로 → 트랜스포터가 빈 도장 셀로 → 도장(15분, 프라이머 → 회청색, 표시등 회색·파랑·주황·초록) → 가장 가까운 빈 적치장 칸(48칸) → 적치율 60 % 넘으면 가장 오래 둔 블록을 안벽(OUT)으로 반출
- 코드: `SiteRoutes`(받침대 자리 + 트랜스포터 길 그래프, 다익스트라), `SiteMovers`(SiteBlock·BridgeCrane·SiteTransporter), `ShipyardSim`(시계·일감·코루틴). 빌더는 움직이는 것(크레인 1·트랜스포터 3·표시등)을 `Dynamic` 아래 따로 만들고 정적 배칭에서 뺌
- 받침대 윗면 1.6 m, 짐칸 1.4 ~ 2.0 m: 차가 받침대 사이로 들어가 짐칸을 올려 블록을 들고, 내리면 받침대에 남김. 블록은 차에 가로로 실림 (배율 0.75, 길이 9 ~ 15 m)
- 트랜스포터: 꺾이는 곳 제자리 회전, 반대 방향은 후진, 앞 26 m 안에 차가 있으면 정지(10초 넘으면 통과 — 그레이박스라 겹침 허용). 일 없으면 30초 뒤 대기 자리(남쪽 도로 밖)로
- 화면: 위 가운데 시각·속도(정지·1·5·20·60×, Space·[ ]), 흐름 숫자, 공정 패널에 실시간 상태, 110 m 안 블록 번호
- 칸 고르기 `ShipyardSim.NearestFreeSlot`에 `TODO(팀 확정)`: C 단계에서 적치 최적화 결과로 바꿀 자리

#### 가상 조선소 굽기 (2026-12-11)
- 장면 오브젝트를 Play 때 만들지 않고 장면에 저장: `Tools ▸ Shipyard Site ▸ Bake Scene` (Create Scene도 끝에 굽기). 편집 모드에서 다 보이고 손으로 고칠 수 있음
- 저장되는 것: `Built`(움직이지 않는 것, Batching Static) · `Dynamic`(크레인·트랜스포터·표시등·처음 적치장 블록). 코드로 만든 메시는 `Art/ShipyardSite/SiteMeshes.asset`, 머티리얼은 `Art/ShipyardSite/Materials/Site_RRGGBB.mat`
- 빌더의 `SiteRig`(크레인·트랜스포터·표시등 참조)를 직렬화해 시뮬레이션이 장면의 오브젝트를 찾음. 처음 적치장 블록은 `SiteBlockInfo.Slot`으로 칸을 알아봄. 굽지 않은 장면이면 예전처럼 Awake에서 지음
- 배치 표(`ShipyardSiteLayout`, `SiteRoutes`)를 고치면 다시 구워야 하고, 그때 장면에서 손으로 고친 것은 덮어써짐. 조립 칸에서 생기는 새 블록은 시뮬레이션 중에 만들어짐(흐름 자체)
- MonoBehaviour는 파일 이름과 클래스 이름이 같아야 장면에 저장됨 (`SiteBlockInfo.cs` 따로 둔 이유)

#### 가상 조선소 C — 계획 JSON·지표·칸 고르기 규칙 비교 (2026-12-11)
- 계획 JSON `StreamingAssets/shipyard/site_plan.json` (`Core/Dto/SitePlanDto`, 형식은 우리 mock 제안 → `TODO(팀 확정)`): 블록마다 `block_id`, `in_yard_at_start`, `release_min`(조립 시작 가능), `ship_out_min`(반출 납기), `yard_slot`(최적화가 정한 칸, 비우면 규칙). 시각은 시작부터 분
  - mock: `Tools ▸ Shipyard Site ▸ Generate Mock Plan` (구운 처음 블록 17 + 새 블록 200, 5.5분마다, 적치 1~5시간, 시드 고정)
  - 계획이 있으면 반출은 납기 순(동시 2개), 없으면 B처럼 적치율 60 % 기준. 파일이 없으면 경고 한 줄 후 계획 없이
- 칸 고르기 규칙 3가지 (`ShipyardSim.SlotRule`): 가까운 칸(셀→칸) · 왕복 최단(셀→칸 + 칸→안벽) · 반출일 고려(왕복 순 줄에서 곧 나갈 블록일수록 앞 칸). 계획 `yard_slot`이 있으면 그 칸이 먼저
- 지표 `SiteMetrics` 한 곳: 적치율(5분마다, 평균·최대·막대 그래프), 트랜스포터 거리(빈 차 비율)·운반 1번당 거리·가동률, 반출대 대기·도장 끝→실림 대기, 리드타임(조립 시작→적치), 반출·지연(납기 1분 넘김)
- 화면: 왼쪽 지표 패널(M), 규칙 버튼을 누르면 장면을 다시 불러 처음부터(에디터는 `LoadSceneInPlayMode`), 바꾸기 전 결과는 "규칙 비교" 표에 남음. 속도 300× 추가
- 주의: 속도가 빠르면 노드마다 남는 프레임 시간이 버려져 대기·시간 지표가 조금 달라짐 → 규칙 비교는 같은 속도로
- 반출은 납기에 안벽에 닿도록 (칸 → 안벽 운반 시간 + 여유 5분) 먼저 출발. 처음엔 납기가 된 뒤 출발해서 반출 107개가 전부 지연이었음
- 비교 (mock 계획, 300×, 12시간): 규칙 차이가 작음. 적치장 칸이 모두 통로에서 바로 들어가 "앞 블록 치우기"가 없고, 평균 적치율이 45 %라 빈 칸이 넉넉해서

  | 규칙 | 적치 | 반출 | 지연 | 운반 1번 m | 셀 대기 분 | 적치율 평균/최대 |
  |---|---|---|---|---|---|---|
  | 가까운 칸 | 103 | 108 | 16 | 618 | 2.7 | 45 / 67 % |
  | 왕복 최단 | 105 | 109 | 14 | 601 | 2.3 | 45 / 65 % |
  | 반출일 고려 | 103 | 108 | 18 | 618 | 2.6 | 46 / 69 % |

  - 빈 차 비율 63 %: 블록 하나가 반출대 → 셀 → 칸 → 안벽을 세 번 나눠 가고, 차는 매번 빈 채로 다음 출발지까지 감. 규칙보다 일감 배정(가까운 빈 차, 돌아오는 길에 다음 일감)이 더 큰 효과일 것
  - 규칙 차이를 보려면 적치장을 더 꽉 차게(계획의 적치 기간을 늘리거나 칸 수를 줄여) 하거나, 칸 사이 가림(뒷줄은 앞줄을 치워야 나감)을 넣어야 함

---

## 2. 환경 · Git · 작업 방식

### 환경 메모

- Unity 6000.6.11f1 (URP), 설치 `D:\proj3\tools\Unity\6000.6.11f1`, 모듈 WebGL + Windows
- 프로젝트 `Unity/SHI_Proj3/`. **Hub 목록에서 사라지면** Add project from disk로 이 폴더 다시 추가
  - 대안 바로가기: `"D:\proj3\tools\Unity\6000.6.11f1\Editor\Unity.exe" -projectPath "D:\git\SHI_proj3\Unity\SHI_Proj3"`
- 이 PC는 **UAC 꺼짐** → Unity 시작 시 관리자 권한 경고는 매번 "Ignore Warning" (해결 불가, IT 문의 사항)
- 입력: **새 Input System 전용** (`Keyboard.current`, `Mouse.current`). `Input.GetAxis` 금지
- WebGL IMGUI(OnGUI)에 한글 폰트 없음 → 버튼 라벨 영어. 한글 UI는 P8에서 폰트 에셋으로
- Build Profiles: `Web - Desktop - Development`(연습용, 압축 무시), `Web1`(=Release, Brotli + Decompression Fallback, Pages용)
- 빌드 출력: `D:\git\SHI_proj3\Unity\Build\<이름>` (`.gitignore` 제외)
- 로컬 서버: 빌드 폴더에서 `python -m http.server 8000`

#### Blender MCP · Unity MCP 연결 (완료, 2026-12-04 설정 · 이후 계속 사용)

- Blender MCP: **설정 완료** (2026-12-04). Blender 5.3 `D:\proj3\tools\blender\blender.exe`, 애드온 "MCP for Blender" v2.1 설치·연결(포트 9876), 저장소 루트 `.mcp.json` = `uvx mcp-for-blender`. 새 세션에서 MCP 승인 필요. 작업 전 Blender에서 N → BlenderMCP 탭 → Connect
- Unity MCP: **패키지·설정 추가** (2026-12-04). CoplayDev "MCP for Unity" `com.coplaydev.unity-mcp` v10.3.0을 `Packages/manifest.json`에 git URL(`#v10.3.0` 고정)로 추가. `.mcp.json`의 `unityMCP` = HTTP `http://localhost:8080/mcp`. Unity에서 Window → MCP for Unity → 서버 시작(전송 방식 HTTP)해야 연결됨. 상태 "Connected" 확인. 클라이언트 자동 설정(Configure)은 저장소 `.mcp.json`이 있으니 안 눌러도 됨
- 필요한 것: Blender 설치, `uv` 설치, Blender 쪽 blender-mcp 애드온, Unity 쪽 MCP 패키지 (에셋은 FBX로 통일, glTFast는 안 씀)
- **CLAUDE.md 규칙: MCP로 장면·에셋을 크게 바꾸기 전에 git 커밋** → P4 코드는 fdd77dd로 커밋·push 완료
- Blender는 원래 P9(랙 모델링)부터 쓰는 계획. 상자는 Blender에서 1×1×1 m 하나만 만들고 Unity에서 `dims_cm`으로 스케일
- Blender MCP로 에셋을 만들면 `docs/asset-log.jsonl`에 한 줄씩 기록

### Git / 배포

- 본 저장소 `FL4TINA/SHI_proj3` (비공개)
- 브랜치: **`feature/yard-synth` = 지금 작업(가상 조선소·적치장 합성 데이터)**, main 위에서 갈라짐, PR 없음. 물류센터 작업은 `setup/unity-project`, `feature/realistic-look`, `feature/cold-floor2`(냉동 2층 옛 구현). 조선소 블록 배치 시험은 `feature/shipyard-blocks`. main 마지막은 `2db7ea5` 냉동 2층 제거
- `gh` CLI 로그인 완료 (FL4TINA)
- 데모 저장소 `FL4TINA/SHI_proj3-demo` (공개, 로컬 `D:\git\SHI_proj3-demo`) → https://fl4tina.github.io/SHI_proj3-demo/
  - 과제별 폴더(`p02/`, `p03/`)에 Release 빌드 통째로 복사 + 루트 `index.html`에 링크 추가 → 커밋/push → 1~2분 뒤 반영

### 작업 방식 (사용자 선호)

- 처음엔 "직접 짜고 리뷰" 방식이었으나, **P3부터는 "코드를 짜 주고 기능별로 설명"을 선호** (시간 절약)
- 설명은 한국어, 기능별로 왜 그렇게 했는지 + 완료까지 확인 체크리스트
- 빌드는 사용자가 Unity에서 직접 (에디터가 프로젝트를 열고 있어 명령줄 빌드 불가), 업로드·Pages는 Claude

---

## 3. 이전 기록: 물류센터 (2026-12-04 ~ 12-10)

물류센터 디지털 트윈(`P10_Demo`, 브랜치 `setup/unity-project`·`main`) 작업 기록. 지금은 조선소 작업 중이라 손대지 않음. 다시 물류센터로 돌아갈 때 여기부터

### 물류센터 상태와 다음 할 일 (2026-12-08 기준, 주제를 조선소로 옮기기 전)

#### 12-05 ~ 12-08에 한 것 (모두 `P10_Demo`, 브랜치 `setup/unity-project`)

| 커밋 | 내용 |
|---|---|
| e248932 | 팀 설정서 규격: 1020×1020 양면 5단 선반, Geek+ P500R AGV |
| 1676dc1 | 보관 구역 레인만 1인칭 보행, 사람 근처 AGV 정지 |
| c501a37, 54a8901 | Blender 로봇팔 6마디(`SK_RobotArm`), 컨베이어·펜스·검수 아치 모델 |
| cf028d6 ~ 8bc0529 | 컨베이어 ↔ 입고·피킹 스테이션 연결, 스테이션 작업자(토트 ↔ 선반 칸) |
| 437bc3f | AGV 충돌 해결: 일방통행 레인망(`LaneNetwork`) + 앞 2.4 m 예약 |
| e4efc5d | **입고 흐름**: 도크 → 컨베이어 → 검수 아치(확신도 경고) → 토트 → AGV가 선반 호출 → 칸에 넣음 (`InboundFeeder`, `ConveyorLine`) |
| 1351fac | **출고 흐름**: 주문 피킹 → 토트 → 포장 → 출고 확인 → 로봇팔 적재 (`OutboundFlow`, `IParcelFeed`, mock `packing.json`·`loading_RC-10.json`) |
| c97cd82 | 처리량 약 3배: 스테이션 대기 칸 3개, AGV 8대, 작업 연속 배정. 16.5분(4배속) 측정: 포장 16건, 피킹 41, 입고 17, 겹침 0, 강제 통과 0 |

- **GitHub에 안 올린 커밋 5개** (437bc3f ~ c97cd82). 웹 데모(p10)도 그 전 상태. 새 흐름의 WebGL 프레임은 아직 확인 안 함
- Play 테스트 요령: Play 들어간 뒤 `Application.runInBackground = true`(창이 포커스 없으면 멈춤), `Time.timeScale = 4`

#### 팀 자료 (12-08)

- 팀 「시뮬레이션 환경 설정」 https://claude.ai/artifact/Nc5Am9A3XmJSf2xXgiXNkf — 텍스트로 받으면 「운영 규칙」「AI·평가」 본문이 빠진다. **브라우저로 화면을 직접 볼 것**
- 모델 보고서 PDF 「물류공간 예측 프로젝트 — 전처리부터 산출물까지」: 입고 중분류 80%·대분류 89%, 치수 MAPE 긴 변 4% / 중간 5% / 두께 18.5% / 부피 22%. 출고는 분류 불가, 치수는 규격 상자 109종 반복
- 질문 문서 「대시보드 ↔ 모델·배치 엔진 연결 질문」 https://claude.ai/artifact/VTbTW2bSSyVXLMkp4KnGL9 (Q1~Q13)
- **팀 답변 zip** `C:\Users\samsung\Downloads\dashboard_handoff_2026-12-08.zip` — JSON은 저장소 `data/team/2026-12-08/`에 넣음 (xlsx·사진 제외). Q1~Q8 답 + 데이터:
  - `items_inbound.json` 1,014개 / `items_outbound.json` 1,034개 예측 (물품 JSON, 필드 추가만: `category_minor`, `category_name`, `dims_spread_cm`, `n_images`, `name`, `item_folder`, 정답 `dims_true_cm`·`category_true`·`category_minor_true`)
  - `category` = 폴더 번호 1~11(04 없음). 출고는 `category`·`confidence`·`category_minor`·`category_name`이 `null`, `item_id` = 바코드
  - `box_sizes.json` 규격 상자 109종 B001~B109 (12×11×5.3 ~ 70×50×50 cm), 분류 이름 표, 샘플 사진 20개, 물품 단위 xlsx 2개
  - 확신도 기준 0.6 유지 (경고 25%, 경고 물품 정확도 42% vs 통과 92%)
  - 치수 90% 분위 배수: 긴 변 ×1.056, 중간 ×1.074, 짧은 ×1.16. 진열은 설정서 여유(간격 2.5 cm, 위 8 cm)만으로 약 90% 들어맞음. 포장 상자 고르기는 세 변 모두 여유 필요 (×1.1·×1.15·×1.3 → 89%)
  - Q9~Q13(배치 엔진)은 아직 답 없음

#### 냉동 구역 (2026-12-09, 팀 PDF 「냉동 구역 Unity 구현 가이드」)

| 커밋 | 내용 |
|---|---|
| 85ade40 | 구역별 `GridZone`(상온 360칸, 냉동 24칸), 구역마다 레인·`StorageController` |
| 4eeab25 | mock: 냉동 SKU 8종 F- 선반에, 주문을 상온·보냉 택배로 나눔(보냉 상자 F1~F6), 15주문·17택배(보냉 7)·적재율 46.6 % |
| (이번) | 장면: 냉동실·전실·창구 벽·보냉 포장대·냉동 컨베이어, 냉동 AGV 2대·작업자 2명. 흐름: 냉동 입고(창구 토트로 바로), 보냉 택배 피킹 → 포장 → 출고 컨베이어 합류(계획 순서 유지) |

- Play 4배속 약 11분: 검수 40, 입고 34, 피킹 16, 포장 10, 출고 확인 9, 보냉 택배 7개 롤테이너 적재, 구역 이탈 0, 오류 0
- 대시보드: 카드 6번 「구역 이탈」(구역 밖 AGV·선반 수, `StorageController.OutOfZoneCount`), 단계 8 「냉동 창구·보냉 포장」(냉동 AGV 상태, 보냉 택배 목록), 관제(7) 줄에 이탈 경고
- 냉동 입고 도크: 처음엔 오른쪽 벽(x 32, fc13660, `setup/unity-project`). 브랜치 `feature/cold-dock-front`에서 **앞벽 맨 오른쪽(x 30.8)으로 옮김** → 도크가 모두 앞벽 한 줄(U자 유지), 냉동품은 로봇셀 옆 통로의 냉동 입고 컨베이어(스캐너 아치에서 검수)로 전실까지 약 15 m. 입고 창구가 오른쪽(29.4), 피킹 창구가 포장대 쪽(26.4)
- **B안** (브랜치 `feature/cold-center`): 냉동 도크를 없애고 **입고 도크를 같이 씀**. 냉동실·전실을 입고·출고 사이 앞벽 가운데(x −9.4 ~ 9.4, z 0 ~ 13.5)로 옮김. 냉동품은 같은 검수 아치를 지나 입고 컨베이어 z 11.5에서 분기 컨베이어로 갈라져 전실 입고 창구(왼쪽)로 가고, 보냉 택배는 피킹 창구(오른쪽) → 보냉 포장대 → 냉동 컨베이어로 출고 컨베이어 시작에 일자로 합류. 창구가 보관 구역 +z 쪽이라 `GridZone`에 방향 `Dir`(−1 = z로 뒤집힘)을 추가 (레인 방향·랙 180°·작업자 자리·불빛 막대가 따라감). 세 안(오른쪽 벽 / 앞벽 맨 오른쪽 / 가운데) 중 하나를 골라 합칠 예정
- **2층안** (브랜치 `feature/cold-upstairs`, B안에서 갈라짐, 피드백 "냉동창고는 2층처럼 다른 곳에 따로"): B안 냉동실·전실을 그대로 2층(바닥 4.5 m)으로 올림. `GridZone.FloorY`(실행 중 칸·경로·정차 칸·주차 높이), 화물 리프트 2대(`CargoLift`, 입고 1층→2층 / 출고 2층→1층, 한 번에 하나 4 s), 1층 기둥·계단(25단)·전실 바닥 구멍. AGV 사람 감지는 다른 층(높이 차 2.5 m 초과)을 무시. 1인칭에 Space 점프(1 m) 추가
- **2층 전용 층안** (브랜치 `feature/cold-floor2`, 2층안에서 갈라짐, 피드백 "리프트로 올리지 말고 층 하나를 냉동 전용으로"): 리프트·분기·합류 없음. 2층(바닥 6 m) 전체가 냉동 전용으로 1층과 같은 x, z에 입고 컨베이어 → 검수 → 냉동실(창구 (∓8, 17.6), `Dir` +1) → 피킹 → 보냉 포장 → 출고 확인 → 로봇팔 `arm-2` → 롤테이너 `RC-10-F` → 2층 출고 도크. 트럭은 오른쪽 램프로 2층 데크(앞벽 밖)에 붙는다. `InboundFeeder`·`OutboundFlow`는 층마다 하나(`floorY`, 토트 이름), mock은 적재 계획을 둘로(`loading_RC-10-F.json`, 보냉 10개 적재율 37.9 %). 2층 것은 레이어 `Floor2` + `FloorView`(보는 층이 1층이면 2층을 안 그림, 오빗 F 키로 층 이동, 1인칭은 발 높이로). 사람 계단은 왼쪽 벽 안쪽 32단. AGV 예약은 다른 층 AGV를 무시
  - Play 4배속 약 8분: 두 롤테이너 각자 적재(RC-10 6/11, RC-10-F 6/10 진행 중), 교착 0, 구역 이탈 0, 오류 0. 계단으로 2층(y 6.08)까지 걸어 올라감 확인
- 월드 라벨은 보는 층 것만 (2층 작업장 이름표 6개 추가, `CenterLayout.Floor2Labels`)
- UI 피드백 반영 (12-09): 조작 패널 "보기" 줄로 상단·왼쪽 패널·미니맵 켜고 끔, 배치 결과 패널 제목 줄에 "접기", 문제 카드(배치 실패·구역 이탈, Level.Bad) 빨간 깜빡임 경고등(상단을 끄면 "상단" 버튼이 깜빡임), 입고 검수 카드 클릭 → 확신도 경고 목록(낮은 순) 펼침, 미니맵 "크게"(화면 가운데 큰 창), 넘치는 글자는 줄바꿈(SKU 이름·안내 글·카드 제목 등), 1인칭에서 마우스 휠 버튼 = 커서 보이기
- 경고 예시 (12-09, `ScenarioPanel`, 조작 패널 "경고 예시"): 배치 실패 3종 = 예시 롤테이너 `RollContainer_EX` (4, 0, 6)가 `loading_EX-1 ~ 3.json` 재생 (겹침 10 cm / 90° 회전으로 깊이 20 cm 밖 / 4층 180 cm 높이 초과), 그동안 카드가 예시 롤테이너를 따라감(`Dashboard.SetLoading`), 걸린 상자는 빨갛게. 구역 이탈 3종 = `StorageController.SpawnStray`가 빨간 경고등 단 고장 AGV를 구역 밖으로 몰고 감 (상온 레인 이탈 1건 / 선반 든 채 2건 / 냉동 AGV 냉동실 밖 1건), `OutOfZoneCount`가 그대로 셈. "정상으로"로 모두 치움
- 남은 것: 웹 빌드 프레임 확인, 냉동 안 중 하나로 정해 브랜치 합치기, 대시보드 단계 8 문구·카드가 2층 흐름을 다 보여 주는지 확인

#### 실사 느낌 1단계: 조명 굽기 + 반질한 바닥 (2026-12-10, 브랜치 `feature/realistic-look`)

- 바닥 `M_FloorDark` → 새 텍스처 `T_FloorPolished` (색) / `_N` (노멀) / `_MS` (매끄러움 = 알파). 파이썬으로 만든 이음매 없는 16 m 한 장(2048 px): 얼룩, 타이어 자국, 4 m 줄눈. 매끄러움 평균 0.75 (얼룩·줄눈은 덜 반질)
- `CenterGraybox.BuildLighting()`: 1층 천장(슬래브 밑) 선형 LED 판 10 × 7개 + 판마다 Rect area light(Baked 전용, 실행 비용 0), 라이트 프로브 704개(층마다 높이 0.6·2.4 m, 4 m 간격), 반사 프로브 층마다 하나(상자 투영)
- `TiledBoxUv`가 라이트맵용 UV2도 만듦(면 6개를 실제 크기 비율로 펼침). FBX(컨베이어·롤러·펜스·코너·검수 아치)는 임포트 설정 Generate Lightmap UVs 켬
- 조명 설정 `P10_Demo_Lighting.lighting`: Baked GI만, GPU 라이트매퍼, 2 texel/m, 2048, 방향성 없음, AO 1.5 m
- `FloorView`: 카메라가 1층 천장(5.7 m)보다 낮으면 Floor2(슬래브·윗벽)를 그려서 하늘 대신 천장이 보이고, 해 밝기를 20 %로 낮춤. 위에서 보는 오빗은 예전 그대로
- **그레이박스를 다시 지으면(Build Graybox) 조명도 다시 굽는다** (Lighting 창 ▸ Generate Lighting, 약 2~3분)

#### 실사 느낌 2단계: PBR 머티리얼 (2026-12-10)

- 텍스처는 모두 코드로 만든다: `Editor/ProceduralTextures.cs` 메뉴 **Tools/Art/Generate PBR Textures (실사)** (시드 고정, 다시 돌리면 같은 그림). 세트마다 색 / `_N` 노멀 / `_MS` (R 금속성, A 매끄러움)
  - `FloorPolished` 16 m (1단계 파이썬 버전을 C#으로 옮김), `WallSheet` 6 m (골 1 m, 밑동 70 cm 때, 세로 물때. 세로 6 m = 층 높이), `PaintedMetal` 2 m (오렌지 필·흠집·때), `Belt` 1 m (고무 오돌토돌·먼지), `Parcel_N/_MS` (T_Parcel에 맞춘 골판지 결, 라벨은 덜 거칠게)
- 머티리얼 적용: `Editor/RealisticMaterials.cs` 메뉴 **Tools/Art/Apply Realistic Materials** (표 하나에 머티리얼별 텍스처 세트·한 장 크기·매끄러움). 칠한 강철은 MS 맵(금속성 0), 맨 금속(롤테이너·선반 프레임·리프트)은 색·노멀만
- `Editor/BoxUvPostprocessor.cs`: UV 없이 내보낸 FBX(선반, AGV, 로봇팔 마디 등)에 임포트할 때 상자 투영 UV(1 UV = 1 m)를 만든다. UV가 이미 있는 메시는 그대로
- 머티리얼을 바꾸면 조명을 다시 굽는다

#### 실사 느낌 3단계: 후처리 색감 (2026-12-10)

- 장면의 전역 Volume `PostFX` → 프로필 `Art/Rendering/VP_Center.asset`. 값은 `Editor/PostFxPreset.cs` 메뉴 **Tools/Art/Apply Post FX (실사)** 한 곳에서 정한다
- 톤매핑 Neutral → **ACES** (밝은 곳을 부드럽게 눌러 사진 같은 대비), 노출 +0.3, 대비 15, 채도 −6, 화이트밸런스 +2, 그림자 아주 옅게 푸르고 어둡게
- 블룸 문턱 0.8, 세기 0.8: 천장 LED 패널(발광 4)에만 빛번짐. 하얀 바닥·벽은 문턱 아래라 번지지 않는다. 비네트 0.24
- 색 항목(톤매핑·색 조정·화이트밸런스·그림자/밝은 부분)은 색보정 LUT 하나로 합쳐져 비용이 같다. 화면 패스를 더하는 건 블룸·비네트뿐 (WebGL 프레임은 아직 확인 안 함)

#### 냉동 2층 제거 (2026-12-10, main)

- 사용자 결정: 냉동 2층 전용 층을 통째로 뺀다. 위 「냉동 구역」 기록은 지난 경과로 남겨 둔다 (이전 구현은 `9f4d0da`, 브랜치 `feature/cold-floor2`)
- 지운 것: 냉동실·2층 도크·트럭 데크·램프·계단, `StorageGrid.Freezer`, `ColdPackSpec`, 냉동 머티리얼 6개·`SM_GtpRack_Freezer`, `loading_RC-10-F.json`, 장면의 2층 오브젝트 7개(냉동 AGV 컨트롤러, 작업자 2, `arm-2`, `RC-10-F`, 2층 입고·출고 흐름), 대시보드 단계 8, 경고 예시 「냉동 AGV 냉동실 밖」(→ 「주차 자리 지나침」으로 교체)
- 남긴 것: 2층 슬래브는 1층 천장이자 조명 굽기의 지붕이라 **지붕**으로 남김 (`CenterLayout.RoofY` 6, `CeilingY` 5.7). 레이어 `Floor2` → `Roof`, `FloorView` → `RoofView` (F 키·층 판정 없이, 카메라가 천장보다 높으면 지붕을 숨김). `GridZone`(구역 계산)과 「구역 이탈」 카드는 상온 구역 하나로 그대로
- mock 다시 생성: 냉동품은 진열·주문에서 뺌 (`cold` 필드는 팀 형식이라 유지). SKU 80 · 선반 17 · 주문 10 · RC-10 적재율 14.3 %
- 조명 다시 구움 (지붕 계단 구멍이 메워지고 2층 물체가 빠짐)

#### 다음 할 일 (우선순위 순)

1. ~~mock을 팀 실제 예측으로 교체~~ **완료 (2026-12-09)**: 팀 JSON은 저장소 `data/team/2026-12-08/`(xlsx·사진 제외), 생성기 `MockSlottingGenerator`(80종) → `MockOrderGenerator`(규격 상자 109종, 12주문). 상세는 practice-log. 남은 것은 아래 검수 패널 줄
   - (처음 계획, 참고용)
   - `ItemDto`에 추가 필드 넣기. 출고 JSON의 `null` → `JsonUtility`가 int/float에서 어떻게 읽는지 먼저 테스트
   - 없는 필드 채우기: `grade`(설정서 비율 A 80% / B 15% / C 5%), `qty`(기본값), `liquid`(상품명 ml·L 추정, 약 120개)
   - 961개(팔레트 대상 53개 제외) 중 선반 360칸에 몇 종 넣을지 정하고 `MockSlottingGenerator` 입력을 이 파일로
   - 포장·적재 mock 상자를 109종에서 다시 뽑기 (지금 50×40×30은 목록에 없음)
   - 검수 패널: 예측 vs 실제(`dims_true_cm`), `dims_spread_cm` 경고, 샘플 사진
2. **진열 규칙을 설정서에 맞추기** (사용자가 "나중에"로 미룸)
   - `SlottingRules.SafetyMargin = 1.1` 고정 → 변별 90% 분위(위 숫자). 설정서가 고정 비율을 쓰지 말라고 함
   - 규칙 5 뒷부분: 높이 ÷ 밑변 > 3이면 눕히거나 토트
   - 규칙 6 뒷부분: 극소형은 칸막이 토트, 앞면 낙하 방지 밴드
3. 푸시 + p10 웹 데모 재배포 (WebGL 프레임 확인)
4. 대시보드 UI에 입고·출고 흐름 숫자(검수, 경고, 피킹, 포장, 출고 확인)와 스테이션 상태 표시
5. 다 찬 롤테이너 → 소팅 구역 → 출고 트럭, 빈 롤테이너 투입
6. 포장 작업자, 도크 하차 연출
7. 데이터 소스 선택 한 곳 + 검증·타임아웃 (계획의 상자가 안 오면 로봇팔이 영원히 기다림)
8. `LaneNetwork`·`ConveyorLine`·`Metrics` 단위 테스트
9. `FulfillmentCenter.unity`·`_Project`로 옮기기, main PR

#### 커밋하지 않는 것

- `Assets/WarehousePack/`, `Assets/UnityWarehouseSceneHDRP/` (사용자 결정: 혼자 개발하므로 필요할 때 올림)
- `Models/agv_shelf.blend`, `Models/worker.blend`: Claude가 바꾸지 않은 변경. 커밋·수정 금지, 사용자 확인 필요

### 0단계 연습 과제 한눈에 보기 (P1 ~ P11)

| 과제 | 상태 | 씬 / 코드 | 데모 |
|---|---|---|---|
| P1 WebGL 빌드 | ✅ 완료 | `_Practice/Scenes/P01_WebGL`, `Spinner.cs` | - |
| P2 1인칭 컨트롤러 | ✅ 완료 | `P02_FPS`, `FirstPersonController.cs` | [p02](https://fl4tina.github.io/SHI_proj3-demo/p02/) |
| P3 오빗 카메라 | ✅ 완료 | `P03_Orbit`, `OrbitCamera.cs`, `CameraModeSwitcher.cs`, `ViewpointMenu.cs` | [p03](https://fl4tina.github.io/SHI_proj3-demo/p03/) |
| P4 JSON 로딩 + 상자 생성 | ✅ 에디터 확인 (12상자, 겹침 0). WebGL은 같은 데이터 계층을 쓰는 P10 웹 데모에서 확인, 단독 빌드 안 함 | `P04_Json`, `LoadingPlanView.cs`, 데이터 계층 | - |
| P5 적재 계획 재생 | ✅ 에디터 확인 (WebGL 데모 미배포) | `P05_Loading`, `LoadingPlayer.cs`, `Metrics.cs` | - |
| P6 2마디 팔 IK | ✅ 에디터 확인 (집어서 놓기 통합은 P10) | `P06_IK`, `TwoLinkIK.cs`, `ArmController.cs` | https://fl4tina.github.io/SHI_proj3-demo/p06/ |
| P7 물리 쌓기 + 붕괴·무게 판정 | ✅ 에디터·WebGL 확인 | `P07_Physics`, `StackChecker.cs`, `PhysicsStackRunner.cs`, `Metrics.cs` | https://fl4tina.github.io/SHI_proj3-demo/p07/ |
| P8 대시보드 UI | ✅ 에디터·WebGL(로컬) 확인, 웹 미배포 | `P08_UI`, `Dashboard.uxml/uss`, `Dashboard.cs`, `DashboardModel.cs`, `MinimapElement.cs`, `CenterLayout.cs` | - |
| P9 Blender → Unity (GTP 랙) | ✅ 에디터 확인 (치수 16항목 오차 0, 이후 팀 설정서 기준 1020×1020 양면 5단·Geek+ P500R로 변경, 28항목 오차 0) | `P09_Rack`, `SM_GtpRack.fbx`, `RackSpec.cs`, `RackChecker.cs`, `Models/gtp_rack.blend` | - |
| P10 | ✅ 1~4단계 완료 (U자형 그레이박스·라벨·흐름선, 선반 클릭·AGV 호출, mock 40 SKU 진열 결과, 컨베이어 → 로봇팔 → 롤테이너 적재) | `P10_Demo`, `CenterGraybox.cs`, `StorageController.cs`, `StorageGrid.cs`, `StoragePanel.cs`, `ShelfContents.cs`, `Editor/MockSlottingGenerator.cs`, `RobotArm.cs`, `ArmBoxPlacer.cs` | https://fl4tina.github.io/SHI_proj3-demo/p10/ |

#### 한글 글꼴 (2026-12-07)

- WebGL에서 IMGUI 패널 한글이 안 보이던 문제 → Pretendard(SIL OFL 1.1) 추가. `Resources/Fonts/Pretendard-Regular.otf`를 `UiFont.Apply()`가 불러와 `GUI.skin.font`에 지정. 모든 `OnGUI` 첫 줄에서 호출 (ArmController, LoadingPlayer, PhysicsStackRunner, ViewpointMenu)
- 다른 굵기는 `_Project/Art/Fonts` (Resources 밖이라 쓰기 전엔 빌드에 안 들어감). 새 OnGUI를 만들면 첫 줄에 `UiFont.Apply();`

#### P7 메모 (2026-12-07)

- `Metrics` 추가 (물리 없이 계획만으로): `FindSupports`(받침 관계, 높이 ±0.5 cm), `SupportRatios`, `FindUnsupported`(지지율 < 50 % 또는 무게중심이 받침면 밖), `FindHeavyOnLight`, `FindLoadedFragile`. 한도는 `// TODO(팀 확정)` 상수
- `StackChecker`(순수): 계획 자세 vs 물리 후 자세 → 2 cm 넘게 밀리거나 5° 넘게 기울면 붕괴
- `PhysicsStackRunner`(`_Practice`): order대로 0.2 cm 위에서 놓기 → 2 s + 잠들 때까지 대기 → 판정 → 멈춘 상자 kinematic. 바닥·좌·우·뒤 콜라이더 자동 생성(앞 −z 열림). 오른쪽 위 버튼으로 RC-01 / RC-99 / RC-98 전환
- `MockDataSource.GetLoadingPlan(id)`: RC-01 → `loading.json`, 그 밖 → `loading_{id}.json`. 테스트 계획 RC-99(받침 부족), RC-98(무게 위반)
- `Units.MToCm` 추가, `LoadingPlayer.FitToUnitBox` public으로
- 결과: RC-01 붕괴 0/12, RC-99 붕괴 3/7(P-103, P-104, P-106 = 예측과 일치), RC-98 붕괴 0 + 무거운 것 위 1 + 파손주의 위 짐 1
- 주의: 새 스크립트가 Unity 컴파일 목록에 안 들어가는 일이 있었음 → 에디터에서 파일 이름 바꿨다 되돌리니 해결
- 시나리오 버튼 7개(RC-01, 99, 98, 97, 96, 95, 94) + 랜덤(`RandomPlanGenerator`, seed 고정·자동 반복) + 속도 + 예측 vs 물리 누적 통계. `Metrics.FindAtRisk`(연쇄 포함 예측) 추가. 상세는 practice-log P7

#### P6 메모 (2026-12-04)

- `TwoLinkIK`(순수 static, `_Project/Scripts/Simulation`): yaw + 코사인 법칙 어깨/팔꿈치(elbow-up 고정) + 손목으로 툴 수직. `ForwardTip`(FK), `ToLocalRotations`(Unity 부호 변환 한 곳), `FloorReach`
- `ArmController`(`_Practice`): 바닥 클릭 → `LoadingPlayer.DropPath` 경로(들기 → 수평 → 수직 하강)로 명령점을 직선 이동, 매 프레임 IK. yaw만 속도 제한. F = 마우스 따라가기. 컴포넌트 메뉴 `Build Cube Arm`으로 큐브 팔 재생성
- 기본 치수 어깨 높이 1.2, L1 1.8, L2 1.6, 툴 0.4 → 바닥 도달 반경 3.30 m (P11 롤테이너 먼 모서리 ≈3.2 m 커버)
- 다음: P10에서 `MoveTipTo` + 상자를 `Tip` 자식으로 붙여 집어서 놓기

#### P5 메모 (2026-12-04)
- `Metrics.FindOverlaps / FindOutOfBounds / FillRatio` (cm, 허용 오차 0.01 cm). 샘플: 겹침 0, 삐져나옴 0, 적재율 45.55 %
- `LoadingPlayer`: order 순서로 [등장 → 목표 위 → 수직 하강]. 경로는 `DropPath()` 순수 함수 → **P6에서 로봇팔 끝이 이 웨이포인트를 따라가게 할 것**
- 모델: `SM_Parcel`(1 m, 중심 pivot, `T_Parcel` 아틀라스), `SM_RollContainer`(내부 100×160×80, 바닥판 윗면 0.15 m, 앞 = Unity −z 개방). 프리팹 `Prefabs/Parcels/Parcel`, `Prefabs/Props/RollContainer`(Container 자식 포함). Blender 원본은 `Models/agv_shelf.blend`의 `P5_Props` 컬렉션
- P11 롤테이너도 `LoadingPlayer`로 교체 (등장 지점 = 로봇 베이스 위)
- 남은 확인: `rot_deg = 90` 상자 (샘플에 없음)
| (추가) P11 AGV 선반 운반 | ✅ 에디터 + WebGL 확인 | `P11_AgvShelf`, `AgvShelfCarrier.cs` | [p11](https://fl4tina.github.io/SHI_proj3-demo/p11/) |

#### P11 AGV 선반 운반 (2026-12-04, 과제 목록 밖 추가 작업)
- Blender MCP로 `SM_ShelfPod`(90×237.5×90 cm, 양면 4열×12단, 다리 35 cm)와 `SM_AGV` + `SM_AGV_Lift`(리프트 pivot = 윗면) 제작 → `Models/agv_shelf.blend`, FBX `_Project/Art/Models/` (Scale 1, 회전 없음 확인, AGV 앞 = Unity +Z)
- FBX 내보내기 설정: `apply_scale_options=FBX_SCALE_ALL`, `axis_forward=-Z`, `axis_up=Y`, `bake_space_transform=True`. 머티리얼은 Unity URP 머티리얼(`_Project/Art/Materials`)로 이름 기준 remap
- 프리팹 `Prefabs/Props/ShelfPod`, `Prefabs/Robot/AGV`
- `AgvShelfCarrier`: 포장대 뒤 A(12.4, -9.2) → 로봇셀 B(21.0, -9.2) 왕복. 회전 → 직진, 리프트 10 cm 상승(선반 5.6 cm 뜸), 들고 돌 때 선반 방향 유지
- 씬: P04의 Player(1인칭) + CameraRig(Tab 전환, 시점 버튼 Overview / 4 Packing / AGV / 6 Robot Cell) 이식, 롤테이너 RC-01(24.6, -6)에 P4 적재 12상자
- 로봇셀 펜스는 반투명(`M_FenceMesh`), 서쪽 z -9.8 ~ -8.4에 AGV 출입구
- 선반 3종 운반 (같은 날 추가): 노란 칸 선반 `ShelfPod`(12.4), 사진 속 Kiva 선반 `ShelfPodOpen`(10.4, 파란 기둥·흰 판 6단·검정 십자 칸막이, 물품 없음), `BoltlessPod`(14.4, `SM_PodBase` 받침대 위에 WarehousePack `BoltlessShelvingUnit` 2개를 등 맞대 올림). 모두 z -9.2, 바닥 90×90 cm
  - 선반마다 `CarriableShelf.undersideY`(리프트 닿는 높이): ShelfPod 0.344, 나머지 0.33 → 선반 뜨는 높이 5.6 / 7 cm
  - `AgvShelfCarrier.shelves` 배열 순서대로 하나씩: 선반 자리 → 남쪽 통로(z -10.8) → 로봇셀 입구(18.6, -9.2) → 내려놓는 자리(21.0, -9.2) → 대기 → 같은 길로 반납
  - **`BoltlessPod` 프리팹은 `Assets/WarehousePack/`(git 미추적) 프리팹을 참조**. 팀원 PC에 이 팩이 없으면 선반 부분이 빠진다 → 팩 커밋 여부(라이선스) 결정 필요
- 주의: Unity MCP 패키지가 Play 종료 직후 웹소켓 스레드에서 에디터를 크래시시킨 적 있음(1회). 크래시 나면 Unity 재시작 → MCP 자동 재연결
