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
};

export const POLL_MS = Number(import.meta.env.VITE_POLL_MS || 3000);
