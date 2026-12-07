import mysql from 'mysql2/promise';
import { createApp } from './app.js';

const pool = mysql.createPool({
  host: process.env.DB_HOST ?? '127.0.0.1',
  port: Number(process.env.MYSQL_PORT ?? 3306),
  user: process.env.MYSQL_USER,
  password: process.env.MYSQL_PASSWORD,
  database: process.env.MYSQL_DATABASE,
  // MySQL 8.4 기본 인증(caching_sha2_password)은 TLS 없는 연결에서 이 옵션이 있어야 로그인된다.
  // shortcut: 같은 서버 안의 Docker 내부망에서만 안전하다, DB를 다른 서버로 옮기면 이 줄 대신 ssl(인증서 검증)을 쓴다.
  allowPublicKeyRetrieval: true,
});

const port = Number(process.env.PORT ?? 3000);
const server = createApp(pool).listen(port, () => {
  console.log(`http://localhost:${port} 에서 실행 중`);
});

// 이 처리가 없으면 컨테이너의 node는 SIGTERM을 무시해서 docker stop이 10초를 기다린다.
process.on('SIGTERM', () => server.close(() => pool.end()));
