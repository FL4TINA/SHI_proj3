# 물류센터 디지털 트윈 대시보드 (3차 팀 프로젝트)

삼성중공업 DT 딥러닝 3차 팀 프로젝트. AI Hub 「물류공간 예측 데이터」로 물품 치수를 추정하고, 진열·포장·롤테이너 적재를 최적화하는 파이프라인을 만든다.
이 저장소는 그중 **Unity 웹(WebGL) 대시보드**와, 그 위에 올릴 **게임 모드**를 담당한다.

- 장면: 쿠팡식 풀필먼트센터 (입고 → 진열 → 집품 → 포장 → 출고 확인 → 로봇팔 롤테이너 적재)
- 보기 방식: 오빗 카메라(단계별 이동) + 1인칭 걷기
- 데이터: 팀원이 만드는 비전 모델·배치 엔진의 JSON 출력. **모델은 아직 없으므로 mock JSON으로 먼저 끝까지 동작하게 만든다**
- 참고용 3D 프로토타입(웹): https://claude.ai/artifact/LPgZ14Jsfnrv7Mjra9jovZ
- **진행 상황·세션 인계는 [docs/progress.md](docs/progress.md)를 먼저 읽는다** (어디까지 했는지, 남은 단계, 환경 메모). 과제별 상세 기록은 `docs/practice-log.md`

---

## 기술 스택

| 영역 | 도구 |
|---|---|
| 엔진 | Unity 6, 빌드 타깃 WebGL |
| 3D 모델링 | Blender + Blender MCP (`.mcp.json`: `uvx mcp-for-blender`, 구 이름 `blender-mcp`) |
| 에디터 자동화 | Unity MCP: CoplayDev "MCP for Unity" v10.3.0 (`manifest.json` git URL), `.mcp.json` HTTP `localhost:8080/mcp` |
| 백엔드 (나중에) | FastAPI, REST. Unity는 `UnityWebRequest`로 호출 |
| 게임 파트 (2단계) | LangGraph 에셋 생성 에이전트 + LangSmith 추적·평가 |

---

## 폴더 구조

- 저장소 루트: `docs/`, `Models/`(Blender `.blend` 원본), `Unity/`, `data/team/<날짜>/`(팀이 넘긴 모델 예측·규격 상자 JSON. mock 생성기 `Editor/MockSlottingGenerator`·`MockOrderGenerator`의 입력)
- **Unity 프로젝트 루트: `Unity/SHI_Proj3/`** (Unity 6000.6.11f1, URP). 아래 `Assets/` 경로는 모두 이 폴더 기준이다
- `docs/`는 저장소 루트에 둔다 (Unity 프로젝트 밖)

```
Assets/
  _Project/
    Art/            Blender에서 내보낸 FBX/GLB, 머티리얼, 텍스처
    Prefabs/        Stations/, Props/, Robot/, Parcels/
    Scenes/         FulfillmentCenter.unity
    Scripts/
      Core/         데이터 모델(JSON DTO), 단위 변환, 이벤트
      Data/         IDataSource, MockDataSource, ApiDataSource
      Simulation/   컨베이어, AGV, 소팅봇, 로봇팔, 롤테이너
      Camera/       OrbitCamera, FirstPersonController
      UI/           대시보드 패널, 단계 패널, 미니맵
      Game/         (2단계) 라운드, 정산, 상점, 플레이어 입력
  StreamingAssets/
    mock/           item.json, slotting.json, packing.json, loading.json
docs/
  asset-log.jsonl   Blender MCP 에셋 작업 기록 (아래 형식)
```

- 경로에 한글·공백 금지
- `Library/`, `Temp/`, `Logs/`, `UserSettings/`는 건드리지 않는다 (`.gitignore`로 제외됨)
- `.meta` 파일은 반드시 에셋과 함께 커밋한다

---

## 좌표·단위 규칙 (가장 중요)

