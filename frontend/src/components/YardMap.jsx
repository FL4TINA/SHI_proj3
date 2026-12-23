import { BLOCKS, DAY, METHODS, YARD_NAMES, ZONES, blockRect } from "../lib/yard";
import { cellOf } from "../lib/placementRules";

// 크기와 방위는 그대로 두고 적치장 사이 간격만 줄인다: 그림 x = Unity x + dx, 그림 y = dy − Unity z
const SHIFT = { W: [266.5, 382], E1: [136, 382], E2: [-22, 374], T: [131, 239] };
const at = (yard, x, z) => [x + SHIFT[yard][0], SHIFT[yard][1] - z];

export const DUE_COLORS = [
  { max: 7, color: "#c2521b", label: "7일 안에 반출" },
  { max: 30, color: "#f0a070", label: "30일 안에 반출" },
  { max: Infinity, color: "#c9c3b8", label: "그 이후" },
];

// 추천 자리 하나. k = 그림 단위 배율 (배치도 1, 사진 7)
export function Spot({ x, y, w, h, spot, method, onPick, k = 1 }) {
  const on = spot.methods.includes(method);
  const label = spot.methods.map((key) => METHODS.findIndex((m) => m.key === key) + 1).join("·");
  return (
    <g className={`spot ${on ? "on" : ""}`} onClick={() => onPick(spot.methods[0])}>
      <rect x={x} y={y} width={w} height={h} rx={k / 2} strokeWidth={(on ? 1.3 : 0.8) * k} strokeDasharray={on ? undefined : `${2 * k} ${1.2 * k}`} />
      <text x={x + w / 2} y={y + h / 2} fontSize={Math.min(5.4 * k, (1.5 * w) / spot.methods.length)}>{label}</text>
    </g>
  );
}

// blocks는 activeBlocks()의 결과. onSelect가 있으면 블록을 눌러 고를 수 있고 남은 날에 따라 색을 칠한다
export default function YardMap({ blocks, t, selected, onSelect, spots = [], method, onPick }) {
  return (
    <svg className="yard-map" viewBox="0 -6 290 212" role="group" aria-label="적치장 배치도, 위쪽이 북쪽">
      {Object.keys(YARD_NAMES).map((yard) => {
        const zones = ZONES.filter((z) => z.yard === yard);
        const [x, y] = at(yard, Math.min(...zones.map((z) => z.x)), Math.max(...zones.map((z) => z.z2)));
        return <text key={yard} className="yard-name" x={x} y={y - 2}>{YARD_NAMES[yard]}</text>;
      })}
      {ZONES.map((z, i) => {
        const [x, y] = at(z.yard, z.x, z.z2);
        const cell = cellOf(z.yard) / 100;
        return (
          <g key={i} className="zone">
            <rect x={x} y={y} width={z.x2 - z.x} height={z.z2 - z.z} />
            {Array.from({ length: z.n - 1 }, (_, j) => (
              <line key={j} x1={x + (j + 1) * cell} x2={x + (j + 1) * cell} y1={y} y2={y + z.z2 - z.z} />
            ))}
          </g>
        );
      })}
      {blocks.map((q) => {
        const r = blockRect(q);
        const [x, y] = at(ZONES[q.zone].yard, r.x, r.z);
        const [id, length, width] = BLOCKS[q.i];
        const days = (q.take - t) / DAY;
        const title = `${id} · ${length} × ${width} m · 반출 ${Math.ceil(days)}일 뒤`;
        const pick = onSelect && {
          role: "button", tabIndex: 0, "aria-label": title, "aria-pressed": selected === q.i,
          onClick: () => onSelect(q.i),
          onKeyDown: (e) => {
            if (e.key !== "Enter" && e.key !== " ") return;
            e.preventDefault();
            onSelect(q.i);
          },
        };
        return (
          <rect key={q.i} className="block" x={x} y={y} width={r.w} height={r.h} rx={0.5}
            fill={onSelect ? DUE_COLORS.find((c) => days <= c.max).color : DUE_COLORS[2].color} {...pick}>
            <title>{title}</title>
          </rect>
        );
      })}
      {spots.map((s) => {
        const r = blockRect(s);
        const [x, y] = at(s.yard, r.x, r.z);
        return <Spot key={s.methods[0]} x={x} y={y} w={r.w} h={r.h} spot={s} method={method} onPick={onPick} />;
      })}
    </svg>
  );
}
