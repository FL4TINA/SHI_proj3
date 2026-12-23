import { useState } from "react";
import { BLOCKS, DAY, YARD_NAMES, ZONES, activeBlocks, center, dateOf, dayStat, methodOf, weekEvents } from "../lib/yard";
import DayBar from "./DayBar";
import YardMap, { DUE_COLORS } from "./YardMap";

const inDays = (sec) => `${(sec / DAY).toFixed(1)}일`;
const yardName = (r) => YARD_NAMES[ZONES[r.zone].yard];

function BlockInfo({ block }) {
  if (!block)
    return (
      <>
        <h3>블록 정보</h3>
        <p className="muted">배치도에서 블록을 누르면 크기, 위치, 반출 일정이 나옵니다.</p>
      </>
    );
  const [id, length, width] = BLOCKS[block.i];
  const [x, z] = center(block);
  const late = block.done - block.due;
  return (
    <>
      <h3>{id}</h3>
      <dl className="info">
        <dt>크기</dt><dd>{length} × {width} m</dd>
        <dt>위치</dt><dd>{yardName(block)}</dd>
        <dt>Unity 좌표</dt><dd>x {x.toFixed(1)}, z {z.toFixed(1)}</dd>
        <dt>입고</dt><dd>{dateOf(block.start / DAY)}</dd>
        <dt>반출 시작</dt><dd>{dateOf(block.take / DAY)}</dd>
        <dt>인계 목표</dt><dd>{dateOf(block.due / DAY)}</dd>
        <dt>납기</dt><dd>{late > 0 ? `${inDays(late)} 지연` : "지킴"}</dd>
        <dt>자리 대기</dt><dd>{block.wait ? inDays(block.wait) : "없음"}</dd>
      </dl>
    </>
  );
}

function WeekTable({ method, day }) {
  const events = weekEvents(method, day);
  const count = (kind) => events.filter((e) => e.kind === kind).length;
  return (
    <section className="card">
      <h3>앞으로 7일 작업 <small>입고 {count("입고")}건 · 반출 {count("반출")}건 · 재현 계산</small></h3>
      {events.length ? (
        <div className="scroll week" tabIndex={0} role="region" aria-label="앞으로 7일 작업 표">
          <table className="table">
            <thead>
              <tr><th>날짜</th><th>작업</th><th>블록</th><th>크기</th><th>적치장</th><th>자리 대기</th></tr>
            </thead>
            <tbody>
              {events.map(({ at, kind, r }) => (
                <tr key={`${kind}${r.i}`}>
                  <td>{dateOf(at / DAY)}</td><td>{kind}</td><td>{BLOCKS[r.i][0]}</td>
                  <td>{BLOCKS[r.i][1]} × {BLOCKS[r.i][2]} m</td><td>{yardName(r)}</td>
                  <td>{kind === "입고" && r.wait ? inDays(r.wait) : "-"}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        <div className="empty">예정된 작업이 없습니다.</div>
      )}
    </section>
  );
}

export default function ResultsView({ method, day, setDay }) {
  const [selected, setSelected] = useState(null);
  const t = day * DAY;
  const blocks = activeBlocks(method, t);
  const stat = dayStat(method, day);
  return (
    <>
      <section className="card"><DayBar day={day} setDay={setDay} /></section>
      <div className="with-panel">
        <section className="card">
          <div className="card-head">
            <h3>적치 현황 <small>{methodOf(method).name} · 재현 계산</small></h3>
            <div className="stats">
              <span>정규 사용률 <b>{stat.use.toFixed(0)}%</b></span>
              <span>적치 블록 <b>{stat.count}</b></span>
              <span>임시 <b>{stat.temp}</b></span>
              <span>자리 대기 <b>{stat.wait}</b></span>
            </div>
          </div>
          <YardMap blocks={blocks} t={t} selected={selected} onSelect={setSelected} />
          <div className="legend">
            {DUE_COLORS.map((c) => <span key={c.label}><i style={{ background: c.color }} />{c.label}</span>)}
          </div>
        </section>
        <section className="card"><BlockInfo block={blocks.find((q) => q.i === selected)} /></section>
      </div>
      <WeekTable method={method} day={day} />
    </>
  );
}