- **JSON은 cm, Unity는 m.** 변환은 `Units.CmToM()` 한 곳에서만 한다
- Unity 좌표: Y가 위, 1 unit = 1 m
- **위치·공간 크기 배열은 모두 `[x, y, z]` 순서** (x = 폭, y = 높이, z = 깊이). 예: 롤테이너 내부 `container_inner_cm: [100, 160, 80]`
- **적재 JSON의 `pos_cm`은 롤테이너 내부 바닥의 왼쪽 앞 모서리를 원점으로 한, 상자의 최소 모서리(min corner) 좌표**다
- `rot_deg`는 수직축(Y) 회전만, 0 또는 90
- `dims_cm`만 예외로 `[긴 변, 중간 변, 짧은 변]` 순서. 상자는 눕혀서(짧은 변이 높이) 놓는다
  - `rot_deg = 0`: 긴 변 → x, 짧은 변 → y, 중간 변 → z
  - `rot_deg = 90`: 중간 변 → x, 짧은 변 → y, 긴 변 → z
- 위 정의는 팀(배치 엔진 담당)과 **최종 확정 전**이다. 바뀌면 이 섹션과 `Units`/`LoadingPlayer`만 고친다

---

## 데이터 형식 (JSON 4종)

모든 JSON은 `Scripts/Core/Dto`의 클래스로 역직렬화한다. 필드 추가는 괜찮지만 이름 변경은 팀과 합의 후에만 한다.

### 물품 JSON (입고 검수 / 출고 확인 공통)
```json
{
  "item_id": "8801234567890",
  "station": "inbound",
  "category": 3,
  "irregular": true,
  "dims_cm": [12.0, 9.5, 9.0],
  "weight_kg": 0.4,
  "fragile": true,
  "cold": false,
  "confidence": 0.82
}
```
- `station`: `inbound` | `outbound`
- `weight_kg`는 저울 입력(예측 아님)
- `confidence`: 모델 확신도(0~1). 모델이 없을 때는 mock 값. 0.6 미만이면 대시보드 경고, 게임에서는 예외 처리 이벤트

### 진열 JSON
```json
{ "item_id": "8801234567890", "shelf": "P-0217", "cell": "L3-C2", "cell_size_cm": [30, 40, 25], "zone": "ambient" }
```
- 추가 필드 (우리 mock, 팀 합의 전): `qty`, `layers`, `face` ("A" 앞면 | "B" 뒷면, 양면 선반). 물품 JSON에는 `name`, `grade`, `qty`, `liquid`

### 냉동 구역 (2026-12-09, 냉동 구역 가이드)
- 구역마다 `GridZone` 하나(`StorageGrid.Ambient`, `StorageGrid.Freezer`)와 `StorageController` 하나(`zone` = `ambient` | `cold`). 경로·AGV·선반은 자기 구역 밖으로 안 나간다 (`GridZone.Contains`)
- 냉동품은 F- 선반에만. 주문에 냉동품이 있으면 **택배를 나눈다**: 상온 상자 `O-55012` + 보냉 상자 `O-55012-F`
- **냉동은 2층 전용 층** (2026-12-09 피드백 "층 하나를 냉동 전용으로", 리프트 없음): 2층에 입고 도크 → 검수 → 냉동실 → 피킹 → 포장 → 출고 확인 → 로봇팔 `arm-2` → 보냉 롤테이너 `RC-10-F` → 2층 출고 도크가 따로 있다. 트럭은 램프로 2층 데크에 오른다. 적재 JSON도 층마다 (`loading_RC-10.json`, `loading_RC-10-F.json`)
- 층마다 `InboundFeeder`·`OutboundFlow` 하나씩 (`floorY`, 토트 이름). 2층 것은 모두 레이어 `Floor2`, `FloorView`가 보는 층이 1층이면 그리지 않는다 (오빗 F 키 = 층 이동)
- 보냉 상자 F1 ~ F6, 벽 2.5 cm, 아이스팩 층 3 cm, 과대포장 기준 안쪽 부피 25 % (`ColdPackSpec`, 우리 가정 `TODO(팀 확정)`)

### 포장 JSON
```json
{ "order_id": "O-55012", "items": ["8801…890", "8802…114"], "box": "B3", "box_size_cm": [34, 25, 21], "fill_ratio": 0.58 }
```
- 추가 필드 (우리 mock, 팀 합의 전): `parcel` (택배 ID, 보냉은 `-F`), `zone` (`ambient` | `cold`). 한 주문이 택배 두 줄이 될 수 있다. 적재 JSON `parcel`은 이 택배 ID

