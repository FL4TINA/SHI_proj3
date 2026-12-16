using System.Collections.Generic;
using UnityEngine;

// ─────────────────────────────────────────────────────────────────────────────
//  야적장 자리 고르기 · 면적 배치 (2026-12-16 마스터 명세 7장)
//   - 칸 배치: 정해진 칸 40개 중 하나 (막힘 없음)
//   - 면적 배치: 칸을 합친 배치 구역 (서 6,510 · 동1 4,650 · 동2 7,068 · 임시 2,356 m²) 안 어디든, 0° 또는 90°.
//     블록 사방 0.5 m 여유 (블록 사이 1 m). 통로 쪽으로 곧게 나가는 길(블록 폭 + 여유)에 다른 블록이 있으면 막힘
//   - 자리를 고르는 쪽은 IYardSpotChooser 하나로 감쌈 → 팀 알고리즘이 오면 이것만 바꿔 끼움
// ─────────────────────────────────────────────────────────────────────────────

/// <summary>자리를 고를 블록 정보</summary>
public class YardChoiceContext
{
    public float Now;                 // 시뮬레이션 초
    public float Due;                 // 반출 시각 (초). 계획이 없으면 무한대
    public float LengthM, WidthM;     // 블록 길이(긴 변) · 폭
    public int SizeClass;             // 0 작은 · 1 중간 · 2 큰
    public bool AreaMode;
}

/// <summary>자리 후보 하나 (칸 배치 = 빈 칸, 면적 배치 = 놓을 수 있는 자리)</summary>
public class YardCandidate
{
    public int Slot = -1;             // 칸 배치: SiteRoutes.YardSlots 번호
    public int Strip = -1;            // 면적 배치: 배치 구역 번호 (YardArea.Strips)
    public Rect Foot;                 // 면적 배치: 여유 0.5 m 포함 자리 (x, z)
    public bool Turned;               // 면적 배치: 90° (길이가 통로 방향)
    public string YardCode;           // W · E1 · E2 · T
    public bool Temp;                 // 임시 야적장
    public float DistIn, DistOut;     // 길 그래프 거리 m: 출발지 → 자리 (통로 앞) / 자리 → 반출 목적지
    public float Depth;               // 통로에서 자리 안쪽 변까지 m (클수록 안쪽)
    public float Left;                // 자리 왼쪽 x (작을수록 왼쪽)
    public int BlockedBy;             // 넣을 때 먼저 빼야 하는 앞 블록 수
    public int WillBlock;             // 이 자리에 두면 꺼낼 때 막히게 되는 안쪽 블록 수
    public int WillBlockEarlier;      // 그중 반출이 이 블록보다 이른 블록 수 (곧 다시 옮겨야 함)
    public float SizeMismatch;        // 크기 등급과 야적장 등급이 다른 단계 수
}

/// <summary>자리 고르기. 후보 목록에서 하나를 고르고 번호를 돌려줌 (−1 = 안 놓음)</summary>
public interface IYardSpotChooser
{
    string Name { get; }
    int Choose(YardChoiceContext ctx, IReadOnlyList<YardCandidate> cands);
}

/// <summary>
/// 면적 배치 단순 규칙 (명세 7장 「구석부터 채우기」, 실험 3): 반출 시각 · 막힘을 보지 않음.
/// 야적장은 왕복 거리가 짧은 순, 그 안에서는 통로에서 가장 먼 안쪽부터, 깊이가 같으면 왼쪽부터. 통로와 직각(0°)을 먼저, 없으면 90°.
/// 정규 3곳에 자리가 없을 때만 임시
/// </summary>
public class CornerFirstChooser : IYardSpotChooser
{
    public string Name => "구석부터 채우기";
    public int Choose(YardChoiceContext ctx, IReadOnlyList<YardCandidate> cands)
    {
        // 야적장마다 왕복 거리 (그 야적장 후보 중 가장 짧은 값)
        var trip = new Dictionary<string, float>();
        foreach (var c in cands)
        {
            float d = c.DistIn + c.DistOut;
            if (!trip.TryGetValue(c.YardCode, out float o) || d < o) trip[c.YardCode] = d;
        }
        int best = -1;
        for (int i = 0; i < cands.Count; i++)
        {
            if (best < 0 || Better(cands[i], cands[best])) best = i;
        }
        return best;

        bool Better(YardCandidate a, YardCandidate b)
        {
            if (a.Temp != b.Temp) return !a.Temp;
            if (a.YardCode != b.YardCode) return trip[a.YardCode] < trip[b.YardCode];
            if (a.Turned != b.Turned) return !a.Turned;
            if (Mathf.Abs(a.Depth - b.Depth) > 0.01f) return a.Depth > b.Depth;
            return a.Left < b.Left;
        }
    }
}

