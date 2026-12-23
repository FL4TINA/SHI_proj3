// 저장된 재현 기록(placements.json)에서 날짜별 적치 상태와 추천 자리를 계산한다. 길이는 cm, 시간은 초.
import DATA from "../data/placements.json" with { type: "json" };
import { choose, yardOrder } from "./placementRules.js";

export const { zones: ZONES, blocks: BLOCKS, runs: RUNS } = DATA;
export const DAY = 86400;
export const LAST_DAY = 1130;
export const YARD_NAMES = { W: "서쪽", E1: "동쪽 1", E2: "동쪽 2", T: "임시" };

// 순서가 곧 화면에 쓰는 번호
export const METHODS = [
  { key: "slot_proposed", name: "큰 블록 자리 보존", desc: "폭 14 m 이하 블록은 동쪽 2를 마지막에 쓰고, 오가는 거리가 짧은 칸을 고릅니다." },
  { key: "area_back", name: "제안 면적 배치", desc: "먼저 나갈 블록을 막지 않으면서 새로 쓰는 폭이 가장 적은 곳을 고릅니다." },
  { key: "slot_round", name: "왕복 거리 최소화", desc: "입고와 출고 거리의 합이 가장 짧은 칸을 고릅니다." },
  { key: "slot_due", name: "납기 우선", desc: "반출까지 15일 이하면 출고, 아니면 입고 거리가 짧은 칸을 고릅니다." },
  { key: "slot_near", name: "가까운 칸 우선", desc: "입고 거리가 가장 짧은 칸을 고릅니다." },
  { key: "area_corner", name: "모서리 우선", desc: "뒷벽 구석부터 차례로 채웁니다." },
];
export const methodOf = (key) => METHODS.find((m) => m.key === key);

// 빈자리 찾기는 방식끼리 공정하게 비교하도록 항상 이 기록의 적치 상태를 쓴다
const BASE = "slot_proposed";
const ORDER = yardOrder(ZONES);

export const dateOf = (day) => new Date(Date.UTC(2023, 0, 1 + Math.floor(day))).toISOString().slice(0, 10).replaceAll("-", ".");

const toRecord = ([i, zone, u, v, w, h, slot, start, take, done, wait]) => ({ i, zone, u, v, w, h, slot, start, take, done, wait, due: BLOCKS[i][3] });

export const activeBlocks = (method, t) => RUNS[method].filter((r) => r[7] <= t && r[8] > t).map(toRecord);

// 구역 안 좌표(cm) → Unity 좌표(m)
export function world(zone, u, v) {
  const z = ZONES[zone];
  return [z.x + u / 100, z.side === "N" ? z.z + v / 100 : z.z2 - v / 100];
}
export const center = (q) => world(q.zone, q.u + q.w / 2, q.v + q.h / 2);

// 사방 0.5 m 여유를 뺀 실제 블록 사각형. x, z는 북서쪽 모서리 (m)
export function blockRect(q) {
  const a = world(q.zone, q.u + 50, q.v + 50);
  const b = world(q.zone, q.u + q.w - 50, q.v + q.h - 50);
  return { x: a[0], z: Math.max(a[1], b[1]), w: (q.w - 100) / 100, h: (q.h - 100) / 100 };
}

const REGULAR_AREA = ZONES.filter((z) => z.yard !== "T").reduce((s, z) => s + (z.x2 - z.x) * (z.z2 - z.z), 0);

export function dayStat(method, day) {
  const t = day * DAY;
  let area = 0, count = 0, temp = 0, wait = 0;
  for (const [i, zone, , , , , , start, take, , waited] of RUNS[method]) {
    if (start <= t && take > t) {
      count++;
      if (ZONES[zone].yard === "T") temp++;
      else area += BLOCKS[i][1] * BLOCKS[i][2];
    } else if (waited > 0 && start - waited <= t && start > t) wait++;
  }
  return { day, use: (100 * area) / REGULAR_AREA, count, temp, wait };
}

