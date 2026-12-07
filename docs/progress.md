# 진행 상황 / 세션 인계 노트

새 세션은 이 문서부터 읽는다. 과제별 상세 기록(배운 것·막힌 것)은 [practice-log.md](practice-log.md).
마지막 갱신: 2026-12-04

---

## 한눈에 보기

| 과제 | 상태 | 씬 / 코드 | 데모 |
|---|---|---|---|
| P1 WebGL 빌드 | ✅ 완료 | `_Practice/Scenes/P01_WebGL`, `Spinner.cs` | - |
| P2 1인칭 컨트롤러 | ✅ 완료 | `P02_FPS`, `FirstPersonController.cs` | [p02](https://fl4tina.github.io/SHI_proj3-demo/p02/) |
| P3 오빗 카메라 | ✅ 완료 | `P03_Orbit`, `OrbitCamera.cs`, `CameraModeSwitcher.cs`, `ViewpointMenu.cs` | [p03](https://fl4tina.github.io/SHI_proj3-demo/p03/) |
| P4 JSON 로딩 + 상자 생성 | 🟡 에디터 확인, WebGL은 P11 빌드 안에서 확인. practice-log P4 기록·단독 데모 남음 | `P04_Json`, `LoadingPlanView.cs`, 데이터 계층 | - |
| P5 적재 계획 재생 | ✅ 에디터 확인 (WebGL 데모 미배포) | `P05_Loading`, `LoadingPlayer.cs`, `Metrics.cs` | - |
| P6 2마디 팔 IK | ✅ 에디터 확인 (집어서 놓기 통합은 P10) | `P06_IK`, `TwoLinkIK.cs`, `ArmController.cs` | https://fl4tina.github.io/SHI_proj3-demo/p06/ |
| P7 물리 쌓기 + 붕괴·무게 판정 | ✅ 에디터·WebGL 확인 | `P07_Physics`, `StackChecker.cs`, `PhysicsStackRunner.cs`, `Metrics.cs` | https://fl4tina.github.io/SHI_proj3-demo/p07/ |
| P8 대시보드 UI | ✅ 에디터·WebGL(로컬) 확인, 웹 미배포 | `P08_UI`, `Dashboard.uxml/uss`, `Dashboard.cs`, `DashboardModel.cs`, `MinimapElement.cs`, `CenterLayout.cs` | - |
| P9 Blender → Unity (GTP 랙) | ✅ 에디터 확인 (치수 16항목 오차 0, 이후 팀 설정서 기준 1020×1020 양면 5단·Geek+ P500R로 변경, 28항목 오차 0) | `P09_Rack`, `SM_GtpRack.fbx`, `RackSpec.cs`, `RackChecker.cs`, `Models/gtp_rack.blend` | - |
| P10 | ✅ 1~4단계 완료 (U자형 그레이박스·라벨·흐름선, 선반 클릭·AGV 호출, mock 40 SKU 진열 결과, 컨베이어 → 로봇팔 → 롤테이너 적재) | `P10_Demo`, `CenterGraybox.cs`, `StorageController.cs`, `StorageGrid.cs`, `StoragePanel.cs`, `ShelfContents.cs`, `Editor/MockSlottingGenerator.cs`, `RobotArm.cs`, `ArmBoxPlacer.cs` | https://fl4tina.github.io/SHI_proj3-demo/p10/ |

### 한글 글꼴 (2026-12-07)

- WebGL에서 IMGUI 패널 한글이 안 보이던 문제 → Pretendard(SIL OFL 1.1) 추가. `Resources/Fonts/Pretendard-Regular.otf`를 `UiFont.Apply()`가 불러와 `GUI.skin.font`에 지정. 모든 `OnGUI` 첫 줄에서 호출 (ArmController, LoadingPlayer, PhysicsStackRunner, ViewpointMenu)
- 다른 굵기는 `_Project/Art/Fonts` (Resources 밖이라 쓰기 전엔 빌드에 안 들어감). 새 OnGUI를 만들면 첫 줄에 `UiFont.Apply();`

### P7 메모 (2026-12-07)

- `Metrics` 추가 (물리 없이 계획만으로): `FindSupports`(받침 관계, 높이 ±0.5 cm), `SupportRatios`, `FindUnsupported`(지지율 < 50 % 또는 무게중심이 받침면 밖), `FindHeavyOnLight`, `FindLoadedFragile`. 한도는 `// TODO(팀 확정)` 상수
- `StackChecker`(순수): 계획 자세 vs 물리 후 자세 → 2 cm 넘게 밀리거나 5° 넘게 기울면 붕괴
- `PhysicsStackRunner`(`_Practice`): order대로 0.2 cm 위에서 놓기 → 2 s + 잠들 때까지 대기 → 판정 → 멈춘 상자 kinematic. 바닥·좌·우·뒤 콜라이더 자동 생성(앞 −z 열림). 오른쪽 위 버튼으로 RC-01 / RC-99 / RC-98 전환
- `MockDataSource.GetLoadingPlan(id)`: RC-01 → `loading.json`, 그 밖 → `loading_{id}.json`. 테스트 계획 RC-99(받침 부족), RC-98(무게 위반)
- `Units.MToCm` 추가, `LoadingPlayer.FitToUnitBox` public으로
- 결과: RC-01 붕괴 0/12, RC-99 붕괴 3/7(P-103, P-104, P-106 = 예측과 일치), RC-98 붕괴 0 + 무거운 것 위 1 + 파손주의 위 짐 1
- 주의: 새 스크립트가 Unity 컴파일 목록에 안 들어가는 일이 있었음 → 에디터에서 파일 이름 바꿨다 되돌리니 해결
- 시나리오 버튼 7개(RC-01, 99, 98, 97, 96, 95, 94) + 랜덤(`RandomPlanGenerator`, seed 고정·자동 반복) + 속도 + 예측 vs 물리 누적 통계. `Metrics.FindAtRisk`(연쇄 포함 예측) 추가. 상세는 practice-log P7

### P6 메모 (2026-12-04)

- `TwoLinkIK`(순수 static, `_Project/Scripts/Simulation`): yaw + 코사인 법칙 어깨/팔꿈치(elbow-up 고정) + 손목으로 툴 수직. `ForwardTip`(FK), `ToLocalRotations`(Unity 부호 변환 한 곳), `FloorReach`
- `ArmController`(`_Practice`): 바닥 클릭 → `LoadingPlayer.DropPath` 경로(들기 → 수평 → 수직 하강)로 명령점을 직선 이동, 매 프레임 IK. yaw만 속도 제한. F = 마우스 따라가기. 컴포넌트 메뉴 `Build Cube Arm`으로 큐브 팔 재생성
- 기본 치수 어깨 높이 1.2, L1 1.8, L2 1.6, 툴 0.4 → 바닥 도달 반경 3.30 m (P11 롤테이너 먼 모서리 ≈3.2 m 커버)
- 다음: P10에서 `MoveTipTo` + 상자를 `Tip` 자식으로 붙여 집어서 놓기

### P5 메모 (2026-12-04)
- `Metrics.FindOverlaps / FindOutOfBounds / FillRatio` (cm, 허용 오차 0.01 cm). 샘플: 겹침 0, 삐져나옴 0, 적재율 45.55 %
- `LoadingPlayer`: order 순서로 [등장 → 목표 위 → 수직 하강]. 경로는 `DropPath()` 순수 함수 → **P6에서 로봇팔 끝이 이 웨이포인트를 따라가게 할 것**
- 모델: `SM_Parcel`(1 m, 중심 pivot, `T_Parcel` 아틀라스), `SM_RollContainer`(내부 100×160×80, 바닥판 윗면 0.15 m, 앞 = Unity −z 개방). 프리팹 `Prefabs/Parcels/Parcel`, `Prefabs/Props/RollContainer`(Container 자식 포함). Blender 원본은 `Models/agv_shelf.blend`의 `P5_Props` 컬렉션
- P11 롤테이너도 `LoadingPlayer`로 교체 (등장 지점 = 로봇 베이스 위)
- 남은 확인: `rot_deg = 90` 상자 (샘플에 없음)
| (추가) P11 AGV 선반 운반 | ✅ 에디터 + WebGL 확인 | `P11_AgvShelf`, `AgvShelfCarrier.cs` | [p11](https://fl4tina.github.io/SHI_proj3-demo/p11/) |

### P11 AGV 선반 운반 (2026-12-04, 과제 목록 밖 추가 작업)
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

---

## 지금 하던 것: P4 (이어서 할 일)

### 작성된 코드 (2026-12-04, 커밋 fdd77dd WIP. **Unity에서 컴파일·실행 미확인**)
| 파일 | 내용 |
|---|---|
| `_Project/Scripts/Core/Units.cs` | `MetersPerCm`, `CmToM(float/Vector3)`, `ToVector3(float[])` |
| `_Project/Scripts/Core/Dto/LoadingPlanDto.cs` | `LoadingPlanDto`, `PlacementDto` |
| `_Project/Scripts/Core/Dto/ItemDto.cs`, `SlottingDto.cs`, `PackingDto.cs` | JSON 4종 DTO (snake_case 필드 = JSON 키) |
| `_Project/Scripts/Core/JsonUtil.cs` | `FromJsonArray<T>` — 최상위 배열 JSON을 `{"items":[...]}`로 감싸 읽기 |
| `_Project/Scripts/Core/BoxGeometry.cs` | `SizeCm(dims, rot)`: rot0 → (L,S,M), rot90 → (M,S,L) / `CenterCm(min, size)` |
| `_Project/Scripts/Data/IDataSource.cs` | CLAUDE.md 정의 그대로 |
| `_Project/Scripts/Data/MockDataSource.cs` | `UnityWebRequest` + `await SendWebRequest()`. 에디터 경로는 `file:///`로 변환, 경로는 `/`로만 연결 |
| `_Practice/Scripts/LoadingPlanView.cs` | `async void Start` → `GetLoadingPlan` → order순 `SpawnBox`. 크라프트/파손 색, Gizmo로 롤테이너 내부 표시 |

`_Practice/Scenes/P04_Json.unity`는 만들어져 있음 (구성은 미완).

### 남은 단계
1. **씬 구성** (`P04_Json`)
   - 빈 오브젝트 `Container` (0,0,0) ← 롤테이너 내부 원점(왼쪽 앞 바닥 모서리)
   - 빈 오브젝트 `PlanView` + `LoadingPlanView`, Container 칸 연결
   - 카메라 (0.5, 1.2, -1.5) 근처 또는 OrbitCamera(Target (0.5, 0.4, 0.4))
2. **에디터 확인**
   - Console: `[P4] RC-01: placements 12개`
   - 2×2×3층, 겹침 없음, 맨 위 P-011/P-012 빨강·조금 작음
   - `P-001`: localPosition (0.25, 0.15, 0.2), localScale (0.5, 0.3, 0.4)
   - 노란 Gizmo 상자(100×160×80 cm) 안에 전부 들어감
3. **WebGL 확인** (Development 프로필, Scene List 0번 = P04_Json) ← 완료 기준
4. practice-log에 P4 기록 → CLAUDE.md P4 체크 → 커밋/push
5. (선택) Release 빌드 → 데모 저장소 `p04/`

### 예상 함정
- `await request.SendWebRequest()`가 컴파일 안 되면: Unity 6의 AsyncOperation awaiter 문제 → 코루틴/TaskCompletionSource로 감싸기
- DTO 값이 전부 0/null → 필드 이름 오타 또는 `[Serializable]` 누락
- 에디터에서만 되고 WebGL에서 안 됨 → URL 경로 문제(`\` 섞임)

---

## 다음 세션 목표: Blender MCP + Unity MCP 연결

- Blender MCP: **설정 완료** (2026-12-04). Blender 5.3 `D:\proj3\tools\blender\blender.exe`, 애드온 "MCP for Blender" v2.1 설치·연결(포트 9876), 저장소 루트 `.mcp.json` = `uvx mcp-for-blender`. 새 세션에서 MCP 승인 필요. 작업 전 Blender에서 N → BlenderMCP 탭 → Connect
- Unity MCP: **패키지·설정 추가** (2026-12-04). CoplayDev "MCP for Unity" `com.coplaydev.unity-mcp` v10.3.0을 `Packages/manifest.json`에 git URL(`#v10.3.0` 고정)로 추가. `.mcp.json`의 `unityMCP` = HTTP `http://localhost:8080/mcp`. Unity에서 Window → MCP for Unity → 서버 시작(전송 방식 HTTP)해야 연결됨. 상태 "Connected" 확인. 클라이언트 자동 설정(Configure)은 저장소 `.mcp.json`이 있으니 안 눌러도 됨
- 필요한 것: Blender 설치, `uv` 설치, Blender 쪽 blender-mcp 애드온, Unity 쪽 MCP 패키지, Unity glTFast(GLB 임포트)
- **CLAUDE.md 규칙: MCP로 장면·에셋을 크게 바꾸기 전에 git 커밋** → P4 코드는 fdd77dd로 커밋·push 완료
- Blender는 원래 P9(랙 모델링)부터 쓰는 계획. 상자는 Blender에서 1×1×1 m 하나만 만들고 Unity에서 `dims_cm`으로 스케일
- Blender MCP로 에셋을 만들면 `docs/asset-log.jsonl`에 한 줄씩 기록

---

## 환경 메모

- Unity 6000.6.11f1 (URP), 설치 `D:\proj3\tools\Unity\6000.6.11f1`, 모듈 WebGL + Windows
- 프로젝트 `Unity/SHI_Proj3/`. **Hub 목록에서 사라지면** Add project from disk로 이 폴더 다시 추가
  - 대안 바로가기: `"D:\proj3\tools\Unity\6000.6.11f1\Editor\Unity.exe" -projectPath "D:\git\SHI_proj3\Unity\SHI_Proj3"`
- 이 PC는 **UAC 꺼짐** → Unity 시작 시 관리자 권한 경고는 매번 "Ignore Warning" (해결 불가, IT 문의 사항)
- 입력: **새 Input System 전용** (`Keyboard.current`, `Mouse.current`). `Input.GetAxis` 금지
- WebGL IMGUI(OnGUI)에 한글 폰트 없음 → 버튼 라벨 영어. 한글 UI는 P8에서 폰트 에셋으로
- Build Profiles: `Web - Desktop - Development`(연습용, 압축 무시), `Web1`(=Release, Brotli + Decompression Fallback, Pages용)
- 빌드 출력: `D:\git\SHI_proj3\Unity\Build\<이름>` (`.gitignore` 제외)
- 로컬 서버: 빌드 폴더에서 `python -m http.server 8000`

## Git / 배포

- 본 저장소 `FL4TINA/SHI_proj3` (비공개), 작업 브랜치 **`setup/unity-project`** (main에 아직 머지 안 함, PR 미생성)
- `gh` CLI 로그인 완료 (FL4TINA)
- 데모 저장소 `FL4TINA/SHI_proj3-demo` (공개, 로컬 `D:\git\SHI_proj3-demo`) → https://fl4tina.github.io/SHI_proj3-demo/
  - 과제별 폴더(`p02/`, `p03/`)에 Release 빌드 통째로 복사 + 루트 `index.html`에 링크 추가 → 커밋/push → 1~2분 뒤 반영

## 작업 방식 (사용자 선호)

- 처음엔 "직접 짜고 리뷰" 방식이었으나, **P3부터는 "코드를 짜 주고 기능별로 설명"을 선호** (시간 절약)
- 설명은 한국어, 기능별로 왜 그렇게 했는지 + 완료까지 확인 체크리스트
- 빌드는 사용자가 Unity에서 직접 (에디터가 프로젝트를 열고 있어 명령줄 빌드 불가), 업로드·Pages는 Claude
