import { useState } from "react";
import { api, POLL_MS } from "./api";
import { usePoll } from "./usePoll";
import { METHODS, methodOf } from "./lib/yard";
import FindView from "./components/FindView";
import MetricsView from "./components/MetricsView";
import ResultsView from "./components/ResultsView";
import UnityPlayer from "./components/UnityPlayer";

const TABS = [
  { key: "unity", label: "Unity 시뮬레이터" },
  { key: "results", label: "배치 결과" },
  { key: "metrics", label: "지표" },
  { key: "find", label: "빈자리 찾기" },
];

export default function App() {
  const [tab, setTab] = useState("unity");
  // 세 화면이 함께 쓰는 배치 방식과 날짜
  const [method, setMethod] = useState(METHODS[0].key);
  const [day, setDay] = useState(271);
  const { error } = usePoll(api.health, [], POLL_MS);
  const { data: model } = usePoll(api.model, [], POLL_MS * 5);
  const shared = { method, setMethod, day, setDay };

  return (
    <div className="app">
      <header className="top">
        <div>
          <div className="eyebrow">SHI_DT_3rd_Project · 테트리스</div>
          <h1>블록 적치장 대시보드</h1>
        </div>
        <div className="status">
          <span className={`pill ${error ? "bad" : "ok"}`}>{error ? "백엔드 연결 안 됨" : "백엔드 연결됨"}</span>
          {model && (
            <span className={`pill ${model.mode === "model" ? "ok" : "warn"}`} title={model.error || model.model_version}>
              {model.mode === "model" ? `비전 모델 · ${model.model_version}` : "비전 모델 없음 · 임시 규칙"}
            </span>
          )}
        </div>
      </header>

      <div className="body">
        <nav className="side">
          <div className="side-title">대시보드 화면</div>
          {TABS.map((t) => (
            <button key={t.key} className={tab === t.key ? "active" : ""} onClick={() => setTab(t.key)}>
              {t.label}
            </button>
          ))}

          <label className="side-title" htmlFor="method">배치 방식</label>
          <select id="method" value={method} onChange={(e) => setMethod(e.target.value)}>
            {METHODS.map((m, i) => <option key={m.key} value={m.key}>{i + 1}. {m.name}</option>)}
          </select>
          <p className="muted">{methodOf(method).desc}</p>
        </nav>

        <main className="main">
          {/* Unity는 탭을 바꿔도 계속 돌아야 하므로 숨기기만 함 */}
          <section className="card unity-card" hidden={tab !== "unity"}>
            <h3>Unity 시뮬레이터 <small>Unity Web Player</small></h3>
            <UnityPlayer />
          </section>
          {tab === "results" && <ResultsView {...shared} />}
          {tab === "metrics" && <MetricsView {...shared} openResults={() => setTab("results")} />}
          {tab === "find" && <FindView {...shared} />}
        </main>
      </div>
    </div>
  );
}
