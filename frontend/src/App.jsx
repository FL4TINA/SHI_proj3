import { useEffect, useState } from "react";
import { api, POLL_MS, strategyOf } from "./api";
import { usePoll } from "./usePoll";
import MetricsView from "./components/MetricsView";
import ResultsView from "./components/ResultsView";
import UnityPlayer from "./components/UnityPlayer";

const TABS = [
  { key: "unity", label: "Unity 시뮬레이터" },
  { key: "results", label: "배치 결과" },
  { key: "metrics", label: "지표" },
];

export default function App() {
  const [tab, setTab] = useState("unity");
  const [runId, setRunId] = useState(null);
  const { data: runs, error } = usePoll(api.runs, [], POLL_MS);
  const { data: model } = usePoll(api.model, [], POLL_MS * 5);

  // 새 시뮬레이션이 생기면 가장 최근 것을 자동 선택 (직접 고른 뒤에는 유지)
  const [pinned, setPinned] = useState(false);
  useEffect(() => {
    if (!pinned && runs?.length) setRunId(runs[0].id);
  }, [runs, pinned]);
  const run = runs?.find((r) => r.id === runId) ?? null;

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

          <div className="side-title">시뮬레이션</div>
          <select
            value={runId ?? ""}
            onChange={(e) => {
              setRunId(Number(e.target.value));
              setPinned(true);
            }}
          >
            {!runs?.length && <option value="">없음</option>}
            {runs?.map((r) => (
              <option key={r.id} value={r.id}>
                #{r.id} {r.name} ({r.status})
              </option>
            ))}
          </select>
          {run && (
            <div className="run-info">
              <div>{strategyOf(run).label}</div>
              <div className="muted">{run.last_sim_day ?? 0}일차 · seed {run.seed}</div>
            </div>
          )}
          {pinned && (
            <button className="link" onClick={() => setPinned(false)}>
              최신 시뮬레이션 따라가기
            </button>
          )}
        </nav>

        <main className="main">
          {/* Unity는 탭을 바꿔도 계속 돌아야 하므로 숨기기만 함 */}
          <section className="card unity-card" hidden={tab !== "unity"}>
            <h3>Unity 시뮬레이터 <small>Unity Web Player</small></h3>
            <UnityPlayer />
          </section>
          {tab === "results" && <ResultsView run={run} />}
          {tab === "metrics" && <MetricsView run={run} />}
        </main>
      </div>
    </div>
  );
}
