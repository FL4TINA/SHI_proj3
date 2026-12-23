import { useState } from "react";
import vision from "../data/yardPhotos.json";
import {
  BLOCKS, DAY, METHODS, YARD_NAMES, blockRect, center, groupSpots, methodOf, photoState, recommend, simulationState, sizeError, upcomingBlocks,
} from "../lib/yard";
import DayBar from "./DayBar";
import YardMap, { Spot } from "./YardMap";

const TYPED = -1; // 입고 예정 블록이 아니라 직접 입력한 크기

function queued(i, day) {
  const [, L, B, due] = BLOCKS[i];
  return { i, L, B, due: Math.max(1, Math.round(due / DAY - day)) };
}

async function copyText(text) {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    // http 주소로 열면 clipboard API가 없다
    const area = document.createElement("textarea");
    area.value = text;
    document.body.append(area);
    area.select();
    const ok = document.execCommand("copy");
    area.remove();
    return ok;
  }
}

function PhotoMap({ photo, spots, method, onPick }) {
  const k = 1 / photo.metersPerPixel;
  return (
    <div className="photo">
      <img src={photo.image} alt={`${photo.yard} 드론 사진`} />
      <svg viewBox="0 0 1024 1024" role="group" aria-label="모델이 찾은 블록과 추천 자리">
        {photo.blocks.map((points, i) => <polygon key={i} points={points.join(" ")} />)}
        {spots.map((s) => {
          const r = blockRect(s);
          return (
            <Spot key={s.methods[0]} k={7} x={(r.x - photo.origin.x) * k} y={(photo.origin.z - r.z) * k} w={r.w * k} h={r.h * k}
              spot={s} method={method} onPick={onPick} />
          );
        })}
      </svg>
    </div>
  );
}

function NumberField({ label, unit, ...input }) {
  return (
    <label className="number">
      {label}
      <span className="field"><input type="number" {...input} />{unit}</span>
    </label>
  );
}

