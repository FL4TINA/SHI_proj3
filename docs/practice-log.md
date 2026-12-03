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
