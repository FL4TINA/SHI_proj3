Unity에서 File > Build Settings > WebGL 로 빌드한 뒤,
빌드 폴더 안 `Build/` 의 파일 4개를 여기에 복사하세요.

    Build.loader.js
    Build.data
    Build.framework.js
    Build.wasm

파일 이름 앞부분이 Build 가 아니면 frontend/.env 의 VITE_UNITY_BUILD_NAME 을 바꾸면 됩니다.
