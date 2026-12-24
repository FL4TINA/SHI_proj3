# 0단계 연습 기록

과제 하나가 끝날 때마다 아래 형식으로 추가한다.

```
## P? 과제 이름 (YYYY-MM-DD)
- 배운 것:
- 막힌 것:
- 해결 방법:
```

---

## 환경
- Unity 6000.6.11f1 (URP, Universal 3D 템플릿), 설치 경로 `D:\proj3\tools\Unity\6000.6.11f1`
- 빌드 모듈: WebGL, Windows Standalone
- 프로젝트 경로: `Unity/SHI_Proj3/`
- 이 PC는 UAC가 꺼져 있어 Unity가 관리자 권한으로 실행됨 → 시작 시 경고는 "Ignore Warning"

---

## P1 WebGL 빌드 확인 (2026-12-03)

씬 `_Practice/Scenes/P01_WebGL`, 스크립트 `_Practice/Scripts/Spinner.cs` (Y축 회전, `degreesPerSecond * Time.deltaTime`)

### 빌드 방법 (Unity 6)
- File → Build Profiles → Web 프로필 (Desktop - Development / Desktop - Release)
- 빌드 출력: `Unity/Build/<이름>/` (`.gitignore`로 제외)
- **Scene List의 0번 씬이 시작 씬.** 처음엔 SampleScene이 0번이라 큐브가 안 보였음