/// <summary>
/// 「우리 알고리즘」 자리 (실험 2 · 4). 지금은 임시 점수 규칙: 점수 = 운반 거리 + 막힘 벌점 + 반출 시각 맞춤 + 크기 등급 벌점, 가장 낮은 후보.
/// TODO(팀 확정): 팀 알고리즘이 오면 이 클래스를 바꿔 끼운다 (ShipyardSim.OurChooser)
/// </summary>
public class TempScoreChooser : IYardSpotChooser
{
    public string Name => "우리 알고리즘 (임시 점수)";
    public float RelocateCost = 400f;      // 넣을 때 앞 블록 하나 빼기 (m 환산)
    public float BlockEarlierCost = 600f;  // 반출이 이른 안쪽 블록을 막음 (곧 다시 옮김)
    public float BlockLaterCost = 60f;     // 반출이 늦은 안쪽 블록을 막음
    public float MismatchCost = 300f;
    public float TempCost = 100000f;       // 정규 3곳에 자리가 없을 때만 임시
    public float Horizon = 3f * 86400f;    // 반출까지 남은 시간 기준 (이보다 멀면 「늦게 나감」)
    public int Choose(YardChoiceContext ctx, IReadOnlyList<YardCandidate> cands)
    {
        // 반출이 곧이면 반출 길이 짧고 통로 가까운 자리, 멀면 안쪽 · 반출 길이 긴 자리도 괜찮음
        float u = float.IsInfinity(ctx.Due) ? 0.5f : Mathf.Clamp01((ctx.Due - ctx.Now) / Horizon);
        int best = -1;
        float bestS = float.MaxValue;
        for (int i = 0; i < cands.Count; i++)
        {
            var c = cands[i];
            float s = c.DistIn + c.DistOut * (1.5f - u)
                + c.BlockedBy * RelocateCost
                + c.WillBlockEarlier * BlockEarlierCost + (c.WillBlock - c.WillBlockEarlier) * BlockLaterCost
                + c.SizeMismatch * MismatchCost
                + (c.Temp ? TempCost : 0f);
            if (ctx.AreaMode) s -= (u - 0.5f) * c.Depth * 4f;   // 오래 둘 블록은 안쪽, 곧 나갈 블록은 통로 쪽
            if (s < bestS) { bestS = s; best = i; }
        }
        return best;
    }
}

/// <summary>면적 배치 구역 · 놓인 자리 · 막힘 계산 (순수 C#)</summary>
public class YardArea
{
    public const float Margin = 0.5f;   // 블록 사방 여유 (블록 사이 1 m)

    public class Strip
    {
        public int Zone;                 // SiteRoutes.YardZones 번호
        public string YardCode;
        public Rect R;                   // x · z
        public bool AisleNorth;          // 통로가 북쪽(+z)
        public float AisleEdge => AisleNorth ? R.yMax : R.yMin;
        public float LaneZ;              // 통로 가운데 z
        public float LaneW;              // 통로 폭
        public readonly List<int> Slots = new();   // 이 구역을 이룬 칸 (트랜스포터가 설 통로 노드 찾기)
        public readonly List<Spot> Spots = new();
    }

    public class Spot
    {
        public Strip S;
        public Rect Foot;                // 여유 포함
        public bool Turned;
        public object Owner;             // 놓인 블록 (또는 예약)
        public float Due = float.PositiveInfinity;
    }

