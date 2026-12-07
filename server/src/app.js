import express from 'express';
import { fileURLToPath } from 'node:url';

const publicDir = fileURLToPath(new URL('../public', import.meta.url));

export function createApp(pool) {
  const app = express();
  app.use(express.json());

  app.get('/api/health', async (req, res) => {
    try {
      await pool.query('SELECT 1');
      res.json({ status: 'ok' });
    } catch (err) {
      console.error('DB 연결 실패:', err.message);
      res.status(503).json({ status: 'error', message: 'database unavailable' });
    }
  });

  // 새 API는 여기에 app.get('/api/...') 형태로 추가한다.

  app.use(express.static(publicDir));

  return app;
}