### 적재 JSON (로봇팔이 그대로 실행)
```json
{
  "container": "RC-12",
  "camp": "camp-A",
  "robot": "arm-1",
  "container_inner_cm": [100, 160, 80],
  "placements": [
    { "order": 1, "parcel": "O-55012", "dims_cm": [34, 25, 21], "pos_cm": [0, 0, 0], "rot_deg": 90 }
  ]
}
```
- `placements`는 `order` 순서대로 실행
- `dims_cm`은 출고 확인에서 **실측한** 값

---

## 코드 구조 원칙

1. **데이터 소스는 인터페이스 하나로 감싼다.** mock과 실제 API를 바꿔 끼울 수 있어야 한다
   ```csharp
   public interface IDataSource {
       Task<ItemDto[]> GetItems(string station);
       Task<SlottingDto[]> GetSlotting();
       Task<PackingDto[]> GetPacking();
       Task<LoadingPlanDto> GetLoadingPlan(string containerId);
   }
   ```
   `MockDataSource`는 `StreamingAssets/mock/*.json`을 `UnityWebRequest`로 읽는다 (WebGL에서는 `File.ReadAllText` 불가)
2. **처리기(Solver)도 인터페이스로 분리한다.** 대시보드는 AI 처리기, 게임 모드는 플레이어 입력 처리기를 쓰고, 둘 다 같은 JSON을 만든다
   ```csharp
   public interface IPlacementSolver { Task<LoadingPlanDto> Solve(ParcelDto[] parcels, ContainerSpec spec); }
   // AiPlacementSolver (엔진 결과 불러오기), PlayerPlacementSolver (게임에서 플레이어가 놓은 결과)
   ```
3. **지표 계산은 한 곳(`Metrics`)에서만** 한다. 대시보드와 게임 정산이 같은 함수를 쓴다
   - 선반 칸 용적 활용률, 상자 채움률, 롤테이너 적재율, 배치 실패 수, 붕괴 여부
4. MonoBehaviour는 얇게, 로직은 순수 C# 클래스로 둬서 테스트할 수 있게 한다

---

## 장면 레이아웃 (U자형 확정, 참고 아티팩트 기준, 단위 m)

참고: https://claude.ai/artifact/Qc13zn4jhW5WisLGQa3hbg (U자형 물류센터 · 입고 40종 선반 배치)
코드상 기준은 `Scripts/Core/CenterLayout.cs`(구역·단계·흐름선)와 `StorageGrid.cs`(보관 그리드)다. 바꾸면 이 표와 같이 고친다.

- 건물 64 × 44 m: x −32 ~ 32, z 0 ~ 44. **앞벽 z = 0에 입고·출고 도크가 함께** 있고(U자 흐름), 트럭은 벽 밖 z < 0
- 앞 = −z(도크 쪽), 왼쪽 = −x. 아티팩트(three.js, 오른손 좌표)는 안쪽이 −z라 숫자를 그대로 옮기면 Unity(왼손 좌표)에서 좌우가 뒤집혀 보인다 → **아티팩트 좌표의 z 부호만 뒤집어** 쓴다
- 흐름: 입고 도크(왼쪽 앞) → 검수 → 입고 스테이션 → 안쪽 AGV 보관 구역 → 피킹 스테이션 → 포장 → 출고 확인 → 로봇팔 적재 → 소팅 → 출고 도크(오른쪽 앞)

