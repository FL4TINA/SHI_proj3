using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 임시 "엔진": 대회 baseline과 같은 생각(EDD + 아래 왼쪽 놓기)의 탐욕 배치. 팀 알고리즘이 나오면 그 풀이 JSON을 대신 읽는다.
///
/// 1. 반출 목표일(due_date)이 이른 블록부터 (같으면 들어올 수 있는 날이 이른 것)
/// 2. 들어올 수 있는 날부터 하루씩 늦추며, 그날 넣어서 작업 일수만큼 둘 자리가 있는 첫날에 넣는다 → 지연을 줄인다
/// 3. 같은 날 후보가 여럿이면: 선호 점수가 높은 작업장 → 그 안에서 아래(y 작은) → 왼쪽(x 작은)
///    후보 자리 = (0, 0)과 이미 놓인 블록 외접 사각형의 오른쪽·위쪽 변이 만드는 모서리 (대회 baseline의 candidate points)
/// 4. 빼는 날 = 넣은 날 + 작업 일수 (블록 전체 외접 사각형끼리 안 겹치게 놓으므로 크레인이 늘 위로 들고 나갈 수 있다)
///
/// 보수적인 단순화: 층마다 다른 모양을 끼워 맞추지 않고 블록 전체 외접 사각형으로만 본다 → 늘 규칙을 지키지만 자리를 덜 쓴다.
/// </summary>
public static class GreedyBaySolver
{
    // TODO(팀 확정) 탐색 한도: 들어올 수 있는 날부터 이만큼까지 늦춰 본다
    public const int MaxDelayDays = 400;

    public static BaySchedule Solve(ShipyardProblemDto problem)
    {
        int n = problem.blocks.Length;
        var placements = new BlockPlacement[n];
        for (int i = 0; i < n; i++) placements[i] = new BlockPlacement { Block = i, Bay = -1 };

        // 방향마다 외접 사각형 (기준점 (0, 0) 기준)
        var bounds = new Rect[n][];
        for (int i = 0; i < n; i++)
        {
            var b = problem.blocks[i];
            bounds[i] = new Rect[b.shape.Length];
            for (int o = 0; o < b.shape.Length; o++) bounds[i][o] = BlockGeometry.UnionBounds(BlockGeometry.LocalLayers(b, o));
        }

        var order = new List<int>();
        for (int i = 0; i < n; i++) order.Add(i);
        order.Sort((a, c) =>
        {
            var ba = problem.blocks[a]; var bc = problem.blocks[c];
            return ba.due_date != bc.due_date ? ba.due_date.CompareTo(bc.due_date) : ba.release_time.CompareTo(bc.release_time);
        });

        var placed = new List<(int bay, Rect rect, int entry, int exit)>();
        foreach (int i in order)
        {
            var blk = problem.blocks[i];
            var bays = new List<int>();
            for (int j = 0; j < problem.bays.Length; j++) bays.Add(j);
            bays.Sort((a, c) => Pref(blk, c).CompareTo(Pref(blk, a)));   // 선호 높은 작업장 먼저

            for (int day = blk.release_time; day <= blk.release_time + MaxDelayDays && !placements[i].Placed; day++)
            {
                int exit = day + blk.processing_time;
                foreach (int j in bays)
                {
                    // 그 기간에 이 작업장에 있는 블록들
                    var busy = new List<Rect>();
                    foreach (var q in placed) if (q.bay == j && q.entry < exit && day < q.exit) busy.Add(q.rect);
                    if (TryPlace(problem.bays[j], bounds[i], busy, out int x, out int y, out int orient))
                    {
                        placements[i] = new BlockPlacement { Block = i, Bay = j, X = x, Y = y, Orient = orient, Entry = day, Exit = exit };
                        placed.Add((j, BlockPlacement.Offset(bounds[i][orient], x, y), day, exit));
                        break;
                    }
                }
            }
        }
        return new BaySchedule(problem, placements);
    }

    static int Pref(BlockDto b, int bay) => b.bay_preferences != null && bay < b.bay_preferences.Length ? b.bay_preferences[bay] : 0;

    /// <summary>아래 → 왼쪽 순으로 첫 빈 자리. 위치는 정수 (대회 규칙: 기준점 좌표는 정수)</summary>
    static bool TryPlace(BayDto bay, Rect[] orientBounds, List<Rect> busy, out int bestX, out int bestY, out int bestO)
    {
        bestX = bestY = bestO = -1;
        var xs = new SortedSet<float> { 0f };
        var ys = new SortedSet<float> { 0f };
        foreach (var r in busy) { xs.Add(r.xMax); ys.Add(r.yMax); }

        for (int o = 0; o < orientBounds.Length; o++)
        {
            Rect local = orientBounds[o];
            foreach (float cy in ys)
                foreach (float cx in xs)
                {
                    // 외접 사각형 왼쪽 아래가 (cx, cy) 이상이 되는 가장 작은 정수 기준점
                    int x = Mathf.CeilToInt(cx - local.xMin - 1e-4f), y = Mathf.CeilToInt(cy - local.yMin - 1e-4f);
                    Rect r = BlockPlacement.Offset(local, x, y);
                    if (r.xMin < -1e-4f || r.yMin < -1e-4f || r.xMax > bay.width + 1e-4f || r.yMax > bay.height + 1e-4f) continue;
                    bool hit = false;
                    foreach (var b in busy) if (BaySchedule.Overlaps(r, b)) { hit = true; break; }
                    if (hit) continue;
                    if (bestO < 0 || y < bestY || (y == bestY && x < bestX)) { bestX = x; bestY = y; bestO = o; }
                    break;   // 이 줄(cy)에서는 가장 왼쪽 것이 최선
                }
        }
        return bestO >= 0;
    }
}
