// 실행: node src/lib/yard.check.mjs — 작업 지시서의 완료 기준 숫자 확인
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { BLOCKS, DAY, center, dayStat, groupSpots, photoState, recommend, simulationState, sizeError, upcomingBlocks } from "./yard.js";

const s = dayStat("slot_proposed", 271);
assert.deepEqual([s.count, Math.round(s.use), s.temp, s.wait], [30, 37, 0, 0]);

const [, L, B, due] = BLOCKS[upcomingBlocks(271).find((i) => BLOCKS[i][0] === "B0555")];
assert.deepEqual([L, B], [9.1, 8.2]);
const r = recommend({ L, B, due }, simulationState(271), 271 * DAY);
assert.equal(groupSpots(r).length, 6);
assert.deepEqual(center(r.slot_proposed).map((n) => n.toFixed(1)), ["-210.0", "297.0"]);
assert.deepEqual(center(r.slot_round).map((n) => n.toFixed(1)), ["267.5", "200.5"]);

const { photos } = JSON.parse(readFileSync(new URL("../data/yardPhotos.json", import.meta.url)));
assert.equal(groupSpots(recommend({ L: 17.6, B: 13.7, due: 20 * DAY }, photoState(photos[0]), 0)).length, 3);

assert.ok(sizeError({ L: 24, B: 21, due: 20 }));
assert.equal(sizeError({ L: 9.1, B: 8.2, due: 20 }), "");
console.log("완료 기준 숫자 일치");