| 구역 | 위치(x, z) | 비고 |
|---|---|---|
| 입고 도크 | 문 x −22, −17, −12 / 앞벽 z 0 | 트럭 3대 |
| 입고 컨베이어 | x −17, z 1 ~ 10 | 도크에서 안쪽으로 9 m |
| 1 입고 검수 부스 | (−17, 6) | 카메라 3대, 치수 측정 |
| 2 입고 스테이션 (진열) | (−8, 16) | AGV 정차 칸 (−8, 17.6) |
| AGV 보관 구역 | x −20.4 ~ 20.4, z 18.8 ~ 41.6 | QR 그리드, 양면 선반 360칸 (아래) |
| 3 피킹 스테이션 | (8, 16) | AGV 정차 칸 (8, 17.6) |
| 4 포장 | (12.5, 12) | 출고 컨베이어 옆 |
| 출고 컨베이어 | x 8 ~ 24.7, z 11 | |
| 5 출고 확인 부스 | (18, 11) | |
| 6 로봇팔 셀 | 로봇 베이스 (26.6, 12.5), 픽업 (24.7, 11), 롤테이너 (28.7, 11) | 안전 펜스 x 23.5 ~ 30.3, z 8.2 ~ 14.8 |
| 소팅 구역 | x 12 ~ 22, z 2 ~ 7 | 롤테이너 두 줄 |
| 출고 도크 | 문 x 12, 17, 22 / 앞벽 z 0 | 트럭 3대 |
| 7 관제 화면 | (0, 3.6, 43.8) | 뒷벽 |
| 2층 (냉동 전용 층) | 건물 전체, 바닥 높이 6 (`StorageGrid.FreezerFloorY`, 슬래브 0.3) | 1층과 **같은 x, z**에 입고 컨베이어·검수 아치·입고/피킹 스테이션·피킹 롤러·포장대·출고 컨베이어·출고 확인·로봇셀(arm-2, RC-10-F). 높이만 다르다 |
| 냉동실 (2층) | x −10.2 ~ 10.2, z 16.95 ~ 25 | AGV 선반 24칸 F-001 ~ F-024 (2열 × 1줄 × 6×2, x −7.8부터), AGV 2대, 주차 (±8.4, 24.2). 창구 = 1층 정차 칸과 같은 (∓8, 17.6), 창구 벽 가운데 사람 문 |
| 2층 도크 | 문 x −17(입고), 17(출고) / 앞벽 z 0 | 트럭 데크 x −24 ~ 40, z −14 ~ 0 (1층 트럭은 그 밑). 램프: 건물 오른쪽 밖 x 34 ~ 40, z 44(바닥) → 0(2층) |
| 계단 (사람) | x −30.8, z 3 → 12.6 | 32단 (단 0.1875 × 0.3), 2층 바닥 구멍 z 8.1 ~ 12.6 |

### AGV 보관 구역 (QR 그리드)
- 기준 문서: 팀 「시뮬레이션 환경 설정」 https://claude.ai/artifact/Nc5Am9A3XmJSf2xXgiXNkf (2026-12-07). 규격은 `RackSpec`/`AgvSpec`/`SlottingRules`/`StorageGrid` 상수에 모음
- 선반: `SM_GtpRack` **1020 × 1020 mm 양면 5단** (단 높이 500/350/250/250/250, 하중 150/100/50/50/50 kg, 밑면 300, 전체 2020). 가운데 칸막이로 A면(−z)·B면(+z), 면 바닥 940 × 480. 물품 합 400 kg, 선반 120 kg
- 로봇: **Geek+ P500R** 950 × 702 × 275 mm, 600 kg, 리프트 60 mm (`SM_AGV`). 레인에서 z 방향으로 똑바로 들어간다. 들고 돌 때 선반 방향은 그대로(턴테이블), **선반 회전은 스테이션에서만** (B면이 필요할 때 180°)
- 칸 1.2 × 1.2 m (선반 + 180 mm). 블록 = 6칸(x) × 2칸(z) = 7.2 × 2.4 m. 블록 5열(x) × 6줄(z), 레인 폭 1.2 m → 360칸
- 앞 레인 z 19.4, 줄 사이 레인 z 23.0, 26.6, 30.2, 33.8, 37.4, 뒤 레인 z 41.0. 세로 레인 x ±4.2, ±12.6
- 진열 규칙(설정서): 긴 변 50 cm 초과·20 kg 이상은 팔레트 랙, 짧은 변을 높이로 눕힘(액체는 세움), 간격 25 mm, 위 여유 80 mm
- 앞줄 칸은 앞 레인에서, 뒷줄 칸은 뒤 레인에서 들어간다. AGV는 선반 밑에서 돌지 않는다(들고 나서만 회전)
- 교통 (2026-12-08): **레인은 일방통행**(`LaneNetwork`: 가로·세로 번갈아, 보관 구역 밖 x ±21.6 둘레 레인이 반시계 고리), AGV는 앞 2.4 m씩만 예약. AGV 8대, 쉴 때는 둘레 밖 주차 자리(x ±22.8). 기다리는 호출이 있으면 주차하지 않고 바로 이어받음
- 스테이션 앞 대기 칸 3개: 정차 칸에서 −x로 1.2 m 간격 (입고 x −9.2 ~ −11.6, 피킹 x 6.8 ~ 4.4, z 17.6). 다음 선반들이 미리 와서 줄 섬
- 선반 번호 S-001 = 앞 왼쪽 첫 칸, 블록 안에서 x 순서