export default function FindView({ method, setMethod, day, setDay }) {
  const [source, setSource] = useState("sim");
  const [photoIndex, setPhotoIndex] = useState(0);
  const [edited, setEdited] = useState(null); // 이 날짜(또는 사진)에서 고치거나 고른 블록
  const [copied, setCopied] = useState(null); // { text, ok }

  const isPhoto = source === "photo";
  const photo = vision.photos[photoIndex];
  const queue = upcomingBlocks(day);

  // 날짜나 상태를 바꾸면 고친 값은 버리고 기본 블록으로 돌아간다
  const scope = isPhoto ? "photo" : day;
  const initial = isPhoto ? { i: TYPED, L: 17.6, B: 13.7, due: 20 } : queue.length ? queued(queue[0], day) : { i: TYPED, L: "", B: "", due: "" };
  const form = edited?.scope === scope ? edited : initial;
  const edit = (next) => setEdited({ ...form, ...next, scope });
  const type = (key) => (e) => edit({ i: TYPED, [key]: e.target.value });

  const now = day * DAY;
  const size = { L: Number(form.L), B: Number(form.B), due: Number(form.due) };
  const error = sizeError(size);
  const scene = isPhoto ? photoState(photo) : simulationState(day);
  const due = form.i === TYPED ? now + size.due * DAY : BLOCKS[form.i][3];
  const results = error ? {} : recommend({ L: size.L, B: size.B, due }, scene, now);
  const spots = groupSpots(results);
  // 고른 방식의 자리가 겹친 점선 위에 보이도록 마지막에 그린다
  const drawn = [...spots].sort((a, b) => a.methods.includes(method) - b.methods.includes(method));

  const mine = results[method];
  const coords = mine && center(mine).map((n) => n.toFixed(1));
  const copy = mine && `${methodOf(method).name}: x=${coords[0]}, z=${coords[1]}, 회전=${mine.rot ? 90 : 0}도, 블록=${size.L}x${size.B}m`;

  return (
    <>
      <section className="card">
        <div className="card-head">
          <div className="segments">
            <button aria-pressed={!isPhoto} onClick={() => setSource("sim")}>시뮬레이션</button>
            <button aria-pressed={isPhoto} onClick={() => setSource("photo")}>드론 사진</button>
          </div>
          {isPhoto ? (
            <div className="segments">
              {vision.photos.map((p, i) => (
                <button key={p.id} aria-pressed={i === photoIndex} title={p.file} onClick={() => setPhotoIndex(i)}>사진 {i + 1}</button>
              ))}
            </div>
          ) : (
            <span className="muted">같은 적치 상태에서 배치 방식만 바꿔 비교합니다</span>
          )}
        </div>
        {!isPhoto && <DayBar day={day} setDay={setDay} />}
      </section>

      <div className="with-panel">
        <section className="card">
          {isPhoto ? (
            <>
              <h3>{photo.yard} <small>{photo.file} · 예시 사진</small></h3>
              <PhotoMap photo={photo} spots={drawn} method={method} onPick={setMethod} />
            </>
          ) : (
            <>
              <h3>추천 자리 <small>적치 중 {scene.blocks.length}개 · 재현 계산</small></h3>
              <YardMap blocks={scene.blocks} t={now} spots={drawn} method={method} onPick={setMethod} />
            </>
          )}
          <div className="legend">
            <span><i style={{ background: "var(--accent)" }} />선택한 방식의 자리</span>
            <span><i className="dashed" />다른 방식의 자리</span>
            <span><i style={{ background: isPhoto ? "var(--series-1)" : "#c9c3b8" }} />{isPhoto ? "모델이 찾은 블록" : "놓인 블록"}</span>
          </div>
        </section>

        <section className="card">
          <h3>놓을 블록</h3>
          {!isPhoto && (
            <select className="field" aria-label="입고 예정 블록" value={form.i}
              onChange={(e) => {
                const i = Number(e.target.value);
                edit(i === TYPED ? { i } : queued(i, day));
              }}>
              {queue.map((i) => <option key={i} value={i}>{BLOCKS[i][0]} · {BLOCKS[i][1]} × {BLOCKS[i][2]} m</option>)}
              <option value={TYPED}>직접 입력</option>
            </select>
          )}
          <div className="numbers">
            <NumberField label="길이" unit="m" min={5} max={24} step={0.1} value={form.L} onChange={type("L")} />
            <NumberField label="폭" unit="m" min={5} max={20} step={0.1} value={form.B} onChange={type("B")} />
            {!isPhoto && <NumberField label="반출까지" unit="일" min={1} step={1} value={form.due} onChange={type("due")} />}
          </div>
          <p className="error" role="alert">{error}</p>

          {!error && (
            <>
              <h3>{spots.length ? `방식 6가지, 서로 다른 자리 ${spots.length}곳` : "놓을 자리가 없습니다"}</h3>
              {METHODS.map((m, i) => {
                const r = results[m.key];
                const [x, z] = r ? center(r) : [];
                return (
                  <button key={m.key} className="method" aria-pressed={m.key === method} onClick={() => setMethod(m.key)}>
                    <i>{i + 1}</i>
                    <span>
                      <b>{m.name}</b>
                      <small>
                        {r
                          ? `${YARD_NAMES[r.yard]} · x ${x.toFixed(1)}, z ${z.toFixed(1)} · 왕복 ${Math.round(r.in + r.out)} m`
                          : isPhoto ? "이 사진에는 자리 없음" : "자리 없음 · 대기"}
                      </small>
                    </span>
                  </button>
                );
              })}
            </>
          )}
          <button className="primary wide" disabled={!mine} onClick={async () => setCopied({ text: copy, ok: await copyText(copy) })}>
            {copy && copied?.text === copy ? (copied.ok ? "복사했습니다" : "복사하지 못했습니다") : "선택한 자리 좌표 복사"}
          </button>
          {isPhoto && <p className="caution">크레인 아래에 블록이 가려져 있을 수 있습니다. 사진으로 확인하세요.</p>}
        </section>
      </div>
    </>
  );
}
