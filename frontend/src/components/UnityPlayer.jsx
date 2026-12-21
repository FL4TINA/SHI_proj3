import { useCallback, useEffect, useState } from "react";
import { Unity, useUnityContext } from "react-unity-webgl";

// Unity 빌드를 찾는 순서
//  1) 이 사이트에 넣은 빌드: public/unity/Build/<이름>.loader.js
//  2) VITE_UNITY_PAGE_URL 의 빌드: 팀이 GitHub Pages에 올리는 웹 빌드. 그 페이지의 index.html에서
//     파일 주소를 읽으므로, 새 빌드를 올리면 이 사이트를 다시 배포하지 않아도 바뀐다
const NAME = import.meta.env.VITE_UNITY_BUILD_NAME || "Build";
const EXT = import.meta.env.VITE_UNITY_COMPRESSION_EXT || "";
const PAGE_URL = import.meta.env.VITE_UNITY_PAGE_URL ?? "https://fl4tina.github.io/SHI_proj3-demo/shipyard/";
const DIR = "/unity/Build";
const BRIDGE = "ShipyardApi"; // Unity의 ShipyardApiBridge.ObjectName 과 같은 이름

const SPEEDS = [0, 1, 5, 20, 60, 300, 1800, 3600];
const EXPERIMENTS = ["고정 칸 · 기존 규칙", "고정 칸 · 점수 배치", "자유 면적 · 모서리 우선", "자유 면적 · 점수 배치"];
const STATUS = {
  recording: ["ok", "서버에 기록 중"],
  connecting: ["warn", "서버 연결 중"],
  failed: ["bad", "서버 기록 멈춤"],
  off: ["warn", "기록 안 함"],
};

async function findLocalBuild() {
  const loaderUrl = `${DIR}/${NAME}.loader.js`;
  const res = await fetch(loaderUrl, { method: "HEAD" });
  if (!res.ok || !(res.headers.get("content-type") || "").includes("javascript")) return null;
  return {
    loaderUrl,
    dataUrl: `${DIR}/${NAME}.data${EXT}`,
    frameworkUrl: `${DIR}/${NAME}.framework.js${EXT}`,
    codeUrl: `${DIR}/${NAME}.wasm${EXT}`,
    streamingAssetsUrl: "/unity/StreamingAssets",
  };
}

async function findPageBuild(pageUrl) {
  if (!pageUrl) return null;
  const base = new URL(pageUrl.endsWith("/") ? pageUrl : `${pageUrl}/`, window.location.href);
  const res = await fetch(base, { cache: "no-cache" });
  if (!res.ok) return null;
  const html = await res.text();
  const pick = (key) => {
    const m = html.match(new RegExp(`${key}\\s*[=:]\\s*buildUrl\\s*\\+\\s*["']/?([^"']+)["']`));
    return m ? new URL(`Build/${m[1]}`, base).href : null;
  };
  const urls = {
    loaderUrl: pick("loaderUrl"),
    dataUrl: pick("dataUrl"),
    frameworkUrl: pick("frameworkUrl"),
    codeUrl: pick("codeUrl"),
    streamingAssetsUrl: new URL("StreamingAssets", base).href,
  };
  return Object.values(urls).every(Boolean) ? urls : null;
}

function UnityCanvas({ urls }) {
  const { unityProvider, isLoaded, loadingProgression, initialisationError, sendMessage, addEventListener, removeEventListener } =
    useUnityContext(urls);
  const [state, setState] = useState(null); // Unity가 1초마다 보내는 상태. 옛 빌드는 보내지 않음

  const onState = useCallback((json) => {
    try {
      setState(JSON.parse(json));
    } catch {
      /* 형식이 다르면 무시 */
    }
  }, []);
  useEffect(() => {
    addEventListener("ShipyardState", onState);
    return () => removeEventListener("ShipyardState", onState);
  }, [addEventListener, removeEventListener, onState]);

  const [tone, text] = STATUS[state?.status] ?? STATUS.connecting;
  return (
    <>
      <div className="unity-wrap">
        {initialisationError ? (
          <div className="unity-loading">Unity를 시작하지 못했습니다. 새로고침해 주세요.</div>
        ) : (
          !isLoaded && <div className="unity-loading">Unity 불러오는 중… {Math.round(loadingProgression * 100)}%</div>
        )}
        <Unity unityProvider={unityProvider} className="unity-canvas" style={{ visibility: isLoaded ? "visible" : "hidden" }} />
      </div>
      {isLoaded && !state && (
        <p className="unity-note">이 Unity 빌드에는 웹 연동 코드가 없어 화면만 보여 줍니다. 결과는 서버에 기록되지 않습니다.</p>
      )}
      {state?.ready && (
        <div className="unity-controls">
          <span className={`pill ${tone}`}>{text}{state.run_id > 0 && ` #${state.run_id}`}</span>
          <span>{state.day}일차{state.date && ` (${state.date})`} · 적치 {state.in_yard} · 반출 {state.shipped}</span>
          <label>
            배속
            <select value={state.speed} onChange={(e) => sendMessage(BRIDGE, "WebSetSpeed", Number(e.target.value))}>
              {!SPEEDS.includes(state.speed) && <option value={state.speed}>{state.speed}배</option>}
              {SPEEDS.map((s) => <option key={s} value={s}>{s === 0 ? "멈춤" : `${s}배`}</option>)}
            </select>
          </label>
          <label>
            배치 실험
            <select
              value={state.experiment}
              title="고르면 처음부터 다시 시작합니다"
              onChange={(e) => sendMessage(BRIDGE, "WebRestart", Number(e.target.value))}
            >
              {EXPERIMENTS.map((name, i) => <option key={name} value={i}>{i + 1} {name}</option>)}
            </select>
          </label>
        </div>
      )}
    </>
  );
}

export default function UnityPlayer() {
  const [urls, setUrls] = useState(undefined); // undefined = 찾는 중, null = 없음

  useEffect(() => {
    let alive = true;
    (async () => {
      const found =
        (await findLocalBuild().catch(() => null)) ?? (await findPageBuild(PAGE_URL).catch(() => null));
      if (alive) setUrls(found);
    })();
    return () => {
      alive = false;
    };
  }, []);

  if (urls === undefined) return <div className="unity-wrap unity-empty">확인 중…</div>;
  if (urls === null)
    return (
      <div className="unity-wrap unity-empty">
        <div>
          <strong>Unity 웹 빌드를 찾지 못했습니다</strong>
          <p>
            <code>frontend/public/unity/Build/</code> 에 빌드 파일 4개를 넣거나
            <br />
            <code>VITE_UNITY_PAGE_URL</code> 주소를 확인하세요.
          </p>
        </div>
      </div>
    );
  return <UnityCanvas urls={urls} />;
}