- 1인칭: 눈높이 1.65 m, 걷기 3.8 m/s, 달리기 7.5 m/s, Space 점프 1 m. 펜스 구역은 진입 불가. **보관 구역은 레인만 걸을 수 있고**(선반 블록마다 투명 벽) AGV는 사람이 가는 쪽 0.8 m 안에 있으면 멈춘다 (2026-12-07 변경)
- 작업장 반경 약 4 m 안에 들어가면 해당 단계 설명 패널 표시

---

## 에셋 규칙 (Blender MCP)

- 치수가 데이터와 맞아야 하는 것(롤테이너, 컨베이어, 선반, 펜스, 부스)은 **bpy 코드로 치수를 지정해 모델링**한다. 생성형 3D(Hyper3D 등)는 작업자·지게차·트럭 같은 소품에만 쓴다
- **택배 상자는 Blender에서 1×1×1 m 단위 상자 하나만** 만든다(테이프·라벨 텍스처 포함). Unity에서 `dims_cm`으로 스케일한다
- **로봇팔은 마디별로 분리**한다: Base, Turret, UpperArm, Forearm, Wrist, SuctionCup. 각 마디의 원점(pivot)은 회전 관절 위치에 둔다
- Blender 단위는 m, 내보내기 전에 Apply All Transforms. 형식은 **FBX로 통일** (GLB/glTFast는 쓰지 않음, P9 확정)
  - Blender 내보내기: `apply_scale_options='FBX_SCALE_ALL'`, `axis_forward='-Z'`, `axis_up='Y'`, `bake_space_transform=True`, `object_types={'MESH','EMPTY'}`, `add_leaf_bones=False`
  - Unity 임포트: Scale Factor 1, Convert Units 켬(`useFileScale`), Bake Axis Conversion 끔, 카메라·라이트·애니메이션 끔. 머티리얼은 이름이 같은 `_Project/Art/Materials/*.mat`로 remap
  - **축 변환: Blender (x, y, z) → Unity (−x, z, −y).** Unity의 앞(−z)은 Blender +Y, Unity의 왼쪽(−x)은 Blender +X. 앞·뒤·좌·우가 들어간 이름(`Post_LF`, `Lip_1_F`)은 Unity 기준으로 붙인다
  - 치수가 데이터와 맞아야 하는 에셋은 규격을 `Scripts/Core`의 spec(예: `RackSpec`, cm)에 두고, 임포트 후 측정 검사(예: `RackChecker`, 허용 0.1 cm)로 확인한다
  - 데이터 원점이 필요한 곳(칸 바닥 왼쪽 앞 모서리 등)은 빈 오브젝트 `Socket_*`로 함께 내보낸다
- 폴리곤 예산(WebGL): 롤테이너 3k, 컨베이어 1m당 1k, 로봇팔 전체 8k, 소품 5k 이하. 철망·격자는 메시 대신 알파 텍스처
- 이름: `SM_RollContainer`, `SM_Conveyor_1m`, `SK_RobotArm`, 머티리얼 `M_Kraft`, `M_SafetyYellow`
- 색: 크라프트 `#C99A5F`, 안전 노랑 `#FFC400`, 잉크 `#2B2521`, 파손 빨강 `#D9231A`
- Blender 작업 전 `.blend` 저장. 큰 요청은 작은 단계로 나눈다

### 에셋 작업 기록 (`docs/asset-log.jsonl`, 한 줄에 하나)
Blender MCP로 에셋을 하나 만들 때마다 한 줄을 추가한다. 2단계 LangGraph 에이전트의 평가 데이터셋과 기준선(baseline)으로 쓴다.
```json
{"date":"2026-12-02","asset":"roll_container","request":"내부 100×80×160cm, 철망 벽, 바퀴 4개","spec":{"dims_cm":[100,80,160],"poly_budget":3000},"attempts":3,"failures":["바퀴가 바닥보다 위"],"final_dims_cm":[100.2,80.0,160.1],"polycount":2840,"minutes":18,"final_ok":true}
```

---

## WebGL 제약

- 파일 읽기는 `UnityWebRequest`만 (StreamingAssets 포함)
- `System.Net` 소켓 사용 불가. 실시간 갱신은 REST 폴링(2~5초)으로 시작
- 백엔드는 CORS 허용 필요
- 마우스 잠금(`Cursor.lockState`)은 사용자 클릭 이후에만 걸린다. "클릭하면 시선 고정" 안내 표시
- 쌓인 상자의 Rigidbody는 안정되면 sleep 또는 kinematic으로 전환
- 압축 빌드가 서버에서 안 열리면 Decompression Fallback 켜기

