import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// 개발 중: npm run dev → http://localhost:5173
// /api 요청은 Docker의 FastAPI(localhost:8000)로 넘김
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      "/api": { target: process.env.API_TARGET || "http://localhost:8000", changeOrigin: true },
    },
  },
});
