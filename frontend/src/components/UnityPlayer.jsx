import { useEffect, useState } from "react";
import { Unity, useUnityContext } from "react-unity-webgl";

const NAME = import.meta.env.VITE_UNITY_BUILD_NAME || "Build";
const EXT = import.meta.env.VITE_UNITY_COMPRESSION_EXT || "";
const DIR = "/unity/Build";

const urls = {
  loaderUrl: `${DIR}/${NAME}.loader.js`,
  dataUrl: `${DIR}/${NAME}.data${EXT}`,
  frameworkUrl: `${DIR}/${NAME}.framework.js${EXT}`,
  codeUrl: `${DIR}/${NAME}.wasm${EXT}`,
};

function UnityCanvas() {
  const { unityProvider, isLoaded, loadingProgression } = useUnityContext(urls);
  return (
    <div className="unity-wrap">
      {!isLoaded && (
        <div className="unity-loading">
          Unity 불러오는 중… {Math.round(loadingProgression * 100)}%
        </div>
      )}
      <Unity unityProvider={unityProvider} className="unity-canvas" style={{ visibility: isLoaded ? "visible" : "hidden" }} />
    </div>
  );
}

// 빌드 파일이 있을 때만 Unity를 띄움 (없으면 넣는 방법 안내)
export default function UnityPlayer() {
  const [state, setState] = useState("checking");

  useEffect(() => {
    fetch(urls.loaderUrl, { method: "HEAD" })
      .then((r) => {
        const type = r.headers.get("content-type") || "";
        setState(r.ok && type.includes("javascript") ? "ready" : "missing");
      })
      .catch(() => setState("missing"));
  }, []);

  if (state === "checking") return <div className="unity-wrap unity-empty">확인 중…</div>;
  if (state === "missing")
    return (
      <div className="unity-wrap unity-empty">
        <div>
          <strong>Unity WebGL 빌드가 아직 없습니다</strong>
          <p>
            Unity에서 WebGL로 빌드한 뒤 <code>Build/</code> 폴더의 파일 4개를
            <br />
            <code>frontend/public/unity/Build/</code> 에 넣고 새로고침하세요.
          </p>
          <p className="muted">찾는 파일: {urls.loaderUrl}</p>
        </div>
      </div>
    );
  return <UnityCanvas />;
}