    public readonly List<Strip> Strips = new();
    public float TotalArea;

    public static YardArea Build()
    {
        var a = new YardArea();
        var slots = SiteRoutes.YardSlots;
        var order = new List<int>();
        for (int i = 0; i < slots.Count; i++) order.Add(i);
        order.Sort((p, q) =>
        {
            var sp = slots[p]; var sq = slots[q];
            if (sp.Zone != sq.Zone) return sp.Zone.CompareTo(sq.Zone);
            if (Mathf.Abs(sp.Pos.z - sq.Pos.z) > 0.01f) return sp.Pos.z.CompareTo(sq.Pos.z);
            if (sp.Yaw != sq.Yaw) return sp.Yaw.CompareTo(sq.Yaw);
            return sp.Pos.x.CompareTo(sq.Pos.x);
        });
        Strip cur = null;
        float prevX = 0f;
        foreach (int i in order)
        {
            var s = slots[i];
            string code = ShipyardSiteLayout.YardCodeOfSlot(s.Name);
            var st = System.Array.Find(ShipyardSiteLayout.Stations, x => x.Code == code);
            float pitch = st.YardMaxBlockWidth + ShipyardSiteLayout.BlockGap;
            float depth = BlockCatalog.MaxLength + ShipyardSiteLayout.BlockGap;
            bool north = Mathf.Abs(Mathf.DeltaAngle(s.Yaw, 180f)) < 1f;
            var r = new Rect(s.Pos.x - pitch / 2f, s.Pos.z - depth / 2f, pitch, depth);
            bool join = cur != null && cur.Zone == s.Zone && Mathf.Abs(cur.R.center.y - s.Pos.z) < 0.01f && cur.AisleNorth == north
                && Mathf.Abs(s.Pos.x - prevX - pitch) < 0.05f;
            if (!join)
            {
                cur = new Strip { Zone = s.Zone, YardCode = code, R = r, AisleNorth = north, LaneW = st.YardAisleWidth };
                cur.LaneZ = north ? r.yMax + st.YardAisleWidth / 2f : r.yMin - st.YardAisleWidth / 2f;
                foreach (var n in SiteRoutes.Graph.Neighbors(s.Node))
                    if (SiteRoutes.Graph.Pos.TryGetValue(n, out var lp)) { cur.LaneZ = lp.y; break; }
                a.Strips.Add(cur);
            }
            else cur.R = Rect.MinMaxRect(cur.R.xMin, cur.R.yMin, r.xMax, cur.R.yMax);
            cur.Slots.Add(i);
            prevX = s.Pos.x;
        }
        foreach (var s in a.Strips) a.TotalArea += s.R.width * s.R.height;
        return a;
    }

    public float AreaOf(string yardCode)
    {
        float t = 0f;
        foreach (var s in Strips) if (s.YardCode == yardCode) t += s.R.width * s.R.height;
        return t;
    }

    public float UsedArea
    {
        get { float t = 0f; foreach (var s in Strips) foreach (var p in s.Spots) t += p.Foot.width * p.Foot.height; return t; }
    }

    static bool Overlap(Rect a, Rect b) =>
        a.xMin < b.xMax - 0.01f && b.xMin < a.xMax - 0.01f && a.yMin < b.yMax - 0.01f && b.yMin < a.yMax - 0.01f;

    /// <summary>자리 크기 (여유 포함): 0° = 길이가 통로와 직각 (z), 90° = 길이가 통로 방향 (x)</summary>
    public static Vector2 FootSize(float length, float width, bool turned) =>
        turned ? new Vector2(length + 2f * Margin, width + 2f * Margin) : new Vector2(width + 2f * Margin, length + 2f * Margin);

    /// <summary>foot에서 통로까지 곧게 나가는 길 (자리 폭 그대로)</summary>
    public static Rect Corridor(Strip s, Rect foot) =>
        s.AisleNorth ? Rect.MinMaxRect(foot.xMin, foot.yMax, foot.xMax, s.R.yMax) : Rect.MinMaxRect(foot.xMin, s.R.yMin, foot.xMax, foot.yMin);

