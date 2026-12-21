import { useMemo } from "react";
import { Bar, BarChart, CartesianGrid, Cell, Line, LineChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts";
import { api, POLL_MS, STRATEGIES, strategyOf } from "../api";
import { usePoll } from "../usePoll";

const axis = { stroke: "var(--text-secondary)", fontSize: 11, tickLine: false };
const grid = <CartesianGrid stroke="var(--grid)" vertical={false} />;
const tip = { contentStyle: { background: "var(--surface-1)", border: "1px solid var(--border)", borderRadius: 8, fontSize: 12 } };

// 시뮬레이션 1개의 일별 추이 — 지표마다 차트 1개 (축 1개)
function DailyChart({ data, dataKey, title, unit, fmt = (v) => v }) {
  const has = data.some((d) => d[dataKey] != null);
  return (
    <div className="mini">
      <h4>{title}</h4>
      {has ? (
        <ResponsiveContainer width="100%" height={170}>
          <LineChart data={data} margin={{ top: 6, right: 12, bottom: 0, left: -8 }}>
            {grid}
            <XAxis dataKey="sim_day" {...axis} />
            <YAxis {...axis} tickFormatter={fmt} />
            <Tooltip {...tip} formatter={(v) => [`${fmt(v)}${unit}`, title]} labelFormatter={(d) => `${d}일차`} />
            <Line type="monotone" dataKey={dataKey} stroke="var(--series-1)" strokeWidth={2} dot={false} activeDot={{ r: 4 }} connectNulls />
          </LineChart>
        </ResponsiveContainer>
      ) : (
        <div className="empty small">데이터 없음</div>
      )}
    </div>
  );
}

function RunDaily({ run }) {
  const { data } = usePoll(() => api.metrics(run.id), [run.id], POLL_MS);
  const rows = useMemo(() => {
    let acc = 0;
    return (data || []).map((m) => ({ ...m, cum_penalty: m.penalty != null ? (acc += m.penalty) : acc }));
  }, [data]);
  if (!data) return <div className="empty">불러오는 중…</div>;
  if (!rows.length) return <div className="empty">아직 지표가 없습니다. Unity에서 /api/runs/{run.id}/metrics 로 보내면 나타납니다.</div>;
  return (
    <div className="minis">
      <DailyChart data={rows} dataKey="cum_penalty" title="누적 벌점" unit="점" />
      <DailyChart data={rows} dataKey="blocks_in_yard" title="적치장 블록 수" unit="개" />
      <DailyChart data={rows} dataKey="utilization" title="적치장 이용률 (%)" unit="%" fmt={(v) => Math.round(v * 100)} />
      <DailyChart data={rows} dataKey="rehandles" title="막힘 이동 횟수" unit="회" />
    </div>
  );
}

// 실험 4가지 비교 — 지표마다 막대 차트 1개, 색 = 실험 종류
function CompareBar({ rows, dataKey, title, unit, fmt = (v) => v.toLocaleString() }) {
  const data = rows.filter((r) => r[dataKey] != null);
  return (
    <div className="mini">
      <h4>{title}</h4>
      {data.length ? (
        <ResponsiveContainer width="100%" height={180}>
          <BarChart data={data} margin={{ top: 16, right: 8, bottom: 0, left: -8 }} barCategoryGap="30%">
            {grid}
            <XAxis dataKey="short" {...axis} interval={0} />
            <YAxis {...axis} tickFormatter={fmt} />
            <Tooltip {...tip} cursor={{ fill: "var(--hover)" }} formatter={(v) => [`${fmt(v)}${unit}`, title]} labelFormatter={(_, p) => p?.[0]?.payload?.label} />
            <Bar dataKey={dataKey} radius={[4, 4, 0, 0]} label={{ position: "top", fontSize: 11, fill: "var(--text-primary)", formatter: fmt }}>
              {data.map((r) => <Cell key={r.run_id} fill={r.color} />)}
            </Bar>
          </BarChart>
        </ResponsiveContainer>
      ) : (
        <div className="empty small">데이터 없음</div>
      )}
    </div>
  );
}

function Compare() {
  const { data } = usePoll(api.compare, [], POLL_MS * 2);
  const rows = useMemo(
    () =>
      (data || []).map((r) => {
        const s = strategyOf(r);
        return { ...r, label: `#${r.run_id} ${r.name} · ${s.label}`, short: `#${r.run_id}`, color: s.color, strategy: s.label };
      }),
    [data]
  );
  if (!data) return <div className="empty">불러오는 중…</div>;
  if (!rows.length) return <div className="empty">시뮬레이션이 없습니다.</div>;
  return (
    <>
      <div className="legend">
        {STRATEGIES.map((s) => (
          <span key={s.key}><i style={{ background: s.color }} />{s.label}</span>
        ))}
      </div>
      <div className="minis">
        <CompareBar rows={rows} dataKey="total_penalty" title="총 벌점" unit="점" />
        <CompareBar rows={rows} dataKey="total_rehandles" title="막힘 이동 합계" unit="회" />
        <CompareBar rows={rows} dataKey="avg_utilization" title="평균 이용률 (%)" unit="%" fmt={(v) => (v * 100).toFixed(1)} />
        <CompareBar rows={rows} dataKey="total_distance_m" title="총 운반 거리" unit=" m" fmt={(v) => Math.round(v).toLocaleString()} />
      </div>
      <table className="table">
        <thead>
          <tr>
            <th>#</th><th>이름</th><th>실험</th><th>상태</th><th>일차</th><th>배치</th>
            <th>총 벌점</th><th>임시 적치(블록·일)</th><th>도장 대기</th><th>막힘 이동</th><th>운반 거리(m)</th><th>평균 이용률</th><th>모델 후보 채택률</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.run_id}>
              <td>{r.run_id}</td><td>{r.name}</td>
              <td><i className="dot" style={{ background: r.color }} />{r.strategy}</td>
              <td>{r.status}</td><td>{r.last_sim_day ?? "-"}</td><td>{r.placements}</td>
              <td>{r.total_penalty}</td><td>{r.temp_yard_block_days}</td><td>{r.paint_wait_total}</td>
              <td>{r.total_rehandles}</td><td>{Math.round(r.total_distance_m).toLocaleString()}</td>
              <td>{r.avg_utilization != null ? `${(r.avg_utilization * 100).toFixed(1)}%` : "-"}</td>
              <td>{r.candidate_pick_rate != null ? `${(r.candidate_pick_rate * 100).toFixed(0)}%` : "-"}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}

export default function MetricsView({ run }) {
  return (
    <>
      <section className="card">
        <h3>일별 지표 <small>{run ? `#${run.id} ${run.name}` : "시뮬레이션을 고르세요"}</small></h3>
        {run && <RunDaily run={run} />}
      </section>
      <section className="card">
        <h3>실험 비교 <small>칸·면적 배치 × 기존 규칙·우리 알고리즘</small></h3>
        <Compare />
      </section>
    </>
  );
}
