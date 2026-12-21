// 대시보드 → FastAPI. 개발 중엔 Vite가, 빌드본에선 nginx가 /api 를 백엔드로 넘김.
const BASE = import.meta.env.VITE_API_BASE || "";

async function get(path) {
  const res = await fetch(`${BASE}${path}`);
  if (!res.ok) throw new Error(`${res.status} ${path}`);
  return res.json();
}

export const api = {
  health: () => get("/api/health"),
  model: () => get("/api/model"),
  runs: () => get("/api/runs"),
  placements: (runId, onDay) =>
    get(`/api/runs/${runId}/placements${onDay != null ? `?on_day=${onDay}` : ""}`),
  metrics: (runId) => get(`/api/runs/${runId}/metrics`),
  predictions: (runId, limit = 10) => get(`/api/predictions?run_id=${runId}&limit=${limit}`),
  compare: () => get("/api/compare"),
  imageUrl: (predId) => `${BASE}/api/predictions/${predId}/image`,
};

export const STRATEGIES = [
  { key: "grid:baseline", label: "칸 배치 + 기존 규칙", color: "var(--series-1)" },
  { key: "grid:ours", label: "칸 배치 + 우리 알고리즘", color: "var(--series-2)" },
  { key: "area:baseline", label: "면적 배치 + 단순 규칙", color: "var(--series-3)" },
  { key: "area:ours", label: "면적 배치 + 우리 알고리즘", color: "var(--series-4)" },
];

export function strategyOf(run) {
  return STRATEGIES.find((s) => s.key === `${run.placement_mode}:${run.rule}`) ?? STRATEGIES[0];
}

export const POLL_MS = Number(import.meta.env.VITE_POLL_MS || 3000);