---

## 0단계: Unity 기초 연습 (주제 확정 전)

데이터 주제(물류 / 조선 배관)가 정해지기 전에, **주제와 무관한 재사용 모듈**을 작은 과제로 만들며 기초를 다진다.
결과물은 버리지 않고 1단계에서 그대로 쓴다.

### 연습 원칙
- 물체는 **"직육면체 + 치수"**로만 다룬다. 택배 상자든 배관 피팅의 외접 박스든 같은 코드로 처리
- 보관 공간은 **"칸이 있는 랙"** 하나로 추상화한다 (칸 크기만 바꿔 물류 선반·배관 랙·의장품 창고에 대응)
- 장면 소품은 큐브로 둔다. 실제 모델은 주제 확정 후 Blender MCP로 교체
- **사용자가 먼저 직접 짜고, Claude는 막힌 부분을 설명·리뷰하는 방식이 기본.** 사용자가 "짜줘"라고 하면 그때 작성한다. 특히 IK(과제 6)와 비동기 로딩(과제 4)은 원리 설명을 곁들인다
- 과제 하나가 끝날 때마다 git 커밋 + `docs/practice-log.md`에 짧은 메모 (배운 것, 막힌 것, 해결 방법)
- 연습 씬은 `Assets/_Practice/Scenes/`에 과제별로 만들고, 완성된 스크립트만 `Assets/_Project/Scripts/`로 옮긴다

### 과제 목록
- [x] **P1. WebGL 빌드 확인**: 빈 프로젝트에서 회전하는 큐브를 WebGL로 빌드해 로컬 서버로 브라우저에 띄운다
  - 완료 기준: 브라우저에서 동작. 압축 설정(Brotli/Gzip/Decompression Fallback)과 로컬 서버 실행 방법을 `practice-log.md`에 기록
- [x] **P2. 1인칭 컨트롤러** `FirstPersonController`: CharacterController, WASD + Shift 달리기, 마우스 시선, `Cursor.lockState`, Esc로 잠금 해제
  - 완료 기준: WebGL에서 클릭 후 시선 고정, 벽·펜스 통과 안 됨, 눈높이 1.65 m, 걷기 3.8 m/s
- [x] **P3. 오빗 카메라** `OrbitCamera`: 드래그 회전, 휠 확대, 우클릭 이동, `FlyTo(position, target, duration)`
  - 완료 기준: 버튼을 누르면 1.5초 동안 부드럽게(ease in-out) 지정 시점으로 이동. 1인칭 ↔ 오빗 전환 가능
- [x] **P4. JSON 로딩 + 상자 생성** `MockDataSource`, `Units`, DTO
  - `StreamingAssets/mock/loading.json`을 `UnityWebRequest`로 읽어 cm 치수대로 상자 12개 생성 (아래 샘플)
  - 완료 기준: 에디터와 WebGL 둘 다 동작. 단위 변환은 `Units`에서만. async/await 또는 코루틴 중 하나로 통일
- [x] **P5. 적재 계획 재생** `LoadingPlayer`
  - `placements`를 `order` 순서로, 좌표 규칙(위 "좌표·단위 규칙")에 맞춰 하나씩 내려놓는 애니메이션
  - 완료 기준: 샘플 12상자가 롤테이너 안에 겹침·삐져나옴 없이 쌓인다. 겹침 검사 함수 `Metrics.FindOverlaps()` 작성
- [x] **P6. 2마디 팔 IK** `TwoLinkIK`
  - 큐브로 만든 팔(베이스 회전 + 어깨 + 팔꿈치 + 수직 툴). 해석적 IK(코사인 법칙)
  - 완료 기준: 마우스로 바닥을 클릭하면 팔 끝이 그 점에 닿는다. 도달 불가 지점은 최대 거리로 클램프. 이후 P5와 합쳐 "집어서 놓기"
- [x] **P7. 물리 쌓기 + 붕괴 감지** `StackChecker`
  - Rigidbody로 상자를 떨어뜨려 쌓고, 일정 시간 뒤 위치가 임계값 이상 변하면 붕괴로 판정
  - 완료 기준: 지지면이 부족한 배치는 붕괴로 감지. 안정된 상자는 sleep 또는 kinematic 전환으로 WebGL 프레임 유지