    /// <summary>foot을 넣거나 꺼낼 때 먼저 빼야 하는 앞 블록들 (통로에 가까운 것부터). 앞 블록이 막혀 있으면 그 앞 블록도</summary>
    public List<Spot> Blockers(Strip s, Rect foot, Spot self)
    {
        var list = new List<Spot>();
        var todo = new Queue<Rect>();
        todo.Enqueue(foot);
        while (todo.Count > 0)
        {
            var c = Corridor(s, todo.Dequeue());
            if (c.height <= 0.01f) continue;
            foreach (var p in s.Spots)
            {
                if (p == self || list.Contains(p) || !Overlap(c, p.Foot)) continue;
                list.Add(p);
                todo.Enqueue(p.Foot);
            }
        }
        list.Sort((p, q) => Dist(s, p.Foot).CompareTo(Dist(s, q.Foot)));
        return list;
    }

    /// <summary>통로에서 자리의 통로 쪽 변까지</summary>
    public static float Dist(Strip s, Rect foot) => s.AisleNorth ? s.R.yMax - foot.yMax : foot.yMin - s.R.yMin;

    /// <summary>이 자리에 두면 막히게 되는 안쪽 블록들 (그 블록들의 통로 길에 이 자리가 걸림)</summary>
    public List<Spot> WouldBlock(Strip s, Rect foot)
    {
        var list = new List<Spot>();
        foreach (var p in s.Spots) if (Overlap(Corridor(s, p.Foot), foot)) list.Add(p);
        return list;
    }

    /// <summary>한 구역 · 방향에서 놓을 수 있는 자리 후보 (아래-왼쪽 채우기 방식: 구역 모서리와 놓인 자리 변에 붙인 점만)</summary>
    public List<Rect> Free(Strip s, float length, float width, bool turned)
    {
        var size = FootSize(length, width, turned);
        var res = new List<Rect>();
        if (size.x > s.R.width + 0.01f || size.y > s.R.height + 0.01f) return res;
        var xs = new List<float> { s.R.xMin, s.R.xMax - size.x };
        var zs = new List<float> { s.R.yMin, s.R.yMax - size.y };
        foreach (var p in s.Spots)
        {
            xs.Add(p.Foot.xMax); xs.Add(p.Foot.xMin - size.x);
            zs.Add(p.Foot.yMax); zs.Add(p.Foot.yMin - size.y);
        }
        foreach (float x in xs)
        {
            if (x < s.R.xMin - 0.01f || x + size.x > s.R.xMax + 0.01f) continue;
            foreach (float z in zs)
            {
                if (z < s.R.yMin - 0.01f || z + size.y > s.R.yMax + 0.01f) continue;
                var f = new Rect(x, z, size.x, size.y);
                bool hit = false;
                foreach (var p in s.Spots) if (Overlap(p.Foot, f)) { hit = true; break; }
                if (hit) continue;
                bool dup = false;
                foreach (var q in res) if (Mathf.Abs(q.x - f.x) < 0.01f && Mathf.Abs(q.y - f.y) < 0.01f) { dup = true; break; }
                if (!dup) res.Add(f);
            }
        }
        return res;
    }

    /// <summary>
    /// 앞 블록을 비켜 둘 통로 위 자리 (가운데 x, z): 안쪽 블록이 지나갈 길(corridor x 범위)과 차가 설 자리를 피해 통로를 따라 옆으로.
    /// k번째로 빼는 블록일수록 더 멀리. 길이를 통로 방향으로 돌려 놓는다
    /// </summary>
    public static Vector2 Aside(Strip s, Rect corridor, float length, int k, Rect yard)
    {
        float half = length / 2f + Margin;
        float off = half + k * (length + 2f * Margin);
        float xr = corridor.xMax + off, xl = corridor.xMin - off;
        float x = xr + half <= yard.xMax ? xr : xl - half >= yard.xMin ? xl : xr;
        return new Vector2(x, s.LaneZ);
    }
}
