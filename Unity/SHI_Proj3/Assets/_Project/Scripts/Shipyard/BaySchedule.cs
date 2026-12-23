using System.Collections.Generic;
using UnityEngine;

/// <summary>블록 하나의 결정: 어느 작업장, 어디에, 어느 방향으로, 언제 넣고 언제 빼는지</summary>
public struct BlockPlacement
{
    public int Block, Bay, X, Y, Orient;
    public int Entry, Exit;            // 작업장을 [Entry, Exit) 동안 차지
    public bool Placed => Bay >= 0;

    /// <summary>위에서 본 블록 전체 자리 (작업장 좌표)</summary>
    public Rect Footprint(ShipyardProblemDto p) => Offset(BlockGeometry.UnionBounds(BlockGeometry.LocalLayers(p.blocks[Block], Orient)), X, Y);

    public static Rect Offset(Rect r, float x, float y) => new(r.x + x, r.y + y, r.width, r.height);
}

/// <summary>풀이 전체 + 지표. 대시보드·게임 정산이 같은 값을 보도록 지표 계산은 여기 한 곳</summary>
public class BaySchedule
{
    public readonly ShipyardProblemDto Problem;
    public readonly BlockPlacement[] Placements;   // 블록 번호 순

    float[] baseArea;

    public BaySchedule(ShipyardProblemDto problem, BlockPlacement[] placements)
    {
        Problem = problem;
        Placements = placements;
    }

    public int LastDay
    {
        get { int d = 0; foreach (var p in Placements) if (p.Placed) d = Mathf.Max(d, p.Exit); return d; }
    }

    public int Unplaced { get { int n = 0; foreach (var p in Placements) if (!p.Placed) n++; return n; } }

    // ───────────── 목적 함수 (대회 정의, 작을수록 좋음) ─────────────

    /// <summary>Z1 지연일 합: Σ max(0, EXIT − due)</summary>
    public int TotalTardiness
    {
        get
        {
            int t = 0;
            foreach (var p in Placements) if (p.Placed) t += Mathf.Max(0, p.Exit - Problem.blocks[p.Block].due_date);
            return t;
        }
    }

    public int Tardiness(int block) => Placements[block].Placed ? Mathf.Max(0, Placements[block].Exit - Problem.blocks[block].due_date) : 0;

    /// <summary>
    /// Z2 작업량 불균형: 작업장마다 u_j × 작업량 합, 그중 최대 − 최소.
    /// u_j = 작업장 평균 넓이 / 그 작업장 넓이 (넓은 작업장은 같은 작업량이어도 덜 붐빈다)
    /// </summary>
    public float WorkloadImbalance
    {
        get
        {
            var bays = Problem.bays;
            if (bays.Length < 2) return 0f;
            float avg = 0f;
            foreach (var b in bays) avg += b.width * b.height;
            avg /= bays.Length;
            var load = new float[bays.Length];
            foreach (var p in Placements) if (p.Placed) load[p.Bay] += Problem.blocks[p.Block].workload;
            float min = float.MaxValue, max = float.MinValue;
            for (int j = 0; j < bays.Length; j++)
            {
                float v = avg / (bays[j].width * bays[j].height) * load[j];
                min = Mathf.Min(min, v);
                max = Mathf.Max(max, v);
            }
            return max - min;
        }
    }

    /// <summary>Z3 선호도 손실: Σ (그 블록의 최고 선호 − 배정된 작업장 선호)</summary>
    public int PreferenceLoss
    {
        get
        {
            int s = 0;
            foreach (var p in Placements)
            {
                if (!p.Placed) continue;
                var pref = Problem.blocks[p.Block].bay_preferences;
                int best = int.MinValue;
                foreach (int v in pref) best = Mathf.Max(best, v);
                s += best - pref[p.Bay];
            }
            return s;
        }
    }

    public float Objective
    {
        get
        {
            var w = Problem.weights ?? new ObjectiveWeights { w1 = 1, w2 = 1, w3 = 1 };
            return w.w1 * TotalTardiness + w.w2 * WorkloadImbalance + w.w3 * PreferenceLoss;
        }
    }

    /// <summary>이 날 작업장 j에 있는 블록 수</summary>
    public int CountInBay(int bay, int day)
    {
        int n = 0;
        foreach (var p in Placements) if (p.Placed && p.Bay == bay && p.Entry <= day && day < p.Exit) n++;
        return n;
    }