- [x] **P8. 대시보드 UI**: 지표 카드(적재율, 상자 수, 실패 수), 단계 패널(제목·설명·입출력), 미니맵(위에서 본 렌더 텍스처 또는 2D 그리기)
  - 완료 기준: 숫자가 JSON·`Metrics` 값으로 갱신. 1280×720과 좁은 화면에서 레이아웃이 안 깨짐
- [x] **P9. Blender MCP → Unity 한 바퀴**: Blender MCP로 "칸 4×3, 칸 내부 50×40×30 cm" 랙 하나를 bpy로 모델링 → FBX/GLB 내보내기 → 임포트 (**실제로는 아티팩트 선반 규격 유효 120×60 cm·3단·단 높이 50 cm로 만듦 → 이후 정사각형 90×90 → 팀 설정서 1020×1020 양면 5단으로 변경**, `SM_GtpRack`)
  - 완료 기준: Unity에서 칸 치수가 cm 단위로 정확히 일치. 내보내기·임포트 설정을 이 문서 "에셋 규칙"에 반영. `docs/asset-log.jsonl` 첫 기록
- [x] **P10. 미니 데모 통합 빌드** (아티팩트 느낌의 U자형 센터 장면 `P10_Demo`로 진행: 1 그레이박스·색감·라벨·흐름선 → 2 선반 클릭·AGV 호출 → 3 배치 결과(mock 40 SKU) → 4 로봇팔 적재): 1인칭으로 걸어가 로봇팔(P6)이 컨베이어 끝에서 상자를 집어 롤테이너에 적재 계획(P5)대로 쌓고, UI(P8)에 적재율이 올라가는 장면
  - 완료 기준: WebGL 빌드에서 끝까지 동작

### 샘플 mock 데이터
P4에서 아래 내용으로 파일을 만든다. 롤테이너 내부 100×160×80 cm(x, y, z)에 2×2로 3층, 12상자. 무거운 것 아래, 파손주의는 맨 위.

`Assets/StreamingAssets/mock/loading.json`
```json
{
  "container": "RC-01",
  "camp": "camp-A",
  "robot": "arm-1",
  "container_inner_cm": [100, 160, 80],
  "placements": [
    { "order": 1,  "parcel": "P-001", "dims_cm": [50, 40, 30], "pos_cm": [0, 0, 0],   "rot_deg": 0, "weight_kg": 8.0, "fragile": false },
    { "order": 2,  "parcel": "P-002", "dims_cm": [50, 40, 30], "pos_cm": [50, 0, 0],  "rot_deg": 0, "weight_kg": 7.5, "fragile": false },
    { "order": 3,  "parcel": "P-003", "dims_cm": [50, 40, 30], "pos_cm": [0, 0, 40],  "rot_deg": 0, "weight_kg": 7.2, "fragile": false },
    { "order": 4,  "parcel": "P-004", "dims_cm": [50, 40, 30], "pos_cm": [50, 0, 40], "rot_deg": 0, "weight_kg": 6.8, "fragile": false },
    { "order": 5,  "parcel": "P-005", "dims_cm": [50, 40, 25], "pos_cm": [0, 30, 0],  "rot_deg": 0, "weight_kg": 4.0, "fragile": false },
    { "order": 6,  "parcel": "P-006", "dims_cm": [50, 40, 25], "pos_cm": [50, 30, 0], "rot_deg": 0, "weight_kg": 3.6, "fragile": false },
    { "order": 7,  "parcel": "P-007", "dims_cm": [50, 40, 25], "pos_cm": [0, 30, 40], "rot_deg": 0, "weight_kg": 3.5, "fragile": false },
    { "order": 8,  "parcel": "P-008", "dims_cm": [50, 40, 25], "pos_cm": [50, 30, 40],"rot_deg": 0, "weight_kg": 3.1, "fragile": false },
    { "order": 9,  "parcel": "P-009", "dims_cm": [50, 40, 20], "pos_cm": [0, 55, 0],  "rot_deg": 0, "weight_kg": 2.0, "fragile": false },
    { "order": 10, "parcel": "P-010", "dims_cm": [50, 40, 20], "pos_cm": [0, 55, 40], "rot_deg": 0, "weight_kg": 1.8, "fragile": false },
    { "order": 11, "parcel": "P-011", "dims_cm": [45, 35, 20], "pos_cm": [50, 55, 0], "rot_deg": 0, "weight_kg": 1.2, "fragile": true },
    { "order": 12, "parcel": "P-012", "dims_cm": [45, 35, 20], "pos_cm": [50, 55, 40],"rot_deg": 0, "weight_kg": 0.9, "fragile": true }
  ]
}
```