### 로컬 서버
```powershell
cd D:\git\SHI_proj3\Unity\Build\<빌드폴더>   # index.html 있는 폴더
python -m http.server 8000                   # http://localhost:8000, 끄기 Ctrl+C
```
- `index.html` 더블클릭(file://)으로는 안 열림
- 새 빌드 확인 시 `Ctrl+Shift+R`로 캐시 무시

### 압축 실험 결과 (Python http.server)
| 빌드 | Compression | Decompression Fallback | 파일 | 총 크기 | 결과 |
|---|---|---|---|---|---|
| Development | (무시됨) | - | `.wasm`, `.data` | 57.6 MB | ✅ 동작 |
| Release | Brotli | 끔 | `.wasm.br` 등 | 약 10 MB | ❌ `Unable to parse Build/....framework.js.br` |
| Release | Brotli | 켬 | `.wasm.unityweb` 등, loader.js 28 KB → 119 KB | 약 10 MB | ✅ 동작 |

- Gzip은 미실험 (Brotli와 같은 원리, 헤더가 `Content-Encoding: gzip`)

### 배운 것
- **Development 빌드는 Compression Format 설정을 무시**한다 (Unity 의도된 동작). 압축 실험은 Release 빌드로
- **Build Profile의 Player Settings가 프로젝트 공통 Player Settings보다 우선**한다. 상단 "Player Settings" 버튼으로 바꾸면 프로필 값에 가려져 적용 안 됨 → 프로필 화면 안의 Player Settings 항목에서 바꾸고 File → Save Project
- Brotli로 전송량 약 1/6 (wasm 47.9 MB → 7.3 MB)
- `.br` 파일은 서버가 `Content-Encoding: br` 헤더를 붙여야 브라우저가 풀어 준다. Python http.server는 안 붙임. Brotli 자동 해제는 HTTPS에서만 지원하는 브라우저가 많음
- Decompression Fallback을 켜면 loader.js에 압축 해제 코드가 들어가 헤더 없이도 동작. 대신 로딩 시 JS로 풀어서 느려짐

### 배포 기준 (팀 서버)
- 서버에서 `.br`에 `Content-Encoding: br` + 올바른 `Content-Type`(wasm은 `application/wasm`)을 설정할 수 있으면 → Brotli, Fallback 끔
- 헤더 설정이 어렵거나 HTTP라면 → Brotli + Decompression Fallback 켬
- 개발 중 확인은 Development 빌드 + Python 서버로 충분

### 막힌 것 → 해결
- 큐브 안 보임 → Scene List 0번이 SampleScene → P01_WebGL을 맨 위로
- Brotli로 바꿨는데 `.br`이 안 생김 → ① 프로필 설정이 공통 설정을 덮어씀 ② Development 빌드라 압축 무시 → Release 빌드로 해결

---

## P2 1인칭 컨트롤러 (2026-12-03)

씬 `_Practice/Scenes/P02_FPS`, 스크립트 `_Practice/Scripts/FirstPersonController.cs`

### 구성
```
Player (CharacterController: Height 1.8, Radius 0.3, Center y 0.9) + FirstPersonController
 └─ CameraPivot (로컬 y 1.65)   ← pitch는 여기만 회전
      └─ Main Camera (로컬 0)
```

### 배운 것
- 이 프로젝트는 **새 Input System 전용**(`activeInputHandler: 1`). `Input.GetAxis` 대신 `Keyboard.current`, `Mouse.current` 사용
- yaw는 몸체, pitch는 카메라만 → 위를 봐도 이동은 수평
- 마우스 `delta`는 이미 프레임당 이동량이라 `Time.deltaTime`을 곱하지 않음
- 대각선 이동은 `Vector3.ClampMagnitude(move, 1)`로 속도 보정
- 바닥에 있을 때 `verticalVelocity = -2`로 눌러 붙여야 `isGrounded`가 안정적
- 커서가 잠겨 있을 때만 시선 회전 (나중에 UI 클릭과 충돌 방지)

### 막힌 것 → 해결
- "바닥을 뚫는" 화면 → 실제로는 떨어진 게 아니라 **CameraPivot이 로컬 (0,0,0)**이라 카메라가 바닥면 높이에 있었음 → y 1.65로 수정
- P1 씬에 P2 오브젝트를 넣고 저장해 버림 → Save As로 P02 씬 분리, P01은 `git checkout`으로 복구

### 팀 공유
- 공개 저장소 `FL4TINA/SHI_proj3-demo` + GitHub Pages: https://fl4tina.github.io/SHI_proj3-demo/p02/
- 빌드: Release, Brotli + Decompression Fallback 켬 (Pages는 `Content-Encoding` 헤더를 안 붙임)
- 본 저장소는 비공개라 Pages 불가(유료 플랜 필요) → 빌드만 별도 공개 저장소에

### 남은 것
- 바닥 Plane이 y=1에 있음 → 1단계 장면에서는 바닥 y=0 기준으로

---

## P3 오빗 카메라 (2026-12-04)

씬 `_Practice/Scenes/P03_Orbit`, 스크립트 `_Practice/Scripts/OrbitCamera.cs`, `CameraModeSwitcher.cs`, `ViewpointMenu.cs`
데모: https://fl4tina.github.io/SHI_proj3-demo/p03/

### 구성
```
Main Camera   + OrbitCamera          (Target (0,0,-6))
CameraRig     + CameraModeSwitcher   (Camera, Orbit, FirstPerson=Player, CameraPivot)
              + ViewpointMenu        (Overview / 1 Inbound / 4 Packing / 6 Robot Cell 버튼)
```

### 배운 것
- 오빗 카메라 상태는 **target, yaw, pitch, distance 4개**만 저장. 위치 = `target − Euler(pitch, yaw) × forward × distance`
- 역계산: 바라보는 방향 dir → `pitch = asin(-dir.y)`, `yaw = atan2(dir.x, dir.z)`
- pan은 카메라 right/forward를 `ProjectOnPlane`으로 바닥면에 붙여야 target이 땅속으로 안 들어감
- 줌·pan 양은 distance에 비례시키면 자연스럽다. 휠 값은 OS/브라우저마다 크기가 달라 **부호만** 사용
- 마우스 delta엔 deltaTime을 곱하지 않고, FlyTo 시간 누적엔 곱한다
- ease in-out: `t²(3 − 2t)` (smoothstep)
- 카메라 조작은 `LateUpdate`
- 1인칭 ↔ 오빗: 카메라 하나, 조종 스크립트만 켜고 끔. `SetParent(null, true)`로 월드 위치 유지
- WebGL 빌드엔 시스템 폰트가 없어 IMGUI 한글이 □로 나옴 → 버튼 라벨 영어, 한글 UI는 P8에서 폰트 에셋으로

### 막힌 것 → 해결
- 오빗 시작 시점이 너무 낮음 → 1인칭 눈높이(1.65 m)를 그대로 이어받았기 때문. 오빗 진입 시 같은 방향으로 45°, 15 m까지 떠오르게 FlyTo
- 시점 버튼 위치를 숫자로만 지정 → Look At Target 오브젝트만 넣으면 Auto Pitch/Yaw/Distance로 위치 자동 계산 (Camera Marker로 직접 지정도 가능, Scene 뷰에서 Align With View)
- **반대편 시점으로 갈 때 시선이 순간 180° 뒤집힘** → 위치를 직선 보간 + LookAt 하면 카메라가 target 근처를 지나며 방향이 급변. **궤도 값(target, yaw, pitch, distance)을 각각 보간**하도록 변경: yaw는 `LerpAngle`(짧은 쪽), distance는 로그 보간
- Unity Hub 프로젝트 목록에서 사라짐 → Add project from disk로 `Unity/SHI_Proj3` 다시 추가 (Hub 4.0.2)

### 남은 것
- 머티리얼이 `_Practice/Assets/materials/`에 있음 → `_Practice/Materials/`로 정리 (Unity Project 창에서 이동)

---

## P4 JSON 로딩 + 상자 생성 (2026-12-07 완료)

씬 `_Practice/Scenes/P04_Json`, 스크립트 `_Practice/Scripts/LoadingPlanView.cs`
데이터 계층 `_Project/Scripts/Core/` (`Units`, `BoxGeometry`, `JsonUtil`, `Dto/*`), `_Project/Scripts/Data/` (`IDataSource`, `MockDataSource`)

### 구성
```
Container  (0,0,0)          ← 롤테이너 내부 원점 = 왼쪽 앞 바닥 모서리. 상자는 이 자식
PlanView   + LoadingPlanView (Container, Box Material = M_Kraft)
Player / CameraRig          ← P2·P3 그대로 (1인칭 ↔ 오빗)
```
흐름: `async void Start` → `IDataSource.GetLoadingPlan("RC-01")` → `order` 순으로 `SpawnBox` → cm 계산(`BoxGeometry`) → `Units.CmToM`으로 m 변환해 `localPosition`·`localScale`

### 배운 것
- **비동기는 async/await로 통일**. Unity 6은 `await request.SendWebRequest()`를 바로 쓸 수 있다 (코루틴·TaskCompletionSource 필요 없음). 다운로드 동안 프레임은 계속 돌고, 끝나면 메인 스레드에서 다음 줄부터 이어 간다
- `Task.Run`·스레드는 WebGL에서 안 된다. await는 스레드를 새로 만들지 않아서 괜찮다
- WebGL에선 `File.ReadAllText` 불가 → StreamingAssets도 웹 서버의 파일이라 `UnityWebRequest`로 내려받는다. 에디터는 디스크 경로라 `new Uri(path).AbsoluteUri`로 `file:///` URL로 바꿔 같은 코드로 처리
- URL은 `Path.Combine` 대신 `"/"`로 잇는다 (Windows `\`가 섞이면 깨짐)
- `async void`는 Unity 이벤트 함수(Start)에서만. 예외가 밖으로 안 나오므로 안에서 try/catch, await 뒤에는 `this == null`(오브젝트 파괴)부터 확인
- `JsonUtility`는 최상위 배열을 못 읽는다 → `JsonUtil.FromJsonArray`가 `{"items":[...]}`로 감싸서 읽음. DTO는 `[Serializable]` + public 필드 + JSON 키와 같은 이름(snake_case)
- 좌표 규칙은 순수 함수 `BoxGeometry` 한 곳: `pos_cm`은 최소 모서리 → 중심 = 최소 + 크기/2. `rot_deg`는 회전 대신 축 교환(0: 긴·짧은·중간, 90: 중간·짧은·긴)
- 기본 Cube는 1 m라 `localScale`에 m 크기를 그대로 넣으면 된다. `SetParent(container, false)`로 로컬 값이 그대로 들어가게
- `IDataSource` 타입으로 받고 `new MockDataSource()`만 바꾸면 나중에 `ApiDataSource`로 교체

### 막힌 것 → 해결
- WebGL에서 상자가 분홍색 → `CreatePrimitive` 기본 머티리얼의 셰이더가 빌드에서 빠짐. 에셋 머티리얼(`M_Kraft`)을 지정하고 색은 `material.color`로 (상자별 복사본)
- 도메인 리로드 뒤 Gizmo가 빈 계획을 그림 → Unity가 private 필드도 직렬화해 빈 DTO를 복원. `[System.NonSerialized]`로 막음

### 검증
- 에디터 Play: `[P4] RC-01: placements 12개`, 12상자 2×2×3층, 겹침 0, 롤테이너(100×160×80) 밖으로 나간 것 0, P-001 위치 (0.25, 0.15, 0.20)·크기 (0.5, 0.3, 0.4) m, 맨 위 P-011·P-012 빨강
- WebGL: P4 단독 빌드는 하지 않음. 같은 `MockDataSource`·`loading.json` 경로를 P10 웹 데모(https://fl4tina.github.io/SHI_proj3-demo/p10/)가 그대로 쓰고 있어 WebGL 동작은 거기서 확인

---

## P5. 적재 계획 재생 (2026-12-04 완료)

씬 `_Practice/Scenes/P05_Loading` (P11 롤테이너에도 적용), 스크립트 `_Practice/Scripts/LoadingPlayer.cs`, `_Project/Scripts/Core/Metrics.cs`
모델 `SM_Parcel`(1 m 단위 상자, 테이프·라벨 아틀라스), `SM_RollContainer`(내부 100×160×80 cm, 철망 알파 텍스처) — Blender MCP

### 구성
```
RollContainer_RC-01   (바닥 중심)
  SM_RollContainer    (모델, 바닥판 윗면 0.15 m)
  Container           (-0.5, 0.15, -0.4) ← 내부 원점: 왼쪽 앞 바닥 모서리
  LoadingPlayer       (Container, Box Prefab = Parcel, Spawn Local)
```

### 배운 것
- 겹침 검사 = 축 정렬 직육면체(AABB) 두 개가 **x·y·z 세 축 모두에서** 구간이 겹치는지. 한 축이라도 떨어져 있으면 안 겹침
- 면이 딱 맞닿은 상자(x 0~50 / 50~100)를 겹침으로 잡지 않도록 **허용 오차 0.01 cm**
- 지표는 JSON 단위(cm) 그대로 계산 → m 변환 오차가 안 섞이고, 순수 C#이라 씬 없이 검사 가능
- 샘플 적재율 583,000 / 1,280,000 = **45.55 %**
- 내려놓기 경로를 [등장 → 목표 위 → 목표] 웨이포인트로 분리(`DropPath`, 순수 함수) → P6 로봇팔 끝이 같은 점을 따라가게 할 예정
- 데이터 읽기는 async/await, 재생은 코루틴 (일시정지·처음부터를 StopCoroutine 한 줄로)
- 1 m 단위 상자를 `localScale = 치수(m)`로 늘리면 테이프·라벨도 비율대로 따라 늘어남 (테이프를 긴 변 방향으로 두어 어색하지 않게)

### 막힌 것 → 해결
- WebGL에서 상자가 분홍색 → `CreatePrimitive` 기본 머티리얼의 셰이더가 빌드에서 빠짐. 에셋 머티리얼(`M_Kraft`)을 지정해서 해결
- 도메인 리로드 후 Gizmo 예외 → Unity가 private 필드(`plan`)를 빈 DTO로 복원. `[NonSerialized]`
- 철망이 멀리서 점선처럼 보임 → 밉맵에서 알파가 얇아짐. 텍스처 `Mip Maps Preserve Coverage` 켜기

### 검증
- 샘플: 12/12 계획 위치와 오차 0, 겹침 0, 삐져나옴 0, 적재율 45.55 %
- 일부러 틀린 계획(P-002를 1 cm 겹침, P-012를 천장 위로) → `P-001–P-002` 겹침, `P-012` 롤테이너 밖 검출
- 남은 것: 샘플에 `rot_deg = 90` 상자가 없음 → 90도 경로는 테스트 JSON으로 따로 확인 필요

## P6. 2마디 팔 IK (2026-12-04 완료)

씬 `_Practice/Scenes/P06_IK`, 스크립트 `_Project/Scripts/Simulation/TwoLinkIK.cs`(순수 계산), `_Practice/Scripts/ArmController.cs`(입력·이동·표시)

### 구성
```
RobotArm (ArmController)
  Base                받침대 (회전 안 함)
  Turret (yaw)
    Shoulder (pitch, 높이 1.2)  ─ UpperArm 1.8
      Elbow (pitch)             ─ Forearm 1.6
        Wrist (pitch)           ─ Tool 0.4
          Tip                   ← 툴 끝 (흡착컵 바닥)
```
관절 오브젝트 원점 = 회전축, 큐브는 자식으로 길이 절반만큼 +Z로 밀어 둠

### 배운 것
- yaw = atan2(x, z)로 목표를 향하면 나머지는 수직 평면 2D 문제 (r, h)
- 툴이 수직이므로 팔이 닿을 곳은 **손목점 = 목표 + 위 × 툴 길이**
- 코사인 법칙: cos q2 = (d² − L1² − L2²) / (2·L1·L2), 어깨 q1 = atan2(h, r) + atan2(L2 sin q2, L1 + L2 cos q2) (elbow-up)
- 손목 = −90° − (q1 − q2) → 어떤 자세에서도 툴이 바닥을 봄
- 관절 각을 직접 보간하지 않고 **명령점을 직선 이동 + 매 프레임 IK** → 툴 끝이 직선으로 움직임 (수직 하강 가능)
- Unity X축 + 회전은 +Z를 아래로 숙인다 → "위로 +" 각도와 부호 반대. 변환은 `ToLocalRotations` 한 곳에서

### 막힌 것 → 해결
- 도달 불가 지점 → d를 [|L1−L2|, L1+L2]로 클램프, acos 입력도 [−1, 1]로 클램프 (NaN 방지)
- 베이스 바로 위(r≈0)에서 yaw가 정해지지 않음 → 이전 yaw 유지, yaw는 `MoveTowardsAngle`로 속도 제한
- 오빗 카메라 좌클릭 드래그와 바닥 클릭 충돌 → 누른 곳과 뗀 곳이 6 px 이내일 때만 클릭
- Unity가 백그라운드면 Play 프레임이 안 돎 → 검증은 Update를 직접 호출해서 확인

### 검증
- 무작위 목표 20,000개: 도달 가능 6,597개 FK 오차 최대 1.3 µm, NaN 0, 툴 각 −90° 오차 0
- 클릭 경로: 목표 4곳 모두 도착 오차 0, 이동 중 툴 끝 높이 0~1.0 m(들어 올림), 툴 방향 (0, −1, 0)
- 도달 불가(6, 0, 0) → 최대로 뻗어 (3.37, 0.35, 0), 마커 빨강 + "클램프" 표시

## P7. 물리 쌓기 + 붕괴·무게 판정 (2026-12-07 완료)

씬 `_Practice/Scenes/P07_Physics` (P05 복사, LoadingPlayer → StackRunner), 스크립트 `_Project/Scripts/Simulation/StackChecker.cs`, `_Practice/Scripts/PhysicsStackRunner.cs`, `Metrics.cs`에 지지·무게 검사 추가
테스트 계획 `StreamingAssets/mock/loading_RC-99.json`(받침 부족), `loading_RC-98.json`(무게 위반)

### 판정 두 가지
| | 방법 | 쓰는 곳 |
|---|---|---|
| 예측 (`Metrics.FindUnsupported`) | 계획 좌표만으로 지지율·무게중심 계산. 항상 같은 결과 | 게임 채점, 대시보드 경고 |
| 결과 (`StackChecker`) | 실제 물리를 돌린 뒤 계획 자세와 비교 (2 cm / 5°) | 무너지는 장면 보여 주기, 예측 검증 |

무게 규칙 (`Metrics.FindHeavyOnLight`, `FindLoadedFragile`): 물리 상자는 찌그러지지 않는 강체라 무게로 망가지는 건 물리로 못 잡는다 → 받침 관계 + 규칙으로 판정

### 배운 것
- 받침 관계 = 위 상자 밑면 높이 == 아래 상자 윗면 높이(±0.5 cm) && 위에서 본 사각형이 겹침
- 무게중심이 받침면 밖이면 넘어진다. 받침면은 맞닿은 사각형들을 감싸는 사각형으로 근사 (실제보다 약간 관대)
- 기울기는 상자 "위쪽" 벡터끼리의 각 → 제자리 회전(yaw)은 붕괴로 안 셈
- Rigidbody 세팅: 질량 = weight_kg, Contact Offset 0.002 m(기본 1 cm면 떠 보임), Solver Iterations 12, 마찰 0.6·탄성 0, 0.2 cm 위에서 놓기
- 멈춘 상자 `isKinematic = true` → 물리 계산에서 빠짐 (WebGL 프레임)

### 막힌 것 → 해결
- 처음 RC-99에서 P-106(작은 상자 위 큰 상자)이 안 넘어짐 → 폭 50 cm가 P-101 옆면과 오른쪽 벽 사이에 꼭 끼어 마찰로 버팀. 예측(기하)은 옆면 마찰을 모른다는 좋은 예. 테스트 데이터는 폭 40 cm로 바꿔 틈을 줌
- 계획을 연달아 바꾸면 바닥 상자가 튕김 → `Destroy`는 프레임 끝에 지워져서, 같은 자리의 옛 상자(kinematic)가 새 상자를 밀어냄. `SetActive(false)` 먼저
- 새 스크립트가 컴파일 목록(`Assembly-CSharp.rsp`)에 안 들어감 → 에디터에서 파일 이름을 바꿨다 되돌려 재등록
- Unity가 백그라운드면 Play 프레임이 멈춤 → `EditorApplication.isPaused = true` + `EditorApplication.Step()`으로 프레임을 직접 넘겨 검증

### 검증
- RC-01 샘플: 붕괴 0/12, 최대 밀림 0.06 cm, 12개 모두 얼림
- RC-99: 붕괴 P-103(2 cm, 8°), P-104(60 cm 낙하), P-106(3 cm, 23°) = 예측 3개와 일치, 나머지 4개 최대 밀림 0.02 cm
- RC-98: 붕괴 0, 무거운 것 위 P-202(9 kg) → P-201(1 kg), 파손주의 위 짐 P-204 → P-203
- 계획 연달아 전환(RC-99 → RC-99 → RC-01)해도 결과 같음

### 시나리오 버튼 추가 (2026-12-07)
오른쪽 위 패널에서 바로 바꿔 볼 수 있다. 계획 JSON은 `StreamingAssets/mock/loading_{id}.json`

| 버튼 | id | 보는 것 | 결과 |
|---|---|---|---|
| 샘플 | RC-01 | 정상 12상자 | 붕괴 0 |
| 받침 부족 | RC-99 | 33 % 걸침 · 공중 · 작은 상자 위 큰 상자 | 3개 붕괴 = 예측 |
| 무게 위반 | RC-98 | 무거운 것 위, 파손주의 위 짐 | 붕괴 0, 노랑 표시 |
| 걸침 한계 | RC-97 | 30 / 45 / 55 % 내밈 | 55 %만 넘어짐 (45 %는 무게중심이 받침 안) |
| 다리·연쇄 | RC-96 | 틈 건너는 다리 + 아래가 무너지면 위도 | 다리 안정, P-405·P-406 붕괴. 직접 예측은 P-405만, 연쇄 포함 예측이 둘 다 |
| 90°·앞쪽 | RC-95 | `rot_deg` 90 + 앞으로 삐져나옴 | 90° 상자 크기·위치 정확, P-505 롤테이너 밖 → 앞으로 떨어짐 |
| 겹침 | RC-94 | 10 cm 겹친 잘못된 계획 | 겹침 경고, 물리가 P-602를 9.8 cm 밀어냄 (예측은 못 봄) |
| 새 랜덤 / 다시 / 자동 반복 | RND-seed | `RandomPlanGenerator` 무작위 10~14상자 | 예측 vs 물리 누적 통계 |

- 속도 x0.25 / x1 / x3 (`Time.timeScale`), 통계 초기화
- `Metrics.FindAtRisk`: 받침 부족 상자 + 그 위에 얹힌 상자들(연쇄). 비교 기준은 이것
- 비교: 맞춤(둘 다 붕괴) · 놓침(물리만 붕괴) · 헛경보(예측만). 랜덤 6회 74상자 → 맞춤 45, 놓침 10, 헛경보 0. 놓침은 대부분 옆 상자가 쓰러지며 친 경우 (받침 관계가 아니라 예측 밖)
- 랜덤 생성: 완전 무작위로만 놓으면 거의 다 무너짐 → 85 % 확률로 기존 상자 위에 최대 20 % 걸치게. 실패한 "맞춰 쌓기"를 바로 버리면 완전 무작위만 살아남아 비율이 무너지므로 목표 상자를 10번까지 바꿔 본다. 결과: 예측 불안정 약 26 %
- 시나리오 목록은 `static readonly`. `[SerializeField]` 배열로 두면 씬에 저장된 옛 설명 문구가 남아 코드 수정이 안 보인다

---

## P8 대시보드 UI (2026-12-07)

UI Toolkit(UXML + USS)로 만든 정식 대시보드. 씬 `P08_UI` = P11 장면 복사 + 대시보드 (IMGUI 시점 메뉴·적재 패널은 끔)

### 구성
| 파일 | 역할 |
|---|---|
| `Art/UI/Dashboard.uxml` | 구조: 위 제목+카드 / 왼쪽 단계 패널 / 오른쪽 미니맵·조작 / 1인칭 안내 |
| `Art/UI/Dashboard.uss` | 스타일. 잉크·크라프트·안전 노랑·파손 빨강. `.narrow`면 좁은 화면 배치 |
| `Art/UI/DashboardPanel.asset` | PanelSettings: Scale With Screen Size 1280×720, match 0.5 |
| `Art/UI/DashboardTheme.tss` | 기본 런타임 테마 (`unity-theme://default`). 없으면 버튼 기본 모양이 안 나온다 |
| `Scripts/Core/CenterLayout.cs` | CLAUDE.md 레이아웃 표를 코드로: 구역 7개, 단계 7개(설명·입출력·카메라 시점), 근접 판정 |
| `Scripts/UI/DashboardModel.cs` | 순수 C#. JSON 3종 로드 + 카드 5개·단계 데이터 줄 문장 생성 (계산은 Metrics) |
| `Scripts/UI/MinimapElement.cs` | Painter2D로 평면도 직접 그리기 (구역·메인 라인·단계 점·AGV·보는 방향) |
| `Scripts/UI/Dashboard.cs` | 얇은 MonoBehaviour: 요소 찾기, 버튼 연결, 0.25 s마다 갱신 |
| `Scripts/Core/Metrics.cs` | 추가: `ShelfCellUtilization`, `AveragePackingFill`, `CountOverPacked`, `CountLowConfidence` |

### 지표 카드 (mock 기준 값)
- 입고 검수 3건, 확신도 경고 1건 (0.55 항목 → 노랑)
- 선반 칸 사용률 14.6 % = 물품 부피 합 / 칸 부피 합 (칸별 비율 평균이 아니라 부피 가중)
- 상자 채움률 평균 52 %, 과대포장 1건 (채움 < 50 %, `OverPackFillThreshold` TODO 팀 확정)
- 롤테이너 적재율: 상자가 하나 놓일 때마다 0 → 45.5 % (`LoadingPlayer.Placed` 이벤트)
- 배치 실패: 겹침 + 롤테이너 밖 (있으면 빨강)

### 배운 것
- UI Toolkit = 웹(HTML/CSS)과 같은 구조. UXML은 뼈대, USS는 flex 레이아웃·색, C#은 `Q("이름")`으로 찾아 값만 넣는다
- USS에는 `@media`가 없다 → 루트 폭을 `GeometryChangedEvent`로 보고 `.narrow` 클래스를 붙였다 떼서 배치를 바꾼다
- 빈 틀(`picking-mode="Ignore"`)은 클릭을 3D로 흘려보내고, 패널만 클릭을 받는다. 씬에 EventSystem이 있으면 UI Toolkit 패널도 `IsPointerOverGameObject()`에 잡혀서 패널 위 드래그는 카메라가 안 돈다 (OrbitCamera, FirstPersonController 둘 다 확인)
- 한글: 루트에 `style.unityFontDefinition = FontDefinition.FromFont(Pretendard)` 한 번 → 자식이 물려받음
- 미니맵은 렌더 텍스처 대신 2D로 직접 그림 → WebGL에서 카메라 하나를 덜 그린다. 글자는 Painter2D로 못 그려서 Label을 얹음
- 1인칭으로 작업장 4 m 안에 들어가면 그 단계가 자동 선택 (CLAUDE.md 규칙). 탭·미니맵 점을 누르면 그 단계 시점으로 FlyTo

### 검증 (WebGL 로컬)
- 1280×720: 위 카드 5개 한 줄, 왼쪽 아래 단계 패널, 오른쪽 아래 미니맵·버튼. 한글 정상
- 480×760: 카드 3+2 줄바꿈, 버튼 줄이 카드 아래, 단계 패널 맨 아래, 미니맵 숨김
- 함정: 스크립트로 PanelSettings 에셋을 만든 직후 UIDocument에 넣었더니 씬 저장 후 참조가 비어 있었음 → 빌드에서 UI가 통째로 안 보임 (오류 메시지도 없음). 에셋 저장 후 `LoadAssetAtPath`로 다시 불러 연결
- 웹 데모에는 올리지 않음 (사용자 결정)

---

## P9 Blender MCP → Unity 한 바퀴: GTP 랙 (2026-12-07)

규격은 CLAUDE.md 원안(칸 4×3, 50×40×30 cm) 대신 **아티팩트 선반**으로 변경 (사용자 결정): 유효 폭 120 × 깊이 60 cm, 3단, 단 유효 높이 50 cm, 낙하 방지 턱 4 cm

### 만든 것
| 파일 | 내용 |
|---|---|
| `Models/gtp_rack.blend` | bpy 코드로 치수 지정 모델링. 기둥 4 cm 각재, 선반판 2 cm, 맨 아래 밑면 33 cm(Kiva 선반과 같은 AGV 리프트 높이) |
| `Art/Models/SM_GtpRack.fbx` | 기둥 4 + 선반판 4 + 턱 12 + 소켓 3 (`Socket_L1~3` = 단 유효 공간의 왼쪽 앞 바닥 모서리). 삼각형 240 |
| `Scripts/Core/RackSpec.cs` | 규격 한 곳 (cm). 단 바닥 높이, 전체 높이, 단 원점, 유효 부피 계산. `RackSpec.Artifact` (TODO 팀 확정) |
| `Scripts/Simulation/RackChecker.cs` | 임포트한 모델의 메시 경계를 재서 규격과 비교 (허용 0.1 cm) |
| `_Practice/Scripts/RackInspector.cs`, `P09_Rack` | 검사 결과 패널 + 단마다 유효 공간을 반투명 상자로 표시 |

바깥 128 × 68 cm, 높이 191 cm. 단 바닥 높이 35 / 87 / 139 cm

### 검증
- 16항목(유효 폭·깊이, 턱 침범, 단별 바닥·유효 높이·소켓, 바깥 치수, 최저점) 모두 오차 0
- 검사기 자체 확인: 틀린 규격(폭 125, 단 높이 48)과 비교하면 11항목 불일치, 턱을 안쪽으로 1 cm 밀면 "턱 침범 1 cm"로 잡힘

### 막힌 것 / 배운 것
- **FBX 축 변환: Blender (x, y, z) → Unity (−x, z, −y).** 처음에 Blender 왼쪽 앞(−x, −y)에 둔 소켓이 Unity 오른쪽 뒤(+0.6, +0.3)에 들어감 → Blender +X/+Y 모서리로 옮김. 앞/뒤·좌/우가 들어간 이름도 Unity 기준으로 다시 붙임. 규칙은 CLAUDE.md 에셋 규칙에 기록
- 대칭인 모델은 뒤집혀도 티가 안 나서, 방향이 의미 있는 표식(소켓)을 같이 내보내야 축 문제를 잡을 수 있다
- 치수 검증을 눈으로 하지 않고 코드로: 기둥 안쪽 면·선반판 윗면/밑면을 메시 경계에서 계산
- 형식은 FBX로 통일 (지금까지 모든 에셋이 FBX, glTFast 미설치)

### 남은 문제 → 해결
- AGV(78 × 78 cm)가 이 랙 밑에 못 들어갔음 (다리 사이 깊이 60 cm) → AGV를 직사각형 78 × 50 cm로 바꿔 해결 (아래)

### AGV 직사각형 78 × 50 cm (2026-12-07)
- 이유: 정사각형 78 cm AGV가 GTP 랙 다리 사이(120 × 60 cm)의 깊이 60 cm에 안 들어감
- `Models/agv_rect.blend` (agv_shelf.blend에서 SM_AGV·SM_AGV_Lift만 복사, 원본 파일은 안 건드림) → 같은 `SM_AGV.fbx`에 덮어써서 P11 참조 유지
- 폭만 줄이는 법: X로 그냥 축소하면 테두리·범퍼·둥근 모서리가 찌그러짐 → 바깥(|x| > 29 cm) 꼭짓점은 14 cm 평행 이동, 가운데 판만 좁힘. 리프트 원판은 지름 44 → 28 cm (좁아진 윗판 안에)
- 길이 78 cm는 유지 → 기존 Kiva 선반 3종에도 그대로 들어감. P11 확인: 선반 두 개를 로봇셀까지 나르고 원래 자리(오차 0)로 반납
- `AgvSpec`(cm) + `RackSpec.AgvFits()`: 다리 사이 폭·길이 여유(한쪽 2 cm 이상), 리프트가 밑면 아래로 들어가고 올리면 닿는지
  - 1200×600: 가능, x 방향 진입, 여유 폭 5 / 길이 21 cm, 들림 7 cm
  - 1200×450: 불가 (폭 50이 45에 안 들어감) → 이 프리셋을 쓰려면 AGV 폭 40 cm 이하
  - 1000×1000: 가능
- AGV는 선반 밑에서 돌지 않는다 (들어 올린 뒤에만 회전, `AgvShelfCarrier` 기존 동작). 직사각형이라 GTP 랙에는 랙의 긴 쪽(x)으로 들어가야 함

---

## P10 아티팩트 느낌 U자형 센터 — 1·2단계 (2026-12-07)

장면 `_Practice/Scenes/P10_Demo` (P08_UI 복사 → 옛 그레이박스·선반 삭제). 계획 4단계 중 1 그레이박스·색감·라벨·흐름선, 2 선반 클릭·AGV 호출까지

### 만든 것
| 파일 | 내용 |
|---|---|
| `Scripts/Core/CenterLayout.cs` | U자형으로 다시 씀: 건물·구역 7개·도크 문·단계 7개(입고/출고 색 구분)·정차 칸·흐름선 2개·전체 보기 시점 |
| `Scripts/Core/StorageGrid.cs` | 보관 구역 420칸 계산(순수 C#): 칸 중심·드나드는 레인·선반 ID `S-001`·광선 판정·레인 경로(세로 레인 경유 ㄷ자)·스테이션까지 거리 |
| `Scripts/Simulation/CenterGraybox.cs` | 레이아웃 숫자만 보고 바닥·벽(문 자리 비움)·트럭·컨베이어·검수/출고 확인 아치·작업대·로봇셀 펜스·소팅 롤테이너·관제 화면·흐름선(LineRenderer + 꺾쇠 화살표)을 생성. 컴포넌트 메뉴 "Build Graybox" |
| `Scripts/Simulation/StorageController.cs` | 선반 420개를 GPU 인스턴싱(`Graphics.RenderMeshInstanced`, 부품 20종 × 1회)으로 그림. AGV가 맡은 선반만 진짜 GameObject로 바꿈. `Call(칸, 스테이션)` 작업 코루틴, 정차 칸 예약, "움직임"(무작위 호출), 선택 테두리 |
| `Scripts/Simulation/AgvShelfCarrier.cs` | `autoRun` 끄면 외부에서 `DriveRoute / Drive / Back / Pick / Drop` 코루틴을 불러 쓴다 |
| `Scripts/UI/StoragePanel.cs` | Dashboard에 코드로 덧붙임(P08_UI는 영향 없음): 월드 라벨(구역·단계·선택 선반), 범례, 라벨/움직임 버튼, 클릭(6 px 이하 이동)으로 선반 선택, 선반 패널(총하중/AGV 한도, 스테이션까지 거리, 단별 하중·최고 높이·바닥 점유·물품, 호출·정면/위에서 보기) |
| `Scripts/Core/Metrics.cs` | `ShelfLevels`(단별 하중·높이·바닥 점유), `ShelfTotalKg` (선반 무게 120 kg 포함) |
| `MinimapElement.cs` | 보관 블록·흐름선·AGV 여러 대·선택 선반 표시 |
| `StreamingAssets/mock/slotting.json` | 선반 값만 `S-001`, `S-002`로 (필드 이름 그대로) |
| 머티리얼·텍스처 | `M_FloorDark`, `M_StorageFloor` + `T_QrGrid`(코드로 그린 QR 칸 1 m 타일), `M_Wall`, `M_Conveyor`, 트럭 3색, `M_FlowIn/Out`(Unlit), `M_Screen` |

설정값(TODO 팀 확정): 단 허용 하중 80 kg, 선반 무게 120 kg (`RackSpec`), AGV 적재 한도 1000 kg (`AgvSpec`)

### 검증 (에디터 Play)
- 선반 호출 한 바퀴: S-300 → 가지러 감(t 407.8) → 들기(415.4) → 입고 스테이션 정차 칸 (−8, 0.07, 17.6) 도착(428.9) → 5 s 작업 → 반납 → 제자리 (2, 0, 35.7) 내려놓음(448.4). 위치 오차 0
- 두 선반을 같은 스테이션으로 부르면 뒤 AGV는 "대기 중"으로 기다렸다 들어감
- 움직임 모드에서 AGV 4대가 동시에 일함, 오류 없음
- 선반 선택 광선: 전체 보기 시점에서 S-222를 겨눈 광선 → S-222
- S-001 패널: 총하중 121.5 / 1000 kg, 3단 0.4 kg·높이 90 mm·바닥 2 %, 1단 1.1 kg·80 mm·8 %
- WebGL 빌드(로컬 `Builds/P10`, 11.3 MB): 선반 인스턴싱·라벨·흐름선 표시, 마우스로 선반 클릭 → 패널 → "피킹 스테이션 호출" → AGV 출발. 브라우저 콘솔 오류 없음

### 막힌 것 / 배운 것
- **좌우 반전**: 아티팩트(three.js) 좌표를 그대로 옮기니 앞에서 볼 때 입고가 오른쪽에 보였다. three.js는 오른손 좌표, Unity는 왼손 좌표라 −z를 바라볼 때 오른쪽이 +x ↔ −x로 다르다. x 대신 **z 부호를 뒤집어** 건물을 z 0 ~ 44로 옮김 → 프로젝트 규칙(앞 = −z, 왼쪽 = −x)과도 맞는다. 미니맵도 z가 위로 가게 바꿈
- z를 뒤집은 뒤 `깊이 = ZFront − ZBack`이 음수가 되어 BoxCollider 경고 → 뺄셈 순서를 고침. 부호를 뒤집을 땐 "크기"를 계산하는 곳을 모두 다시 봐야 한다
- `GameObject.Find("Storage")`가 그레이박스 안의 같은 이름 그룹을 잡아 컨트롤러를 거기 붙였다가, 다시 빌드할 때 AGV까지 지워짐 → 그룹 이름을 `StorageZone`으로 바꾸고 AGV는 P08_UI에서 다시 가져옴. 생성 코드의 그룹 이름은 장면 오브젝트와 겹치지 않게
- 카메라 전환기는 1인칭 눈높이에서 오빗을 시작해 도크 앞 바닥에서 시작했음 → 모든 Start가 끝난 첫 Update에서 전체 보기로 이동
- 인스턴싱: 머티리얼에 `enableInstancing` 필요. 선반 하나 = 부품 20개라 오브젝트 8천 개 대신 그리기 호출 20번

### 남은 것
- AGV끼리 충돌 회피 없음 (예약 기반 교통 관리 TODO)
- 3단계: mock 40 SKU 진열 결과로 선반 내용 채우기 / 4단계: 로봇팔 적재

## P10 3단계 — 입고 40종 진열 결과 (mock, 2026-12-07)

### 만든 것
- **mock 진열 "엔진"** `Scripts/Editor/MockSlottingGenerator.cs` (메뉴 Tools ▸ P10 ▸ Generate Mock Slotting, 빌드 제외)
  - SKU 40종(A 8 · B 12 · C 20, 이름·치수·무게는 지어낸 값, 앞 3종은 P8 mock 그대로) → `items.json`, `slotting.json`
  - 규칙: 등급 A→B→C, 선반은 가까운 스테이션까지 AGV 거리 순(등급마다 앞 등급 다음 선반부터), 5 kg 이상 1단부터 · 파손주의 3단부터
  - 결과: 낱개 666개 · 선반 17개 · 칸 86개 · 부피 활용 23.7 % · 단 한도 초과 0 · 못 넣음 0
- **규칙 상수** `Core/SlottingRules.cs`: 마진 10 %, 간격 2 cm, 상단 여유 5 cm, 적층 4층(파손 2층) — `// TODO(팀 확정)`
- **JSON 필드 추가** (이름 변경 없음): 물품 `name`, `grade`, `qty` / 진열 `qty`, `layers`. 없으면 qty 1 · layers 1 (예전 mock 호환)
- **Metrics**: `ShelfLevels`·`ShelfCellUtilization`이 수량 반영, `SummarizeSlotting`(SKU·낱개·선반 수·부피/바닥 활용·최대 총하중·한도 초과·AGV 평균 거리·배치 실패)
- **선반 위 상자** `Core/ShelfContents.cs` → `StorageController.SetContents`: 낱개를 등급 색(A 빨강 · B 청록 · C 크라프트)으로. 제자리 선반은 인스턴싱(1023개씩 끊어 그림), 들려 가는 선반은 자식 큐브로 같이 움직임
- **배치 결과 패널** (`StoragePanel`): 부피 활용률, 요약 7줄, 등급 필터 + SKU 목록. SKU를 누르면 그 상자만 노랗게 + 첫 선반 선택 + 카메라 이동. 선반 패널 칩도 이름 × 수량, 누르면 같은 표시. "작업 단계" 버튼으로 원래 단계 패널과 전환
- 미니맵에 물품 든 선반을 등급 색 점으로

### 검증
- 에디터 Play: 콘솔 오류 0. 생수 2L 6입 → S-026 선택, 앞쪽에 노란 상자 12개, S-026을 입고 스테이션으로 호출 → 상자 36개(생수 12 + 세제 24)가 선반과 같이 도착
- WebGL 빌드 (아래 결과)

### 막힌 것 / 배운 것
- 선반 정면에서 SKU를 찾았는데 안 보임: 칸 C1을 랙 로컬 −x부터 놓았더니 앞줄 선반에선 레인 반대편(뒤)에 깔림. 블록 안 선반은 레인 쪽 끝에서만 보이므로 **레인 쪽 끝부터** 칸을 채워 그리도록 바꿈 (데이터는 그대로, 그리기만)
- 위에서 보기는 선반 덮개판에 가려 내용이 안 보임 → SKU 찾기는 정면(레인) 보기 + 패널에 안 가리게 화면을 오른쪽으로 1.6 m 밀기
- UI Toolkit 인라인 `style.backgroundColor`는 USS 클래스보다 우선 → 표시(노랑) 칩은 인라인 색을 안 넣음
- 데이터 로딩 전에 SKU를 누르면 무시됨 (contents 없음) — 정상

### 남은 것
- 팀 배치 엔진 결과(JSON)로 교체, 규칙 상수 확정
- 4단계: 로봇팔 적재

## P10 4단계 — 로봇팔 적재 (2026-12-07)

### 만든 것
- **`Simulation/RobotArm.cs`**: P6 `TwoLinkIK`를 쓰는 장면용 팔. 입력·GUI 없이 `MoveThrough(점들)`로 툴 끝을 직선 이동, 베이스 yaw만 속도 제한(150°/s). `Settled` = 경로 끝 + yaw 따라잡음
  - "Build Arm" 메뉴로 큐브 팔 생성. 이름은 에셋 규칙대로 Base, Turret, UpperArm, Forearm, Wrist, SuctionCup (나중에 Blender `SK_RobotArm`으로 관절만 바꿔 끼움)
  - 크기: 어깨 0.9 m(받침대 위), 윗팔 1.9, 아래팔 1.7, 툴 0.35 → 최대 3.6 m
- **`Simulation/ArmBoxPlacer.cs`** (`IBoxPlacer`): 상자가 출고 컨베이어 끝(24.7, 11)으로 밀려 옴 → 팔이 위에서 내려와 흡착 → 롤테이너 벽 위(내부 높이 + 30 cm)로 들어 올림 → 목표 위 → 수직 하강 → 놓기(계획 좌표로 정확히) → 상승
  - 들고 있는 동안 상자는 툴 끝 아래에 매달리고 방향은 롤테이너 축 그대로 (손목 회전축이 맞춘다고 봄)
- **`LoadingPlayer`**: `placer` 칸 추가. 연결하면 움직임만 넘기고 상자 생성·지표·`Placed` 이벤트는 그대로 → 대시보드 적재율 카드가 상자마다 올라감. 일시정지·배속도 팔에 전달
- **`CenterLayout`**: `RobotBase`, `RobotPickup`, `RollContainerPos`, `BeltTopY` 상수

### 검증 (에디터 Play)
- 12상자 순서대로, 상자당 약 9 s, 끝나면 반복. 겹침 0 · 밖 0, 적재율 카드 0 → 45.5 %
- 계획의 픽업·벽 위·목표 점 48개 모두 IK 도달 가능 (`RobotArm.CanReach`)
- 콘솔 오류·경고 0

### 막힌 것 / 배운 것
- 에디터가 뒤에 있으면 Play 루프가 멈춰 시간 측정이 틀림 → 테스트 때만 `EditorApplication.update`에서 `QueuePlayerLoopUpdate()`를 계속 불러 돌림
- 팔이 도는 중(yaw 따라잡는 중)에는 툴 끝이 명령점에서 잠깐 벗어난다 → 집기·놓기 전에 `Settled`까지 기다림

### 남은 것
- 팔 모델을 Blender로 (마디 분리 `SK_RobotArm`), 팔과 롤테이너 벽 충돌 검사 없음
- 1인칭으로 셀 앞까지 걸어가 보기는 그대로 가능 (펜스 안은 진입 불가)

## 정사각형 선반·AGV로 변경 (2026-12-07)

피드백: "선반은 정사각형이어야 한다" → 선반 유효 90 × 90 cm(3단, 단 높이 50 그대로), AGV 76 × 76.

### 바뀐 것
- `SM_GtpRack` 다시 생성 (바깥 98 × 98 × 191 cm, 240 tris). `RackSpec.Artifact` → `RackSpec.Gtp`로 이름 변경
- `SM_AGV` 정사각형 76 × 76 (`Models/agv_square.blend`, 직사각형 `agv_rect.blend`는 그대로 둠). 다리 사이 90에 한쪽 7 cm 여유
- `StorageGrid` 칸 0.8 × 1.4 → 1.1 × 1.1 m. 블록 6.6 × 2.2 m, 보관 구역 x ±27.9, z 18.8 ~ 39.4 (420칸 그대로)
- 바닥 머티리얼 타일링 55.8 × 20.6, AGV 시작 위치는 뒤 레인 z 38.6
- mock 진열 다시 생성: 선반 15개, 칸 80개, 부피 활용 23.9 %, 못 넣음 없음

### 검증
- RackChecker 16항목 오차 0, `AgvFits` 가능(여유 7 cm, 들림 7 cm)
- Play: 사용자 호출 2건 + 자동 작업 왕복, 콘솔 에러 0

### 배운 것
- 칸 크기·레인 위치를 `StorageGrid` 상수에서 계산하게 해 둬서, 규격 변경이 상수 몇 개 + 그레이박스 재생성으로 끝남

## 팀 설정서 기준으로 선반·AGV 교체 (2026-12-07)

팀 「시뮬레이션 환경 설정」 문서(https://claude.ai/artifact/Nc5Am9A3XmJSf2xXgiXNkf)가 확정한 값으로 바로 위 90×90 정사각형 작업을 대체했다.

### 바뀐 것
- 선반 `SM_GtpRack`: 1020 × 1020 양면 5단 (단 높이 500/350/250/250/250, 밑면 300, 전체 2020 mm). 가운데 칸막이, 면마다 낙하 방지 턱·밴드, 소켓 10개(A/B면 × 5단)
- `RackSpec`: 단마다 높이·하중이 다르게 (배열). 면 개념(`Faces`, `LevelOriginCm(단, 면)`, `FaceToRackCm`). 물품 합 400 kg
- AGV `SM_AGV`: Geek+ P500R 950 × 702 × 275 mm, 리프트 60 mm, 600 kg (`Models/agv_p500r.blend`)
- `StorageGrid`: 칸 1.2 m, 블록 5열 × 6줄, 레인 1.2 m → 360칸. 랙은 돌리지 않음(A면 = 앞)
- 진열 규칙(`SlottingRules`): 팔레트 랙 분리(긴 변 50 cm 초과·20 kg 이상), 액체는 세움(`ItemDto.liquid` 추가), 간격 25 mm, 위 여유 80 mm, 단별 하중. 진열 JSON에 `face` 필드 추가 ("A"/"B")
- 스테이션에서만 선반 회전: B면이 필요하면 AGV 리프트(턴테이블)만 180° 돌려 보여 주고 다시 돌려 반납 (`AgvShelfCarrier.TurnShelf`)
- mock 진열: SKU 41종 중 요가 매트는 팔레트 랙, 나머지 670개 → 선반 18개, 칸 226개, 단·선반 초과 0

### 검증
- RackChecker 28항목 오차 0, AGV 진입 가능(여유 폭 11.9 cm, 들림 3.5 cm)
- Play: B면 호출 시 스테이션에서 180° 돌고 작업 후 되돌려 반납, 콘솔 에러 0

### 배운 것
- Blender에서 Unity 좌표로 상자를 정의하고 변환 함수 하나로 옮기면, 축 뒤집힘·이름 좌우 바뀜을 나중에 고칠 일이 없다
- 양면 선반은 "면 기준 좌표 + 면 회전"으로 두면 A/B면을 같은 코드로 채운다

## 보관 구역 레인 걷기 (2026-12-07)
- 보관 구역 전체를 막던 투명 벽 하나 → 선반 블록 30개마다 벽 (선반 바깥 면에 맞춰 레인 실제 폭 1.38 m). 1인칭으로 레인을 걸어 다닐 수 있다
- AGV에 차체 크기 BoxCollider + kinematic Rigidbody, 들려 다니는 선반에도 BoxCollider → 몸이 뚫고 지나가지 않음
- 안전 정지: 사람(CharacterController)이 AGV(들고 있으면 선반) 바닥 사각형에서 가는 쪽 0.8 m 안이면 멈추고 "사람 감지 · 정지", 비키면 이어서 간다. 오빗 보기(FirstPersonController 꺼짐)일 때는 무시
- 검증(Play): 세로 레인 x −4.2를 따라 z 18 → 30 걸어 들어감, 블록 쪽으로는 벽에서 멈춤, AGV가 사람 1.6 m 앞에서 정지 후 비키자 재출발

## 로봇팔 정식 모델 SK_RobotArm (2026-12-07)
- Blender로 6마디(Base, Turret, UpperArm, Forearm, Wrist, SuctionCup) 모델링, 2,216 tris (예산 8k). `Models/robot_arm.blend` → `_Project/Art/Models/SK_RobotArm.fbx`
- 원점 = 회전 관절, 쉬는 자세 = 팔이 +Z로 수평 (TwoLinkIK의 관절 축과 같음: 어깨·팔꿈치·손목은 X축 pitch, 터렛은 Y축 yaw)
- `RobotArm` ⋮ → **Use Model**: 관절 Transform 사슬은 코드로 만들고 모델 마디를 각 관절에 붙임. 모델 원점 간격으로 치수(어깨 높이·상완·전완·툴)를 코드 값과 비교해 다르면 경고
- P10_Demo의 큐브 팔을 교체. Play에서 컨베이어 → 롤테이너 적재 그대로 동작, 콘솔 에러 0

### 막힌 것 → 해결
- **FBX 안에서 마디를 중첩하면 축 변환이 깨짐**: Blender `bake_space_transform`은 한 층짜리 계층(랙 소켓)에선 맞았는데, 부모-자식이 여러 층이면 자식의 로컬 회전 90°·위치 부호가 틀어짐. Unity Bake Axis Conversion으로 바꿔도 루트에 회전이 남음
  → 모델은 **루트 밑 한 층**으로 내보내고(각 마디 원점만 관절 위치), **관절 계층은 Unity 코드에서** 만든다. 리깅(본) 없이 기계 팔을 다룰 때 가장 단순

## 컨베이어·안전 펜스·검수 아치 모델 (2026-12-07)
- Blender(bpy)로 3종 모델링 → `Models/station_props.blend` → `_Project/Art/Models/`
  - `SM_Conveyor_1m` 108 tris: 1 m 토막(z −0.5 ~ 0.5), 벨트 윗면 0.8 m, 폭 0.8 m, 다리는 토막 가운데에만(이어 붙여도 다리가 겹치지 않음)
  - `SM_FencePanel` 60 tris: 폭 1 m × 높이 1.8 m, 노란 기둥은 왼쪽 끝 하나, 철망은 기존 `M_WireMesh`(알파 텍스처)
  - `SM_InspectionArch` 296 tris: 기둥 x ±0.9, 높이 2.2 m, 카메라 3대(위·왼·오른) + 라이트 커튼 띠 + 상태등
- `CenterGraybox`에 프리팹 칸 3개(`conveyorSegment`, `fencePanel`, `inspectionArch`), 비우면 예전 큐브
  - 컨베이어: 길이를 정수 토막으로 나눠 z로 조금 늘림 (출고 16.7 m → 17토막 × 0.982 m). 충돌은 컨베이어 전체에 상자 하나
  - 펜스: 구간(시작 → 끝)마다 패널을 이어 붙이고 폭을 맞춤. 패널 로컬 +x = 진행 방향이라 기둥이 시작점에 선다 → 다음 구간의 시작이 앞 구간의 끝 기둥. 컨베이어 틈 쪽 끝에만 기둥 추가
  - 아치: 입고 검수와 출고 확인이 같은 모델 (출고는 y 90° 회전), 기둥 두 개에만 BoxCollider
- 검증: 임포트 치수가 bpy 값과 일치, 머티리얼 이름 remap OK, Play에서 로봇팔 적재 그대로 동작, 콘솔 에러 0

## 스테이션까지 컨베이어 연결 (2026-12-08)
- 결정: 입고·피킹 스테이션에서 토트 ↔ 선반 옮기기는 **사람(작업자)**이 AI 지시(put-to-light)를 받아 한다. 로봇팔은 롤테이너 적재 전용. 나중에 게임 모드 상점 장비로 "피킹 로봇팔" 선택지
- 새 모델 (`Models/station_props.blend`): `SM_ConveyorCorner`(0.8 × 0.8 직각 코너, 72 tris), `SM_RollerConveyor_1m`(롤러 10개, 364 tris), `SM_Tote`(40 × 32 × 60 cm, 108 tris, `M_ToteBlue`)
- 경로를 `CenterLayout`에 데이터로: `InboundConveyor`(도크 → 검수 → z 16.4에서 꺾어 입고 스테이션 작업자 왼쪽), `PickingConveyor`(피킹 작업자 오른쪽 → 롤러 → 꺾어 포장대), `OutboundConveyor`(포장대 앞 x 11.4 → 로봇팔 픽업). 흐름선·미니맵 컨베이어 칸도 같은 경로
- `CenterGraybox.ConveyorPath`: 가운데 점마다 코너 칸, 곧은 구간은 코너 가장자리까지. 코너 모델은 "+z로 들어와 +x로 나감"이라 왼쪽으로 꺾이면 x 뒤집기 (충돌 상자는 음수 스케일을 피해 따로)
- 스테이션: 작업자 자리 = 정차 칸 + `WorkerOffset`(선반 A면 앞), 한쪽은 토트(입고 왼쪽 / 피킹 오른쪽), 반대쪽은 작은 작업대·모니터. 예전 작업대는 작업자와 선반 사이를 막고 있었음
- 검증: 임포트 치수 일치, Play에서 로봇팔 적재 그대로, 콘솔 에러·경고 0
- 다음: 작업자 모델 + 토트 → 선반 칸 옮기기 연출 + 넣을 칸 불빛

## 스테이션 작업자 연출 (2026-12-08)
- `SK_Worker` (Blender, 240 tris): Body + ArmL/ArmR(원점 = 어깨). `Models/worker.blend`. 피부색 `M_Skin` 추가
- `StationWorker`: AGV가 선반을 정차 칸에 세우면 `StorageController`가 정차 시간 대신 `worker.Work(선반, 면)`을 기다린다 (작업자가 없으면 예전처럼 `stationDwell`)
  - 입고: 토트 쪽으로 돌아 팔 뻗기 → 낱개를 손에 들고 선반 쪽으로 돌기 → 불 켜진 칸에 내려놓기. 넣기 전까지 그 칸 상자는 숨김
  - 피킹: 불 켜진 칸에서 꺼내 주문 토트에 넣기. 꺼낸 상자는 반납 때까지 숨김
  - 칸 불빛(put-to-light): 상자 앞 선반 끝에 초록 막대(`M_StatusGlow`), 선반 자식이라 같이 움직임
  - 대상 칸: 진열 결과로 그린 상자 중 작업자 쪽 면. `StorageController`가 상자 이름을 `Box_A`/`Box_B`로 붙여 면을 구분
  - 팔은 IK 없이 어깨를 목표 방향으로 돌리기만 (쉬는 자세의 "아래" 방향을 목표 방향으로 FromToRotation). 한 번에 2개, 동작 시간은 `// TODO(팀 확정)` 상수
- 검증(Play): S-016 → 입고, S-040 → 피킹 호출. 작업자가 각각 2개씩 옮기고 AGV가 반납, 불빛·들고 가는 상자 위치 확인, 콘솔 에러 0
- 다음: 대시보드에 작업자 상태·처리 수 표시, 게임 모드에서 같은 자리를 플레이어 입력으로
- 병목 수정 (같은 날): 움직임 모드가 바쁜 스테이션에도 일을 줘서, AGV가 선반을 든 채 레인에서 "스테이션 대기 중"으로 멈춰 있었음 (스테이션은 한 번에 선반 하나). → `stationClaims`로 스테이션별 일 수를 세고 움직임 모드는 빈 스테이션에만 일을 줌, 물품이 든 선반을 골라 작업자가 실제로 옮기게 함. 사용자가 부른 선반은 그대로 줄을 섬
  - 작업 중 SKU 표시로 선반 상자가 다시 그려지면 고른 상자가 사라져 일이 멈출 수 있던 것도 막음 (null이면 건너뜀)
  - 검증: 4배속 약 8분 30초, 20초 넘게 멈춘 AGV 0, 작업자 입고 56개·피킹 61개, 콘솔 에러 0
- 1인칭이 작업자를 뚫고 지나가던 버그: 모델에 충돌체가 없었음 → `StationWorker.Awake`에서 캡슐(반지름 0.25, 높이 1.8) 추가. 검증: 작업자 정면 1.5 m에서 걸어 들어가면 0.63 m 앞에서 멈춤

## AGV끼리 겹침·교착 해결 (2026-12-08)
- 증상: AGV(들고 있는 선반 포함)끼리 서로 뚫고 지나감. 레인 폭이 AGV 한 대뿐인데 충돌 검사가 없었음 (4배속 2분 30초에 약 20번, 대부분 앞 레인)
- 1차: 직선 구간을 통째로 예약 + 일 끝나면 주차 자리로 빠짐 + 스테이션이 빌 때까지 주차 자리에서 대기 → 겹침은 줄었지만 양방향 레인에서 마주 보고 서는 교착이 생김 (6초 뒤 강제 통과 12번)
- 2차, 일방통행 레인망 `Core/LaneNetwork`: 가로 레인은 번갈아 +x/−x, 세로 레인도 번갈아, 보관 구역 바깥에 둘레 레인(x ±21.6)을 둬서 반시계로 한 바퀴 도는 고리. 경로는 방향을 지키는 다익스트라 최단 경로. 주차 자리는 둘레 바깥 x ±22.8 (양방향 가지). 진열 지표용 거리는 예전처럼 방향을 무시한 `ManhattanRoute`
  - 그래도 긴 직선을 통째로 잡는 예약 때문에 교차로에서 오래 기다리다 강제 통과(50번)
- 3차, 앞쪽만 조금씩 예약: 달리는 동안 "지금 자리 ~ 앞 2.4 m"만 잡고 지나간 뒤쪽은 바로 풀어 줌. 새로 늘릴 앞쪽 띠만 검사해서, 바로 뒤에 붙은 차 때문에 출발을 못 하는 일이 없음. 속도는 예약 끝에서 설 수 있게 (√(2·가속·남은 거리)). 여유(8 cm)는 잡으려는 쪽에서만 더함 (양쪽이 더하면 교차로에서 0 cm 차이로 서로 막힘)
- 검증: 4배속 약 16분 30초(게임 시간), 겹침 0, 강제 통과 0, 작업자 입고 22·피킹 30개

## 입고 흐름: 도크 → 컨베이어 → 검수 → 토트 → 선반 (2026-12-08)
- 이전: 작업자가 선반 상자를 복제해 옮기는 시늉만 함 (도크에서 들어오는 물건 없음)
- `ConveyorLine` (순수 C#): 꺾은 경로 위 거리 s로 물건을 옮김. 맨 앞은 `StopAt`에서 서고 뒤는 간격 유지하며 줄 섬. `Project()`로 검수 아치 위치를 경로 거리로 바꿈. 피킹·출고 컨베이어에도 그대로 쓸 예정
- `InboundFeeder`: 진열 결과에서 (선반, 면, SKU, 낱개 2개)를 한 건으로 골라 도크 쪽 벨트 시작에 물품 JSON 치수대로 크라프트 상자를 올림 (눕혀서 긴 변이 진행 방향)
  - 검수 아치 통과 = 검수 1건 (`Inspected`), 확신도 0.6 미만은 빨간 상자로 (`Flagged`)
  - 벨트 끝에서 토트로 떨어짐. 토트는 한 번에 한 건, 다음 건은 벨트 끝에서 대기
  - 한 건이 다 모이면 작업자에게 그 물건들을 넘기고(`StationWorker.Supply`) 그 선반을 입고 스테이션으로 호출. 선반이 피킹에 가 있으면 돌아올 때까지 기다림
  - 켜져 있으면 움직임 모드는 입고 스테이션에 무작위 일을 주지 않음 (`StorageController.InboundFed`)
- `StationWorker`: 입고 때 받은 물건이 있으면 복제 대신 토트 안 실제 물건을 집어 같은 SKU 칸에 넣음. 선반 상자 이름을 `Box_A:SKU`로 바꿔 SKU별로 찾음
- 검증: 4배속 약 13분(게임 시간), 검수 20, 빨간 상자 1(냉장 소시지 0.55), 선반에 넣음 16 = 작업자 입고 16, 강제 통과 0, 콘솔 에러 0
- 다음: 피킹 → 주문 토트 → 포장 → 출고 컨베이어 → 로봇팔 (mock 주문·포장·적재 ID 연결), 대시보드에 입고 건수

## 출고 흐름: 주문 → 피킹 → 포장 → 출고 확인 → 로봇팔 적재 (2026-12-08)
- mock 연결: `packing.json`을 주문 12건(O-55101 ~ O-55112)으로 다시 만들고, 새 적재 계획 `loading_RC-10.json`의 parcel = 그 order_id (CLAUDE.md 적재 JSON 예시와 같은 규칙). 상자 크기 = 적재 dims_cm, 배치는 RC-01과 같음(겹침 없음 검증된 것). 주문 물품은 진열된 40 SKU 중 상자에 들어가는 것만, 채움률 0.25 ~ 0.75. 생성 스크립트는 일회용(스크래치)이라 저장소에 없음 → 다시 만들 땐 같은 규칙으로
  - 필드 이름은 그대로, 값만 바꿈. parcel = order_id 규칙은 팀 확인 필요
- `OutboundFlow`: 적재 계획 order 순서대로 주문을 처리 (로봇팔이 다음 상자를 기다리므로 순서가 같아야 함)
  - 피킹: 주문 SKU마다 가까운 선반을 피킹 스테이션으로 부르고(동시에 2개까지) `StationWorker.Expect`로 꺼낼 SKU·개수를 알려 줌. 작업자가 꺼낸 낱개는 지우지 않고 주문 토트에 담김
  - 한 주문이 다 담기면 토트(스테이션 토트 복제)가 롤러를 타고 포장대로, 다음 주문은 바로 시작
  - 포장 4초 뒤 토트가 포장 JSON 크기 크라프트 상자(파손주의 물품이 있으면 빨강)로 바뀌어 출고 컨베이어로. 출고 확인 아치 통과 = 실측 1건
- `ArmBoxPlacer` + `IParcelFeed`: 상자를 지어내지 않고, 계획의 그 주문 상자가 벨트 끝에 올 때까지 기다렸다가 바꿔 끼워 집음. `LoadingPlayer`에 `containerId` (P10은 RC-10)
- 입고 흐름과 같이 켜 두면 움직임 모드는 스테이션에 일을 주지 않음 (`PickingFed`)
- 검증: 4배속 약 10분(게임 시간), 피킹 9개 → 포장 3 → 출고 확인 3 → 적재 3/12, 입고 10개 동시 진행, 강제 통과 0, 콘솔 에러·경고 0
- 느림: 주문 하나에 약 3분(게임 시간). 피킹 스테이션이 선반을 하나씩만 받아서 (선반 왕복 약 1분). 데모용으로 빠르게 하려면 스테이션 2칸 정차, AGV 대수, 주문당 물품 수를 조정

## 처리 속도 개선: 주문 1건 약 3분 → 약 1분 (2026-12-08)
- 측정부터: 같은 조건(4배속, 게임 시간 약 10분 30초)에서 포장 3건. 하나씩 고쳐도 그대로였음
  - 대기 칸 1개 + 두 주문 동시 피킹 → 3건 (변화 없음)
  - 반납한 AGV가 주차 안 하고 다음 호출 이어받기 → 3건 (선반 나름 15 → 18)
  - 원인 측정: 선반 한 번 나르는 AGV 주행 평균 약 166 m (주차 ↔ 칸 왕복 76 m + 칸 → 스테이션 39 m + 스테이션 → 칸 51 m, 일방통행이라 돌아가는 길). 작업자는 선반당 약 10초라 스테이션은 대부분 놀고 있음
  - AGV 8대 + 주문 줄을 비어 있는 선반부터 부르기 → 4건. AGV들이 주차 자리에서 "스테이션 순서 대기" (대기 칸이 1개라 그게 비어야 다음 차가 선반을 가지러 출발 → 1분짜리 가져오기가 매번 스테이션 앞에서 직렬)
  - **스테이션 앞 대기 칸 3개** → 8건. 다음 선반 3개가 미리 와서 줄 서 있다가 한 칸씩 옆으로 당겨 들어감
- 대기 칸 교착 1번 고침: 줄 순서를 "도착 순서 목록"으로 두니 실제 칸 위치와 어긋나 2번 칸 차가 1번 칸 차를 뚫고 정차 칸으로 가려 함 → 칸마다 주인을 두고, 새 차는 줄 맨 뒤 칸, 바로 앞 칸이 비어야만 옆으로 당김, 정차 칸은 0번 칸에서만
- 바뀐 것: `StorageController` (대기 호출 목록, 반납 뒤 이어받기, 대기 칸 3개, 정차 칸은 빠지기 시작할 때 놓아 줌), `OutboundFlow` (주문 3건 동시, 선반 4개까지, 선반은 부를 때 비어 있는 것 중 가까운 것), `StorageGrid.ParkingSpots` 8개, 장면 AGV 8대, `CenterGraybox` 대기 칸 바닥 선, CLAUDE.md 레이아웃
- 검증: 4배속 약 16분 30초(게임 시간), 포장 16건(롤테이너 하나 다 채우고 다음 바퀴 4), 피킹 41, 입고 17, 겹침 0, 강제 통과 0, 콘솔 에러 0
- 다음 병목 후보: 선반 왕복 거리(일방통행 우회). 스테이션 추가는 대기 칸이 꽉 차서 AGV가 주차 자리에서 줄 서기 시작할 때

## mock을 팀 실제 예측으로 교체 (2026-12-09)

- 팀 답변 zip의 JSON을 `data/team/2026-12-08/`에 넣음 (items_inbound/outbound, box_sizes 109종, 분류 이름 표, 예측 요약, README). xlsx·사진은 안 넣음
- `ItemDto`에 팀 필드 추가 (이름 변경 없음): `category_minor`, `category_name`, `dims_spread_cm`, `n_images`, `item_folder`, 정답 `dims_true_cm`·`category_true`·`category_minor_true`
  - **JsonUtility는 int/float 필드의 `null`을 0으로 읽는다** (확인함). 출고는 확신도가 null → 0이라 경고가 뜨므로 `IsLowConfidence`는 출고를 빼고 본다
- `MockSlottingGenerator`: 지어낸 40종 대신 팀 입고 예측 1,014개에서 80종 (팔레트 대상·선반에 안 들어가는 것 빼고, 대분류 비율대로, seed 고정). 데이터에 없는 grade(SKU 20/30/50 %), qty(등급별 범위), liquid(상품명 "숫자+ml/L")는 우리가 채움
  - 결과: 80종 · 낱개 873 · 선반 13 · 칸 199 · 단·선반 하중 초과 0 · 못 넣음 0. 확신도 0.6 미만 23종(29 %), 파손주의 49종(팀 라벨 그대로)
- 새 `MockOrderGenerator` (Tools ▸ P10 ▸ Generate Mock Orders, 진열 다음에): 주문 → 규격 상자 → 롤테이너 적재
  - 주문 1~3품목, 등급별 출고 비율 A 80 / B 15 / C 5 %(설정서), 같은 품목 조합은 한 번만
  - 상자: 109종 중 들어가는 가장 작은 것. 여유 ×1.1·×1.15·×1.3(팀 Q6 답), 채움률 0.5 미만이면 다시 뽑음
  - 적재: 무거운 것 먼저·파손주의 나중, 극점 첫 맞춤(설정서 EP+FFD), 받침 70 %, 받치는 상자가 파손주의이거나 더 가벼우면 안 놓음, 높이 120 cm 이하
  - 처음엔 받침 비율만 봐서 무거운 것 위 3·파손주의 위 짐 4 → 받침 조건에 넣어 0. 같은 주문이 세 번 나와서 조합 중복 금지
  - 결과: 주문 12 · 채움 평균 50 % · 적재율 15.2 % · 높이 55 cm · 겹침·삐져나옴·받침 부족·무거운 것 위·파손주의 위 짐 모두 0
- Play(4배속, 약 11분): 입고 검수 16 · 경고 4 · 선반에 넣음 14, 피킹 23 · 포장·출고 확인 9, 강제 통과 0, 콘솔 오류 0
- 남은 것: 검수 패널 "예측 vs 실제"·`dims_spread_cm` 경고·샘플 사진, 마진을 변별 90 % 분위로(SlottingRules)

## 그래픽 1단계: 렌더 설정·후처리·하늘·조명 (2026-12-09)

- 웹(WebGL)은 품질 단계 0 "Mobile" → `Mobile_RPAsset`을 올림: 렌더 해상도 0.8 → 1, MSAA 4x, 그림자 2048·2단·부드러운 그림자(Low)·거리 70 m, HDR 색 보정. 에디터 품질도 Mobile로 맞춰 에디터 화면 = 웹 화면
- `Mobile_Renderer`에 SSAO(반 해상도, Depth만). 처음엔 샘플 Low·블러 Low·Blue Noise로 했더니 **큰 면에 자글자글한 노이즈** (사용자 지적) → Interleaved Gradient·샘플 Medium·블러 High·강도 0.5·반경 0.3으로 바꾸니 깨끗함
- 전역 볼륨 `PostFX` + `Art/Rendering/VP_Center`: Neutral 톤매핑(안전 노랑 같은 색이 덜 변함), Bloom 0.25, 노출 +0.15·대비 12·채도 8, 비네트 0.18. Main Camera 후처리 켬 (카메라가 프리팹이라 SerializedObject로 바꿔야 저장됨)
- 하늘 `M_Sky`(Procedural), 주변광 Trilight, 해 42°·300°·1.35
- **그림자가 안 보이던 이유**: 그림자는 그려지고 있었음(픽셀 비교로 35 % 어두움 확인). ① 해 방향 때문에 선반 그림자가 카메라 반대쪽(뒤)으로 떨어짐 ② 바닥 `M_FloorDark`가 너무 어두워 대비가 없음 → 해를 옆에서 낮게, 바닥을 밝은 에폭시 회색(0.40/0.42/0.44, 매끄러움 0.42)으로
- 스크린샷 주의: Edit 모드 `manage_camera` 위치 지정 캡처는 그림자·후처리가 빠짐. **Play에서 `ScreenCapture.CaptureScreenshot`**으로 봐야 실제 화면
- 빌드 주의: `manage_build`에 `profile`(Web1)을 주면 프로필의 장면 목록이 우선 → P6가 빌드됨. 장면을 지정하려면 profile 없이
- WebGL 프레임: 로컬 빌드(Builds/P10, 11.7 MB)를 사용자 Chrome에서 확인 → 부드러움 (앱 브라우저 창은 백그라운드라 1 fps로 묶여 측정 불가)

## 그래픽 2단계: 재질 (2026-12-09)

- 사진 텍스처 대신 **코드로 만든 텍스처** (`Editor/ProceduralTextures`, 메뉴 Tools/Art/Generate Procedural Textures, 시드 고정)
  - `T_Concrete`(+`_N`) 1024: 한 장 = 4 m, 큰 얼룩·골재 결·미세 입자·점 + 가장자리 6 mm 줄눈 → 바닥에 4 m 컷 조인트 격자
  - `T_WallPanel_N` 512: 한 장 = 1 m, 사다리꼴 골 하나 + 얕은 줄 둘 (샌드위치 패널)
  - 이음매 없는 반복: 값 노이즈 격자 좌표를 주기로 나머지 연산 (`Mod(x, period)`), 노멀도 가장자리를 감아서 미분
- **늘린 큐브에 텍스처가 늘어나는 문제** → `TiledBoxUv`: 면 방향마다 월드 좌표(m)로 UV를 다시 계산 (윗면 x·z, 옆면 z·y, 앞뒷면 x·y). 벽 조각끼리 무늬가 이어진다. 만든 메시는 DontSave라 장면엔 원래 큐브(`source`)만 저장되고, 켤 때마다 다시 만든다. 노멀맵 쓰려면 `RecalculateTangents` 필요
- 머티리얼 Tiling = 1 / (한 장 크기 m): 바닥 0.25, 마당 0.5
- 벽은 새 `M_WallPanel`(밝은 회색, 골 노멀맵). `M_Wall`은 트럭 섀시·카트 같은 소품이 같이 써서 따로 둠
- 분체 도장(선반 파랑·안전 노랑·AGV)은 금속성 0 + 반질함 0.45~0.55, 아연 도금 롤테이너는 금속성 0.8 (지붕이 없어 하늘 반사가 자연스러움)
- 선반 FBX(`SM_GtpRack`)는 UV가 없어서 텍스처 대신 값만 조정
- 웹 빌드 11.7 → 13.2 MB (텍스처 3장 +1.5 MB)
- **그림자 여드름(shadow acne)**: 로봇팔 관절에 검은 톱니 줄, 선반 판에 삼각형으로 깨진 무늬 (사용자 지적). 면이 자기 그림자를 받는 현상 → 그림자 깊이 바이어스 1 → 2, 노멀 바이어스 1 → 1.2, 그림자 거리 70 → 50 m(텍셀이 촘촘해짐), 2단 분할 0.3 → 0.25. 선반 얇은 판 그림자가 떠 보이지 않는 선에서 멈춤
- **로봇팔 안쪽 면이 보임** (사용자 지적): Blender `robot_arm.blend`의 Turret·UpperArm·Forearm·Wrist·SuctionCup 면 방향(감김)이 안쪽으로 뒤집혀 있었음 → 뒷면 컬링이 바깥 면을 지우고 안쪽 벽만 보임. 조명이 밋밋할 땐 티가 덜 났다. `bmesh.ops.recalc_face_normals`로 바깥쪽으로 다시 계산(조각마다 대부분 바깥 향하는지 검사) → 같은 설정으로 FBX 재내보내기


## 냉동 구역 (2026-12-09)
- 팀 가이드: 냉동 구역은 상온과 레인이 이어지지 않는 별도 구역. `StorageGrid`(정적 상수)를 구역 인스턴스 `GridZone`으로 바꾸고, `StorageController`가 `zone` 문자열로 자기 구역을 고르게 함
- 보냉 택배가 0개였던 이유 셋: ① 보냉 상자가 커서 채움률이 기준 미달 → 모양별 6종(길쭉·납작·덩어리)으로 ② 팀 데이터는 물품 80개 중 51개가 파손주의, 냉동 8개 전부 → 보냉 상자가 바닥에만 놓여 자리가 없음 → EPS가 감싸므로 보냉 상자는 파손주의 아님(`TODO(팀 확정)`) ③ 첫 실패 상자를 로그로 찍어 보고서야 ②를 찾음. 배치 후보를 늘리는 것(극점 → 모서리 조합)은 결과가 같았다
- 합류 순서: 로봇팔은 적재 계획 순서대로 기다린다 → 상온·보냉 두 줄이 따로 포장돼도 출고 컨베이어에 올라가는 순서는 계획 순번(`mergeTurn`)으로 맞춤. 옆에서 끼울 때는 그 자리 뒤에 상자가 없어야 함(`ConveyorLine.CanInsert`)
- 정적 초기화 순서 주의: `CenterLayout` 필드에서 `StorageGrid.Freezer`(인스턴스)를 읽으면 서로 순환 → `StorageGrid`의 const만 읽음

## 게임 모드 (2026-12-23 ~ 12-24)
만든 순서: 네 단계 게임(`WarehouseGame`) → 방향 바꿈 → 택배 검사 게임(`ParcelGame`) 첫 단계

**네 단계 게임 (검수 → 진열 → 포장 → 적재)**
- 문제 생성이 계속 실패 → 조건을 한꺼번에 뽑지 말고 주문 · 선반 · 택배를 따로 뽑고, 실패하면 어디서 막혔는지 세게 함. 원인은 큰 물품이 최대 10개씩 들어와 선반 단(폭)에 안 들어간 것 → 수량을 한 단 폭 45 cm 안으로 줄임. 100판 통과
- 자동 점검이 Play에서 이어지지 않음 → 이 프로젝트는 Play에서 도메인을 다시 읽지 않아 `[InitializeOnLoad]` 생성자가 다시 불리지 않음. `EnterPlaymode` 전에 `EditorApplication.update`에 직접 건다
- 끝까지 돌아갔지만 정해진 순서대로 푸는 구조라 사용자가 Parcel Simulator 느낌(1인칭으로 집고 검사하고 분류)으로 방향을 바꿈

**택배 검사 게임**
- 라벨 치수의 오차는 지어내지 않고 팀 모델의 예측/정답 비율을 규격 상자 크기에 곱함. 허용값(3 cm) 근처처럼 재도 헷갈리는 크기는 문제로 내지 않음
- 집기는 위치를 직접 옮기지 않고 강체 속도로 끌고 감 → 벽 · 책상 · 다른 상자를 뚫지 않음. 걸려서 1 m 넘게 멀어지면 놓침
- Play 점검이 찾은 것
  - 아래를 보면 조준선이 플레이어 자신의 CharacterController에 닿아 택배를 못 집음 → 플레이어를 Ignore Raycast 레이어로
  - 손이 짧아 롤테이너 안쪽 바닥까지 못 놓음 → 휠로 밀기 · 당기기
- 점검 코드 쪽 문제: 커서 고정은 한 프레임 뒤에 풀림(그 사이 시선이 되돌아감), 택배를 든 채 순간 이동하면 놓침 → 걷는 속도로 통로를 따라 이동

**에디터 연결**
- 저장소 `.mcp.json`은 HTTP인데 클로드 데스크톱 앱 설정의 unityMCP는 stdio라 서로 못 찾음 → MCP for Unity 창 Transport를 `Stdio`로