    /// <summary>
    /// 이 날 작업장 바닥 점유율: 들어 있는 블록 맨 아래 층 넓이 합 / 작업장 넓이
    /// </summary>
    public float FloorUse(int bay, int day)
    {
        if (baseArea == null)   // 블록마다 맨 아래 층 넓이 (한 번만 계산, 화면이 매 프레임 묻는다)
        {
            baseArea = new float[Placements.Length];
            foreach (var p in Placements)
            {
                if (!p.Placed) continue;
                var layers = BlockGeometry.LocalLayers(Problem.blocks[p.Block], p.Orient);
                if (layers.Length > 0) baseArea[p.Block] = Mathf.Abs(BlockGeometry.SignedArea(layers[0]));
            }
        }
        float area = 0f;
        foreach (var p in Placements)
            if (p.Placed && p.Bay == bay && p.Entry <= day && day < p.Exit) area += baseArea[p.Block];
        var b = Problem.bays[bay];
        return area / (b.width * b.height);
    }

    // ───────────── 검사 (보수적: 외접 사각형) ─────────────

    /// <summary>
    /// 규칙 위반 목록. 외접 사각형으로만 보므로 실제 다각형은 안 겹치는데 겹친다고 할 수 있다 (풀이가 이 검사를 통과하면 대회 규칙도 통과).
    /// 층끼리 끼워 맞춘 배치(위에서 보면 겹침)는 여기서 위반으로 나온다 → 그런 풀이는 대회 검사 도구로 다시 본다
    /// </summary>
    public List<string> Violations()
    {
        var list = new List<string>();
        for (int i = 0; i < Placements.Length; i++)
        {
            var p = Placements[i];
            var b = Problem.blocks[i];
            if (!p.Placed) { list.Add($"블록 {i}: 배정 안 됨"); continue; }
            if (p.Entry < b.release_time) list.Add($"블록 {i}: 들어올 수 있는 날({b.release_time}) 전에 넣음");
            if (p.Exit - p.Entry < b.processing_time) list.Add($"블록 {i}: 작업 일수 부족");
            Rect f = p.Footprint(Problem);
            var bay = Problem.bays[p.Bay];
            if (f.xMin < -1e-4f || f.yMin < -1e-4f || f.xMax > bay.width + 1e-4f || f.yMax > bay.height + 1e-4f)
                list.Add($"블록 {i}: 작업장 {p.Bay} 밖으로 나감");
            for (int k = i + 1; k < Placements.Length; k++)
            {
                var q = Placements[k];
                if (!q.Placed || q.Bay != p.Bay || q.Entry >= p.Exit || p.Entry >= q.Exit) continue;
                if (Overlaps(f, q.Footprint(Problem))) list.Add($"블록 {i}·{k}: 작업장 {p.Bay}에서 겹침 (외접 사각형)");
            }
        }
        return list;
    }

    /// <summary>안쪽이 겹치나 (변이 닿는 건 괜찮음, 대회 규칙과 같음)</summary>
    public static bool Overlaps(Rect a, Rect b) =>
        a.xMin < b.xMax - 1e-4f && b.xMin < a.xMax - 1e-4f && a.yMin < b.yMax - 1e-4f && b.yMin < a.yMax - 1e-4f;

    /// <summary>원본 풀이 형식으로 (날짜별 EXIT 먼저, 그다음 ENTRY)</summary>
    public ShipyardSolutionDto ToSolution()
    {
        var days = new SortedDictionary<int, (List<BayOperationDto> exits, List<BayOperationDto> entries)>();
        (List<BayOperationDto>, List<BayOperationDto>) Day(int d)
        {
            if (!days.TryGetValue(d, out var v)) days[d] = v = (new List<BayOperationDto>(), new List<BayOperationDto>());
            return v;
        }
        foreach (var p in Placements)
        {
            if (!p.Placed) continue;
            Day(p.Entry).Item2.Add(new BayOperationDto { type = "ENTRY", block_id = p.Block, bay_id = p.Bay, x = p.X, y = p.Y, orient_idx = p.Orient });
            Day(p.Exit).Item1.Add(new BayOperationDto { type = "EXIT", block_id = p.Block, bay_id = p.Bay });
        }
        var sol = new ShipyardSolutionDto();
        foreach (var kv in days)
        {
            var ops = new List<BayOperationDto>(kv.Value.exits);
            ops.AddRange(kv.Value.entries);
            sol.operations[kv.Key.ToString()] = ops;
        }
        return sol;
    }
}