`Assets/StreamingAssets/mock/items.json` (P8 UI, 입고 검수 표시용)
```json
[
  { "item_id": "8801000000011", "station": "inbound",  "category": 3, "irregular": true,  "dims_cm": [12.0, 9.5, 9.0],  "weight_kg": 0.4, "fragile": true,  "cold": false, "confidence": 0.82 },
  { "item_id": "8801000000028", "station": "inbound",  "category": 1, "irregular": false, "dims_cm": [30.0, 20.0, 8.0], "weight_kg": 1.1, "fragile": false, "cold": false, "confidence": 0.94 },
  { "item_id": "8801000000035", "station": "inbound",  "category": 7, "irregular": true,  "dims_cm": [25.0, 6.0, 6.0],  "weight_kg": 0.3, "fragile": false, "cold": true,  "confidence": 0.55 },
  { "item_id": "P-001",         "station": "outbound", "category": 0, "irregular": false, "dims_cm": [50.0, 40.0, 30.0],"weight_kg": 8.0, "fragile": false, "cold": false, "confidence": 0.91 }
]
```
- `confidence` 0.55인 항목은 0.6 미만 경고 표시를 확인하는 용도

### 연습용 폴더
```
Assets/_Practice/
  Scenes/   P01_WebGL, P02_FirstPerson, P03_Orbit, P04_Json, P05_Loading, P06_IK, P07_Physics, P08_UI, P10_Demo
  Scripts/  과제 중 임시 코드 (완성되면 _Project/Scripts로 이동)
docs/
  practice-log.md
```

---

## 개발 단계

### 1단계: 대시보드 MVP
- [ ] 그레이박스 장면 (위 레이아웃)
- [ ] Blender MCP로 롤테이너, 컨베이어, 펜스, 부스, 로봇팔(마디 분리), 단위 상자 제작 → 임포트 → 프리팹
- [ ] OrbitCamera (단계 클릭 시 이동) + FirstPersonController (WASD, 마우스, 충돌)
- [ ] MockDataSource + DTO + Units
- [ ] 로봇팔 2마디 해석적 IK, 적재 JSON 재생 (12상자 mock)
- [ ] 대시보드 UI: 입고 건수, 선반 칸 사용률, 롤테이너 적재율, 단계 패널, 미니맵
- [ ] WebGL 빌드 + 웹페이지 임베드

### 2단계: 게임 모드
- 같은 장면·JSON·지표를 재사용. 플레이어가 검수·진열·포장·적재를 직접 하고 같은 지표로 채점
- 진행: 수작업 → AI 보조(추천 하이라이트) → 부분 자동화(장비 구매) → 관제(대시보드 화면 + 예외 처리)
- 정산: 처리량 + 효율 보너스 + 정확도 보너스 − 파손·붕괴·과대포장(포장공간비율 50% 초과)·적치 실패
- 상점 장비 = 단계별 AI 처리기 켜기. 출고 확인 부스 없이 로봇팔만 사면 적재 실패 증가
- 게임용 신규 에셋(장비 등급별 모델, 상자 변형, 아이콘)은 LangGraph 에이전트로 생산하고 LangSmith로 추적·평가

---

## Claude Code 작업 규칙

- MCP로 장면·에셋을 크게 바꾸기 전에 git 커밋
- 새 스크립트는 위 폴더 구조와 인터페이스를 따른다. 데이터 형식을 임의로 바꾸지 않는다
- 단위 변환을 여기저기 흩뿌리지 않는다 (`Units`만 사용)
- WebGL에서 안 되는 API(스레드, 소켓, 동기 파일 IO)를 쓰지 않는다
- Blender MCP로 에셋을 만들면 `docs/asset-log.jsonl`에 기록을 남긴다
- 확정되지 않은 값(롤테이너 내부 치수, 좌표 원점)은 상수 한 곳에 모으고 `// TODO(팀 확정)` 주석을 단다
