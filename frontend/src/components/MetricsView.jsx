import { useMemo, useState } from "react";
import { CartesianGrid, Line, LineChart, ReferenceLine, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts";
import unity from "../data/unityResults.json";
import { LAST_DAY, METHODS, dailySeries, dateOf, methodOf } from "../lib/yard";

const axis = { stroke: "var(--text-secondary)", fontSize: 11, tickLine: false };
const TICKS = Array.from({ length: 7 }, (_, i) => 1 + i * 180);
const METRICS = [
  { key: "use", name: "정규 사용률", unit: "%" },
  { key: "temp", name: "임시 적치 블록", unit: "개" },
  { key: "wait", name: "자리 대기 블록", unit: "개" },
];

// 순위·납기 지연·보상 점수는 Unity 결과만 쓴다 (재현 계산과 섞지 않음)
function Scoreboard({ method, setMethod }) {
  const rank = unity.rows.findIndex((r) => r.method === method);
  const mine = unity.rows[rank];
  return (
    <section className="card">
      <div className="card-head">
        <h3>배치 방식 성적 <small>Unity 43칸 · 2,200블록 · 정상 운영</small></h3>
        <div className="stats">
          <span>순위 <b>{rank + 1}위</b></span>
          <span>납기 지연 <b>{mine.lateBlocks}개</b></span>
          <span>보상 점수 <b>{mine.reward.toFixed(4)}</b></span>
        </div>
      </div>
      <div className="scroll" tabIndex={0} role="region" aria-label="배치 방식 성적표">
        <table className="table">
          <thead>
            <tr><th>순위</th><th>배치 방식</th><th>구분</th><th>납기 지연 블록</th><th>보상 점수 (1에 가까울수록 좋음)</th></tr>
          </thead>
          <tbody>
            {unity.rows.map((r, i) => (
              <tr key={r.method} className={r.method === method ? "on" : ""}>
                <td>{i + 1}</td>
                <td><button className="name" aria-pressed={r.method === method} onClick={() => setMethod(r.method)}>{r.name}</button></td>
                <td>{r.type}</td>
                <td>{r.lateBlocks}개</td>
                <td><div className="score"><i style={{ width: r.reward * 160 }} />{r.reward.toFixed(4)}</div></td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p className="muted">납기 지연이 적은 순서로 먼저 정하고, 같으면 보상 점수로 정합니다.</p>
    </section>
  );
}

function DailyChart({ method, day, setDay, openResults }) {
  const [metric, setMetric] = useState(METRICS[0]);
  const [picked, setPicked] = useState("slot_near");
  const other = picked === method ? METHODS.find((m) => m.key !== method).key : picked;

  const data = useMemo(() => {
    const b = dailySeries(other);
    return dailySeries(method).map((a, i) => ({ day: a.day, a: a[metric.key], b: b[i][metric.key] }));
  }, [method, other, metric]);
  const fmt = (v) => `${v.toFixed(0)}${metric.unit}`;
  const avg = (k) => `${(data.reduce((s, d) => s + d[k], 0) / data.length).toFixed(1)}${metric.unit}`;
  const today = data[day - 1];

  // Recharts의 onClick은 직전에 가리킨 날짜를 줘서(터치에서 한 박자 늦음) 누른 위치로 직접 계산한다
  const pickDay = (e) => {
    const plot = e.currentTarget.querySelector(".recharts-cartesian-grid").getBoundingClientRect();
    const picked = Math.round(1 + ((e.clientX - plot.left) / plot.width) * (LAST_DAY - 1));
    setDay(Math.min(LAST_DAY, Math.max(1, picked)));
  };

  return (
    <section className="card">
      <div className="card-head">
        <h3>일별 지표 <small>재현 계산</small></h3>
        <div className="tools">
          <div className="segments">
            {METRICS.map((m) => (
              <button key={m.key} aria-pressed={m === metric} onClick={() => setMetric(m)}>{m.name}</button>
            ))}
          </div>
          <select className="field" aria-label="비교할 방식" value={other} onChange={(e) => setPicked(e.target.value)}>
            {METHODS.filter((m) => m.key !== method).map((m) => <option key={m.key} value={m.key}>{m.name}</option>)}
          </select>
        </div>
      </div>
      <div className="legend">
        <span><i style={{ background: "var(--accent)" }} />{methodOf(method).name} · 평균 {avg("a")}</span>
        <span><i style={{ background: "var(--series-1)" }} />{methodOf(other).name} · 평균 {avg("b")}</span>
      </div>
      <div className="daily-chart" onClick={pickDay}>
        <ResponsiveContainer width="100%" height={250}>
          <LineChart data={data} margin={{ top: 6, right: 12, bottom: 0, left: -8 }}>
            <CartesianGrid stroke="var(--grid)" vertical={false} />
            <XAxis dataKey="day" type="number" domain={[1, LAST_DAY]} ticks={TICKS} tickFormatter={(d) => dateOf(d).slice(2, 7)} {...axis} />
            <YAxis allowDecimals={false} {...axis} />
            <Tooltip
              contentStyle={{ background: "var(--surface-1)", border: "1px solid var(--border)", borderRadius: 8, fontSize: 12 }}
              formatter={(v, name) => [fmt(v), name]} labelFormatter={(d) => `${d}일차 · ${dateOf(d)}`} />
            <Line dataKey="b" name={methodOf(other).name} stroke="var(--series-1)" strokeWidth={1.5} dot={false} isAnimationActive={false} />
            <Line dataKey="a" name={methodOf(method).name} stroke="var(--accent)" strokeWidth={2} dot={false} isAnimationActive={false} />
            <ReferenceLine x={day} stroke="var(--text-primary)" strokeDasharray="3 3" />
          </LineChart>
        </ResponsiveContainer>
      </div>
      <div className="card-head day-pick">
        <span className="muted">{day}일차 ({dateOf(day)}): {methodOf(method).name} {fmt(today.a)} / {methodOf(other).name} {fmt(today.b)}</span>
        <button className="primary" onClick={openResults}>이 날 배치 보기</button>
      </div>
    </section>
  );
}

export default function MetricsView({ method, setMethod, day, setDay, openResults }) {
  return (
    <>
      <Scoreboard method={method} setMethod={setMethod} />
      <DailyChart method={method} day={day} setDay={setDay} openResults={openResults} />
    </>
  );
}