const seriesCache = {};
export const dailySeries = (method) =>
  (seriesCache[method] ??= Array.from({ length: LAST_DAY }, (_, i) => dayStat(method, i + 1)));

export function weekEvents(method, day) {
  const from = day * DAY, to = from + 7 * DAY;
  return RUNS[method]
    .map(toRecord)
    .flatMap((r) => [{ at: r.start, kind: "입고", r }, { at: r.take, kind: "반출", r }])
    .filter((e) => e.at >= from && e.at < to)
    .sort((a, b) => a.at - b.at);
}

export const upcomingBlocks = (day) => RUNS[BASE].filter((r) => r[7] > day * DAY).slice(0, 8).map((r) => r[0]);

export function simulationState(day) {
  const blocks = activeBlocks(BASE, day * DAY);
  return { blocks, state: ZONES.map((_, i) => blocks.filter((q) => q.zone === i)), opt: { order: ORDER } };
}

// 사진 한 장(1024 px)에서 모델이 찾은 블록 → 구역별 상태. 앞뒤가 온전히 보이는 서쪽 구역에서만 찾는다
export function photoState(photo) {
  const { origin, metersPerPixel: k } = photo;
  const size = 1024 * k;
  const state = ZONES.map(() => []);
  const limits = {};
  ZONES.forEach((z, i) => {
    if (z.yard !== "W" || z.z < origin.z - size - 0.15 || z.z2 > origin.z + 0.15) return;
    limits[i] = [Math.max(0, Math.ceil((origin.x - z.x) * 100)), Math.min(z.n * 1500, Math.floor((origin.x + size - z.x) * 100))];
    for (const poly of photo.blocks) {
      const xs = poly.map((p) => origin.x + p[0] * k), zs = poly.map((p) => origin.z - p[1] * k);
      if (Math.max(...zs) <= z.z || Math.min(...zs) >= z.z2) continue;
      // 블록 여유 0.5 m + 검출 오차 0.2 m
      const x0 = Math.min(...xs) - 0.7, x1 = Math.max(...xs) + 0.7;
      const a = Math.max(z.z, Math.min(...zs) - 0.7), b = Math.min(z.z2, Math.max(...zs) + 0.7);
      const v = z.side === "N" ? a - z.z : z.z2 - b;
      // 사진으로는 반출 날짜를 알 수 없어 아주 늦게 나가는 것으로 둔다
      state[i].push({ u: Math.round((x0 - z.x) * 100), v: Math.round(v * 100), w: Math.round((x1 - x0) * 100), h: Math.round((b - a) * 100), slot: -1, due: 1e12 });
    }
  });
  return { state, opt: { order: ORDER, only: Object.keys(limits).map(Number), limit: (i) => limits[i] } };
}

// 6가지 방식의 추천: { 방식: 자리 | null }
export const recommend = (block, { state, opt }, now) =>
  Object.fromEntries(METHODS.map((m) => [m.key, choose(m.key, block, state, ZONES, now, opt)]));

// 같은 자리를 고른 방식끼리 묶는다
export function groupSpots(results) {
  const spots = [];
  for (const { key } of METHODS) {
    const r = results[key];
    if (!r) continue;
    const same = spots.find((s) => s.zone === r.zone && Math.abs(s.u - r.u) < 30 && Math.abs(s.v - r.v) < 30 && s.w === r.w);
    if (same) same.methods.push(key);
    else spots.push({ ...r, methods: [key] });
  }
  return spots;
}

export function sizeError({ L, B, due }) {
  if (!L || !B || !due) return "값을 모두 입력하세요.";
  if (B > 20) return "폭은 20 m까지 가능합니다.";
  if (L > 24 || L < 5 || B < 5) return "길이는 5~24 m, 폭은 5 m 이상이어야 합니다.";
  if (B > L) return "길이가 폭보다 길어야 합니다.";
  if (due < 1) return "반출까지 남은 날은 1일 이상이어야 합니다.";
  return "";
}
