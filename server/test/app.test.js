import test from 'node:test';
import assert from 'node:assert/strict';
import { once } from 'node:events';
import { createApp } from '../src/app.js';

const okPool = { query: async () => [[{ 1: 1 }]] };
const deadPool = { query: async () => { throw new Error('ECONNREFUSED'); } };

async function get(pool, path) {
  const server = createApp(pool).listen(0);
  await once(server, 'listening');
  try {
    const res = await fetch(`http://127.0.0.1:${server.address().port}${path}`);
    return { status: res.status, text: await res.text() };
  } finally {
    server.close();
  }
}

test('health: DB가 응답하면 200', async () => {
  const res = await get(okPool, '/api/health');
  assert.equal(res.status, 200);
  assert.deepEqual(JSON.parse(res.text), { status: 'ok' });
});

test('health: DB가 죽어 있으면 503', async () => {
  const res = await get(deadPool, '/api/health');
  assert.equal(res.status, 503);
  assert.equal(JSON.parse(res.text).status, 'error');
});

test('public 폴더의 파일을 내준다', async () => {
  const res = await get(okPool, '/');
  assert.equal(res.status, 200);
  assert.match(res.text, /<!doctype html>/i);
});

test('없는 API 경로는 404', async () => {
  const res = await get(okPool, '/api/none');
  assert.equal(res.status, 404);
});
