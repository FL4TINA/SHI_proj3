import { useMemo, useState } from "react";
import { api, POLL_MS } from "../api";
import { usePoll } from "../usePoll";

const YARD_COLORS = ["var(--series-1)", "var(--series-2)", "var(--series-3)", "var(--series-4)", "var(--series-5)"];

// 가장 최근 드론뷰 이미지 + 모델이 추천한 후보 자리
function LatestPrediction({ runId }) {
  const { data } = usePoll(() => api.predictions(runId, 1), [runId], POLL_MS);
  const p = data?.[0];
  if (!p) return <div className="empty">아직 모델 호출이 없습니다. Unity에서 /api/predict 를 부르면 여기에 나타납니다.</div>;

  const box = (c) => {
    const left0 = p.center_x - p.view_width_m / 2;
    const top0 = p.center_z + p.view_height_m / 2;
    return {
      left: `${((c.x - c.width / 2 - left0) / p.view_width_m) * 100}%`,
      top: `${((top0 - (c.z + c.length / 2)) / p.view_height_m) * 100}%`,
      width: `${(c.width / p.view_width_m) * 100}%`,
      height: `${(c.length / p.view_height_m) * 100}%`,
    };
  };

  return (
    <div className="pred">
      <div className="pred-image">
        {p.has_image ? (
          <img src={api.imageUrl(p.id)} alt={`드론뷰 이미지, 예측 ${p.id}`} />
        ) : (
          <div className="empty">이미지 저장 꺼짐 (SAVE_IMAGES=0)</div>
        )}
        {p.has_image &&
          p.candidates.map((c) => (
            <div key={c.rank} className={`cand ${c.rank === 0 ? "best" : ""}`} style={box(c)} title={`후보 ${c.rank + 1} · 점수 ${c.score}`}>
              <span>{c.rank + 1}</span>
            </div>
          ))}
      </div>
      <dl className="pred-info">
        <dt>블록</dt>
        <dd>{p.block_id || "-"} · {p.block_width_m?.toFixed(1)} × {p.block_length_m?.toFixed(1)} m</dd>
        <dt>시뮬레이션 일차</dt>
        <dd>{p.sim_day ?? "-"}</dd>
        <dt>남은 공간</dt>
        <dd>{p.free_area_m2.toLocaleString()} m² ({(p.free_ratio * 100).toFixed(1)}%)</dd>
        <dt>모델</dt>
        <dd>
          <span className={`tag ${p.mode}`}>{p.mode === "model" ? "비전 모델" : "임시 규칙"}</span> {p.model_version}
        </dd>
        <dt>응답 시간</dt>
        <dd>{p.latency_ms} ms</dd>
      </dl>
      <table className="table compact">
        <thead>
          <tr><th>후보</th><th>X</th><th>Z</th><th>회전</th><th>점수</th></tr>
        </thead>
        <tbody>
          {p.candidates.map((c) => (
            <tr key={c.rank}>
              <td>{c.rank + 1}</td><td>{c.x}</td><td>{c.z}</td><td>{c.rotated ? "90°" : "0°"}</td><td>{c.score}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

// 그날 적치장에 있던 블록을 위에서 본 그림
function YardMap({ runId, lastDay }) {
  const [day, setDay] = useState(null);
  const showDay = day ?? lastDay ?? 0;
  const { data: rows } = usePoll(() => api.placements(runId, showDay), [runId, showDay], day == null ? POLL_MS : 0);

  const yards = useMemo(() => [...new Set((rows || []).map((r) => r.yard))].sort(), [rows]);
  if (!rows) return <div className="empty">불러오는 중…</div>;

  let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
  for (const r of rows) {
    minX = Math.min(minX, r.x - r.width / 2); maxX = Math.max(maxX, r.x + r.width / 2);
    minZ = Math.min(minZ, r.z - r.length / 2); maxZ = Math.max(maxZ, r.z + r.length / 2);
  }
  const pad = 5;
  const vb = rows.length ? [minX - pad, -(maxZ + pad), maxX - minX + 2 * pad, maxZ - minZ + 2 * pad] : [0, 0, 100, 60];

  return (
    <div className="yard">
      <div className="yard-head">
        <label>
          {showDay}일차 {day == null && <span className="live">실시간</span>}
          <input type="range" min={0} max={lastDay ?? 0} value={showDay} onChange={(e) => setDay(Number(e.target.value))} />
        </label>
        {day != null && <button onClick={() => setDay(null)}>최신으로</button>}
        <span className="muted">적치 중인 블록 {rows.length}개</span>
      </div>
      <div className="legend">
        {yards.map((y, i) => (
          <span key={y}><i style={{ background: YARD_COLORS[i % YARD_COLORS.length] }} />{y}</span>
        ))}
      </div>
      {rows.length === 0 ? (
        <div className="empty">이 날 적치장에 블록이 없습니다.</div>
      ) : (
        <svg className="yard-svg" viewBox={vb.join(" ")} preserveAspectRatio="xMidYMid meet">
          {rows.map((r) => (
            <rect
              key={r.id}
              x={r.x - r.width / 2}
              y={-(r.z + r.length / 2)}
              width={r.width}
              height={r.length}
              rx={0.6}
              fill={YARD_COLORS[yards.indexOf(r.yard) % YARD_COLORS.length]}
              stroke="var(--surface-1)"
              strokeWidth={0.5}
            >
              <title>{`${r.block_id} · ${r.yard} · ${r.width}×${r.length} m · ${r.sim_day}일차 입고${r.candidate_rank != null ? ` · 모델 후보 ${r.candidate_rank + 1}` : ""}`}</title>
            </rect>
          ))}
        </svg>
      )}
    </div>
  );
}

export default function ResultsView({ run }) {
  if (!run) return <div className="empty">위에서 시뮬레이션을 고르세요.</div>;
  return (
    <div className="grid-2">
      <section className="card">
        <h3>모델 후보 자리 <small>가장 최근 드론뷰</small></h3>
        <LatestPrediction runId={run.id} />
      </section>
      <section className="card">
        <h3>배치 결과 <small>배치 알고리즘이 정한 최종 자리</small></h3>
        <YardMap key={run.id} runId={run.id} lastDay={run.last_sim_day} />
      </section>
    </div>
  );
}
