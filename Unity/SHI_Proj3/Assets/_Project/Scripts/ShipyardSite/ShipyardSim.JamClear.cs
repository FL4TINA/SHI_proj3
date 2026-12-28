using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 엉킴 풀기 (JamClear, 2026-12-23 팀 요청: v0.7 42회에서 교착이 난 3곳의 차량 제어만 수정).
///  세 곳(도장장 앞길 · 북쪽 도로 · 서쪽 야적장 통로) 모두 비켜 준 차가 같은 자리로 돌아와 다시 마주치기를 반복했다.
///  jamAfter초 넘게 한자리(jamRadius m 안)에서 못 벗어나면 한 대를 골라, 다른 차들이 앞으로 갈 길에서 완전히 벗어난 자리까지
///  앞뒤 주행 + 제자리 회전만으로(옆걸음 없음, 놓인 블록 · 다른 차와 안 겹치게) 빼 두고, 그 차들이 지나간 뒤 온 길을 되짚어 돌아와 이어 간다.
///  평소 주행 · 배치 알고리즘 · 일정에는 끼어들지 않는다 (엉킴이 없으면 아무 일도 안 함)
/// </summary>
public partial class ShipyardSim
{
    [Tooltip("엉킴 풀기: 오래 못 벗어난 차 한 대를 다른 차들 길 밖으로 빼 둠 (일괄 실행에서 켬)")]
    [SerializeField] bool jamClear = false;
    public static int JamClearOverride = -1;
    public bool JamClear => JamClearOverride >= 0 ? JamClearOverride == 1 : jamClear;
    public int JamClears, JamNoEscape, JamFreshPaths;
    public float JamHoldSec;

    const float jamAfter = 600f, jamRadius = 60f, jamEvery = 60f, jamCooldown = 180f, jamHoldMax = 3600f;
    const float jamMargin = 0.35f, jamStep = 2f, jamReach = 200f;
    const int jamMaxPops = 30000;

    class DriveRef { public List<Vector3> Wp; public List<string> Path; public int I; }
    class Pose { public Vector3 P; public float Yaw; public float Sweep; }   // Sweep = 앞 자세에서 이 자세로 도는 각도 (부호 있음, 0 = 이동)
    class Clearing { public readonly List<Pose> Poses = new(); public readonly List<SiteTransporter> For = new(); }

    readonly Dictionary<SiteTransporter, DriveRef> driveOf = new();       // 달리는 차 → 남은 길
    readonly Dictionary<SiteTransporter, int> driveSeq = new();
    readonly Dictionary<SiteTransporter, Clearing> clearPending = new();
    readonly HashSet<SiteTransporter> clearing = new(), clearBack = new();   // 빼는 중 · 돌아오는 중
    readonly Dictionary<SiteTransporter, (Vector3 At, float T, int Seq)> jamAnchor = new();
    float jamClock, jamWait;

    void DriveStarted(SiteTransporter t) { if (JamClear) driveSeq[t] = (driveSeq.TryGetValue(t, out var n) ? n : 0) + 1; }
    void DriveNote(SiteTransporter t, List<Vector3> wp, List<string> path, int i)
    {
        if (!JamClear) return;
        if (!driveOf.TryGetValue(t, out var d)) driveOf[t] = d = new DriveRef();
        d.Wp = wp; d.Path = path; d.I = i;
    }
    void DriveEnded(SiteTransporter t) { if (JamClear) { driveOf.Remove(t); freshPending.Remove(t); freshMust.Remove(t); } }
    bool ClearPending(SiteTransporter t) => JamClear && clearPending.ContainsKey(t);

    readonly HashSet<SiteTransporter> freshPending = new(), freshMust = new();
    readonly Dictionary<SiteTransporter, int> freshAt = new();

    void LeaveWait(SiteTransporter t, string state) { nodeWait.Remove(t); standQueue.Remove(t); ReleaseWideHolds(t); stuck.Remove(t); blockedBy.Remove(t); t.State = state; }

    /// <summary>지금 서 있는 길(간선)의 두 끝 중 목적지까지 짧은 쪽으로 새 길을 찾음. save = 지금 남은 길보다 짧은 거리 m</summary>
    bool FindFresh(SiteTransporter t, List<string> path, List<Vector3> wp, int i, out List<string> alt, out float save)
    {
        alt = null; save = 0f;
        var G = SiteRoutes.Graph;
        string goal = path[path.Count - 1];
        Vector2 q = new(t.Root.position.x, t.Root.position.z);
        string ea = null, eb = null; float bd = 8f;
        foreach (var a in G.Pos.Keys)
            foreach (var b in G.Neighbors(a))
            {
                if (string.CompareOrdinal(a, b) > 0 || !G.Pos.ContainsKey(b)) continue;
                Vector2 pa = G.Pos[a], ab = G.Pos[b] - pa; float l2 = ab.sqrMagnitude;
                if (l2 < 1f) continue;
                float dist = (pa + ab * Mathf.Clamp01(Vector2.Dot(q - pa, ab) / l2) - q).magnitude;
                if (dist < bd - 0.01f) { bd = dist; ea = a; eb = b; }
            }
        if (ea == null) return false;
        float best = float.MaxValue;
        foreach (var (from, to) in new[] { (ea, eb), (eb, ea) })
        {
            var p = to == goal ? new List<string> { goal } : G.Path(to, goal);
            if (p == null || p.Count == 0) continue;
            float len = (G.Pos[to] - q).magnitude + G.Length(p);
            if (len >= best) continue;
            best = len; alt = new List<string>(p); alt.Insert(0, from);
        }
        if (alt == null) return false;
        save = Vector3.Distance(t.Root.position, wp[i]) + G.Length(path.GetRange(i, path.Count - i)) - best;
        return true;
    }

    bool FreshPath(SiteTransporter t, ref List<string> path, ref List<Vector3> wp, int i)
    {
        if (!freshPending.Remove(t)) return false;
        bool must = freshMust.Remove(t);   // 비켜 둔 자리에서 바로 출발
        if (!FindFresh(t, path, wp, i, out var alt, out float save) || (!must && save <= 30f)) return false;
        LeaveSegment(t); ReleaseWideHolds(t); segBack.Remove(t);
        t.Node = alt[0]; path = alt; wp = Waypoints(t, path);
        stuck.Remove(t); blockedBy.Remove(t);
        return true;
    }

    // ───────── 엉킴 찾기 ─────────

    void JamWatch()
    {
        if (!JamClear || dt <= 0f) return;
        foreach (var t in rig.Transporters)
        {
            if (!driveOf.ContainsKey(t) || (clearing.Contains(t) && !clearBack.Contains(t))) { jamAnchor.Remove(t); continue; }
            int seq = driveSeq.TryGetValue(t, out var s) ? s : 0;
            Vector3 p = t.Root.position;
            if (!jamAnchor.TryGetValue(t, out var a) || a.Seq != seq || (p - a.At).sqrMagnitude > jamRadius * jamRadius) jamAnchor[t] = (p, 0f, seq);
            else jamAnchor[t] = (a.At, a.T + dt, seq);
        }
        jamWait = Mathf.Max(0f, jamWait - dt);
        jamClock += dt;
        if (jamClock < jamEvery || jamWait > 0f) return;
        jamClock = 0f;

        // 엉킨 차: 오래 못 벗어났고, 막은 차를 따라가도 일하는 중(골리앗 · 싣고 내리기)인 차가 없음
        var jam = new List<SiteTransporter>();
        foreach (var t in rig.Transporters)
            if (jamAnchor.TryGetValue(t, out var a) && a.T >= jamAfter && !working.Contains(t) && !standQueue.Contains(t) && !WaitsForWork(t)) jam.Add(t);
        if (jam.Count == 0) return;
        // 먼저: 막혔을 때 잡은 우회로가 지금 자리에서 다시 찾은 길보다 많이 길면 새 길로 (687일 북쪽 도로: 서쪽이 비었는데 동쪽으로 되돌아가다 뒤차와 마주 봄)
        bool fresh = false;
        foreach (var t in jam)
        {
            if (clearing.Contains(t) || clearPending.ContainsKey(t) || !driveOf.TryGetValue(t, out var d) || d.Path == null) continue;
            int seq = driveSeq.TryGetValue(t, out var sq) ? sq : 0;
            if (freshAt.TryGetValue(t, out var fa) && fa == seq) continue;   // 한 번 달리는 동안 한 번만
            if (FindFresh(t, d.Path, d.Wp, d.I, out _, out float save) && save > 30f) { freshAt[t] = seq; freshPending.Add(t); fresh = true; JamFreshPaths++; LogEv("jam_fresh_path", t, blockedBy.TryGetValue(t, out var fb) ? fb : null, $"{save:0} m shorter"); }
        }
        if (fresh) return;   // 새 길로 다시 보고, 그래도 막히면 다음 차례(1분 뒤)에 한 대를 비킴
        var cands = new List<SiteTransporter>(jam);
        foreach (var t in jam) if (blockedBy.TryGetValue(t, out var b) && b != null && !cands.Contains(b) && !working.Contains(b)) cands.Add(b);

        if (drivable == null) BuildDrivable();
        var lanes = new Dictionary<SiteTransporter, List<Box>>();
        foreach (var o in rig.Transporters) if (driveOf.ContainsKey(o)) lanes[o] = FutureBoxes(o, 300f);
        SiteTransporter pick = null; Clearing best = null; float bestCost = float.MaxValue;
        foreach (var m in rig.Transporters)
        {
            if (!cands.Contains(m) || clearing.Contains(m) || clearPending.ContainsKey(m) || !driveOf.ContainsKey(m)) continue;
            var now = new List<Box>(); BoxesNow(m, now);
            var c = new Clearing();
            foreach (var kv in lanes) if (kv.Key != m && AnyOverlap(now, kv.Value, jamMargin)) c.For.Add(kv.Key);
            if (c.For.Count == 0) continue;   // 이 차가 비켜도 아무도 못 감
            float cost = FindRefuge(m, lanes, c);
            if (cost == float.MaxValue) continue;
            cost += IsWide(m) ? 40f : m.Load != null ? 20f : 0f;
            if (cost < bestCost) { bestCost = cost; best = c; pick = m; }
        }
        jamWait = jamCooldown;
        if (pick == null) { JamNoEscape++; LogEv("jam_no_escape", jam[0], blockedBy.TryGetValue(jam[0], out var jb) ? jb : null, $"{jam.Count} cars"); return; }
        JamClears++;
        clearPending[pick] = best;
        var e = best.Poses[best.Poses.Count - 1];
        LogEv("jam_clear", pick, best.For[0], $"to ({e.P.x:0.0}, {e.P.z:0.0}) yaw {e.Yaw:0} · {best.Poses.Count} steps · for {best.For.Count} cars");
    }

    bool WaitsForWork(SiteTransporter t)
    {
        var c = t;
        for (int k = 0; k < 6; k++)
        {
            if (!blockedBy.TryGetValue(c, out c) || c == null || c == t) return false;
            if (working.Contains(c) || standQueue.Contains(c) || (c.Busy && !driveOf.ContainsKey(c) && !clearing.Contains(c))) return true;
        }
        return false;
    }

    /// <summary>차 o가 앞으로 limit m 동안 쓸고 갈 사각형들 (남은 길을 3 m마다, 꺾는 곳은 15°마다)</summary>
    List<Box> FutureBoxes(SiteTransporter o, float limit)
    {
        var all = new List<Box>(); var one = new List<Box>();
        void Add(Vector3 p, float yaw) { float r = yaw * Mathf.Deg2Rad; BoxesOf(o, new Vector2(p.x, p.z), new Vector2(Mathf.Sin(r), Mathf.Cos(r)), one); all.AddRange(one); }
        var d = driveOf[o];
        Vector3 at = o.Root.position; float y = o.Yaw, gone = 0f;
        Add(at, y);
        for (int k = d.I; k < d.Wp.Count && gone < limit; k++)
        {
            Vector3 v = d.Wp[k] - at; v.y = 0f;
            float len = v.magnitude;
            if (len < 0.5f) continue;
            float want = Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg, dy = Mathf.DeltaAngle(y, want);
            if (Mathf.Abs(dy) > 135f) { want += 180f; dy = Mathf.DeltaAngle(y, want); }
            int n = Mathf.CeilToInt(Mathf.Abs(dy) / 15f), m = Mathf.Max(1, Mathf.CeilToInt(len / 3f));
            for (int s = 1; s <= n; s++) Add(at, y + dy * s / n);
            if (gone < 1f && Mathf.Abs(dy) > 1f) for (int s = 1; s <= m; s++) Add(at + v * (s / (float)m), y);   // 첫 구간은 지금 방향 그대로(되짚어 가기)일 수도 있음
            for (int s = 1; s <= m; s++) Add(at + v * (s / (float)m), want);
            y = want; at = d.Wp[k]; gone += len;
        }
        return all;
    }

    // ───────── 비킬 자리 찾기 (앞뒤 2 m · 제자리 90° 회전, 짧은 길부터) ─────────

    class Node { public Vector3 P; public int Y; public float Cost, Sweep; public int From, Order; }
    readonly List<Box> jamA = new(), jamB = new(), jamNow = new();
    readonly List<Vector2> jamCorners = new();
    List<(Vector2 A, Vector2 B)> jamEdges, jamSpurs;

    float FindRefuge(SiteTransporter t, Dictionary<SiteTransporter, List<Box>> lanes, Clearing plan)
    {
        Vector3 start = t.Root.position; float y0 = t.Yaw;
        int snap = Mathf.RoundToInt(Mathf.Repeat(y0, 360f) / 90f) % 4;
        bool onAxis = Mathf.Abs(Mathf.DeltaAngle(y0, snap * 90f)) < 0.5f;
        float YawOf(int k) => k == 4 || (onAxis && k == snap) ? y0 : k * 90f;

        BoxesNow(t, jamNow);
        BoxesNow(t, boxG0);   // GuardPose가 「지금 이미 겹친 블록」을 빼는 데 씀
        var cars = new List<(List<Box> B, float M)>();
        foreach (var o in rig.Transporters)
        {
            if (o == t || (o.Root.position - start).sqrMagnitude > (jamReach + 60f) * (jamReach + 60f)) continue;
            var l = new List<Box>(); BoxesNow(o, l);
            cars.Add((l, AnyOverlap(jamNow, l, jamMargin) ? 0f : jamMargin));
        }
        // 도장 셀 · 반출대에 놓인 블록 (적치장 칸 블록은 GuardPose가 봄)
        var solids = new List<Box>();
        foreach (var b in Blocks)
        {
            if (b == null || b.Go == null || slotBlock.Contains(b)) continue;
            bool carried = false;
            foreach (var o in rig.Transporters) if (o.Load == b) { carried = true; break; }
            if (carried || (b.T.position - start).sqrMagnitude > jamReach * jamReach) continue;
            var bx = BlockBox(b);
            bool now = false; foreach (var x in jamNow) if (BoxOverlap(x, bx, jamMargin)) { now = true; break; }
            if (!now) solids.Add(bx);
        }
        var others = new List<Box>();
        foreach (var kv in lanes) if (kv.Key != t) others.AddRange(kv.Value);
        float out0 = JamOutside(jamNow);
        bool inSlot = JamOffRoad(start, false);   // 적치 칸 안에서 시작할 때만 칸으로 들어가는 짧은 길을 씀 (칸으로 비키면 그사이 놓인 블록에 갇힘: 902일)

        bool Free(Vector3 p, float yaw, float maxOut)
        {
            float r = yaw * Mathf.Deg2Rad;
            BoxesOf(t, new Vector2(p.x, p.z), new Vector2(Mathf.Sin(r), Mathf.Cos(r)), jamA);
            foreach (var c in cars) if (AnyOverlap(jamA, c.B, c.M)) return false;
            foreach (var s in solids) foreach (var x in jamA) if (BoxOverlap(x, s, jamMargin)) return false;
            if (GuardPose(t, p, yaw)) return false;
            return JamOutside(jamA) <= Mathf.Max(maxOut, out0);
        }

        var nodes = new List<Node> { new Node { P = start, Y = onAxis ? snap : 4, From = -1 } };
        var heap = new List<int>();
        bool Less(int a, int b) => nodes[a].Cost != nodes[b].Cost ? nodes[a].Cost < nodes[b].Cost : nodes[a].Order < nodes[b].Order;
        void Push(int n)
        {
            heap.Add(n); int i = heap.Count - 1;
            while (i > 0 && Less(heap[i], heap[(i - 1) / 2])) { int p = (i - 1) / 2; (heap[i], heap[p]) = (heap[p], heap[i]); i = p; }
        }
        int Pop()
        {
            int top = heap[0], last = heap.Count - 1; heap[0] = heap[last]; heap.RemoveAt(last);
            for (int i = 0; ;)
            {
                int l = i * 2 + 1, r = l + 1, s = i;
                if (l < heap.Count && Less(heap[l], heap[s])) s = l;
                if (r < heap.Count && Less(heap[r], heap[s])) s = r;
                if (s == i) break;
                (heap[i], heap[s]) = (heap[s], heap[i]); i = s;
            }
            return top;
        }
        (int, int, int) Key(Vector3 p, int y) => (Mathf.RoundToInt((p.x - start.x) / jamStep), Mathf.RoundToInt((p.z - start.z) / jamStep), y);
        var done = new HashSet<(int, int, int)>();
        Push(0);
        int pops = 0;
        while (heap.Count > 0 && pops++ < jamMaxPops)
        {
            int cur = Pop(); var n = nodes[cur];
            if (!done.Add(Key(n.P, n.Y))) continue;
            float yaw = YawOf(n.Y);
            {
                float r = yaw * Mathf.Deg2Rad;
                BoxesOf(t, new Vector2(n.P.x, n.P.z), new Vector2(Mathf.Sin(r), Mathf.Cos(r)), jamB);
                if (cur != 0 && !(inSlot && JamOffRoad(n.P, false)) && !AnyOverlap(jamB, others, 1f))
                {
                    for (int k = cur; k >= 0; k = nodes[k].From) plan.Poses.Add(new Pose { P = nodes[k].P, Yaw = YawOf(nodes[k].Y), Sweep = nodes[k].Sweep });
                    plan.Poses.Reverse();
                    return n.Cost;
                }
            }
            Vector3 f = new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw * Mathf.Deg2Rad));
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 p = n.P + f * (s * jamStep);
                if ((p - start).sqrMagnitude > jamReach * jamReach || done.Contains(Key(p, n.Y)) || JamOffRoad(p, inSlot) || !Free(p, yaw, 2.5f)) continue;
                nodes.Add(new Node { P = p, Y = n.Y, From = cur, Cost = n.Cost + jamStep, Order = nodes.Count });
                Push(nodes.Count - 1);
            }
            for (int k = 0; k < 4; k++)
            {
                if (k == n.Y || done.Contains(Key(n.P, k))) continue;
                float d = Mathf.DeltaAngle(yaw, YawOf(k));
                if (Mathf.Abs(d) > 95f) continue;
                int m = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(d) / 3f));
                bool ok = true;
                for (int s = 1; s <= m && ok; s++) ok = Free(n.P, yaw + d * s / m, 6.5f);
                if (!ok) continue;
                nodes.Add(new Node { P = n.P, Y = k, From = cur, Sweep = d, Cost = n.Cost + 20f, Order = nodes.Count });
                Push(nodes.Count - 1);
            }
        }
        return float.MaxValue;
    }

    float JamOutside(List<Box> boxes)
    {
        jamCorners.Clear();
        foreach (var b in boxes) Corners(b, jamCorners);
        float w = 0f;
        foreach (var c in jamCorners) w = Mathf.Max(w, OutsideDist(c));
        return w;
    }

    /// <summary>차 가운데가 길 가운데 선에서 6 m 넘게 벗어남 (공장 안이라도 길 위로만 다님)</summary>
    bool JamOffRoad(Vector3 p, bool spurs)
    {
        if (jamEdges == null)
        {
            jamEdges = new List<(Vector2, Vector2)>(); jamSpurs = new List<(Vector2, Vector2)>();
            var G = SiteRoutes.Graph;
            foreach (var a in G.Pos.Keys) foreach (var b in G.Neighbors(a)) if (G.Pos.ContainsKey(b)) (StandLane(a) != null || StandLane(b) != null ? jamSpurs : jamEdges).Add((G.Pos[a], G.Pos[b]));
        }
        var q = new Vector2(p.x, p.z);
        return !Near(jamEdges) && !(spurs && Near(jamSpurs));
        bool Near(List<(Vector2 A, Vector2 B)> edges)
        {
            foreach (var (a, b) in edges)
            {
                Vector2 ab = b - a; float l2 = ab.sqrMagnitude;
                float u = l2 < 1e-4f ? 0f : Mathf.Clamp01(Vector2.Dot(q - a, ab) / l2);
                if ((a + ab * u - q).sqrMagnitude <= 36f) return true;
            }
            return false;
        }
    }

    // ───────── 빼 두었다가 돌아오기 ─────────

    IEnumerator RunClear(SiteTransporter t)
    {
        var c = clearPending[t];
        clearPending.Remove(t);
        if ((c.Poses[0].P - t.Root.position).sqrMagnitude > 0.25f || Mathf.Abs(Mathf.DeltaAngle(c.Poses[0].Yaw, t.Yaw)) > 1f) yield break;   // 그사이 움직였으면 다음에 다시 찾음
        clearing.Add(t); yielding.Add(t); stuck.Remove(t); blockedBy.Remove(t); yieldNow.Remove(t);
        bool waitedAtNode = nodeWait.TryGetValue(t, out var nodeOf);
        nodeWait.Remove(t);
        LeaveSegment(t); ReleaseWideHolds(t);
        driveOf.TryGetValue(t, out var drive);
        driveOf.Remove(t);
        string st = t.State;
        t.State = st + " · 엉킴 풀기 (비켜 둠)";
        int at = 0; float w = 0f;
        while (at < c.Poses.Count - 1 && w < 120f)
        {
            int before = at; Vector3 p0 = t.Root.position; float yb = t.Yaw;
            StepPoses(t, c.Poses, ref at, 1);
            w = at == before && p0 == t.Root.position && yb == t.Yaw ? w + dt : 0f;
            yield return null;
        }
        // 비켜 준 차들이 내가 있던 자리와 돌아올 길을 다 지나갈 때까지 기다림
        var seq = new Dictionary<SiteTransporter, int>();
        foreach (var o in c.For) seq[o] = driveSeq.TryGetValue(o, out var s) ? s : 0;
        float hold = 0f, check = 0f, inWay = 0f;
        var body = new List<Box>(); var one = new List<Box>();
        for (int k = 0; k <= at; k++) { float r = c.Poses[k].Yaw * Mathf.Deg2Rad; BoxesOf(t, new Vector2(c.Poses[k].P.x, c.Poses[k].P.z), new Vector2(Mathf.Sin(r), Mathf.Cos(r)), one); body.AddRange(one); }
        while (hold < jamHoldMax)
        {
            hold += dt; check += dt; JamHoldSec += dt;
            bool asked = false;
            foreach (var o in rig.Transporters) if (o != t && BlockedByMe(o, t)) { asked = true; break; }
            inWay = asked ? inWay + dt : 0f;
            if (inWay > 180f) break;   // 비킨 자리에서 또 다른 차를 막음 → 돌아감
            if (check >= 30f)
            {
                check = 0f;
                bool coming = false;
                foreach (var o in c.For)
                {
                    if (clearing.Contains(o) && !clearBack.Contains(o)) continue;   // 그 차도 비켜 있음
                    if (!driveOf.ContainsKey(o) || (driveSeq.TryGetValue(o, out var s) && s != seq[o])) continue;   // 가던 길을 다 감
                    if (AnyOverlap(body, FutureBoxes(o, 300f), jamMargin)) { coming = true; break; }
                }
                if (!coming) break;
            }
            yield return null;
        }
        // 온 길을 그대로 되짚어 돌아감 (다른 차가 이 길을 비우게 남은 길로 등록)
        yielding.Remove(t); clearBack.Add(t);
        t.State = st + " · 엉킴 풀기 (돌아감)";
        var back = new List<Vector3>(); for (int k = at; k >= 0; k--) back.Add(c.Poses[k].P);
        w = 0f;
        // 비킨 자리에서 바로 가는 길이 되돌아가는 것보다 크게 멀지 않으면 거기서 출발
        bool direct = at > 0 && drive != null && drive.Path != null && FindFresh(t, drive.Path, drive.Wp, drive.I, out _, out float sv) && sv >= -20f;
        while (!direct && (at > 0 || (c.Poses[0].P - t.Root.position).sqrMagnitude > 1e-4f))
        {
            int before = at; Vector3 p0 = t.Root.position; float yb = t.Yaw;
            driveOf[t] = new DriveRef { Wp = back, I = Mathf.Max(0, back.Count - 1 - at) };
            bool ok = StepPoses(t, c.Poses, ref at, -1);
            if (ok) { stuck.Remove(t); blockedBy.Remove(t); holdLogged.Remove(t); w = 0f; }
            else
            {
                stuck.Add(t); blockedBy[t] = hitBy; w = NextWait(t, hitBy, w);
                if (w >= blockTimeout && Verify) HoldInsteadOfPass(t, hitBy, w, "jam_return");
                if (w >= 120f && drive != null && drive.Path != null && FindFresh(t, drive.Path, drive.Wp, drive.I, out _, out _)) { direct = true; break; }   // 돌아갈 길이 막힘 → 여기서 새 길
            }
            if (at == 0 && before == 0) break;
            yield return null;
        }
        stuck.Remove(t); blockedBy.Remove(t); yieldNow.Remove(t);
        clearing.Remove(t); clearBack.Remove(t); jamAnchor.Remove(t);
        if (drive != null) driveOf[t] = drive; else driveOf.Remove(t);
        if (direct) { freshPending.Add(t); freshMust.Add(t); backLine.Remove(t); }
        else if (waitedAtNode) nodeWait[t] = nodeOf;
        t.State = st;
        LogEv("jam_clear_done", t, null, $"held {hold:0} s{(direct ? " · new path from here" : "")}");
    }

    /// <summary>자세 목록을 따라 한 걸음(dt)만큼 감. dir = 1 나감, −1 돌아옴. 막혀서 전혀 못 움직이면 false</summary>
    bool StepPoses(SiteTransporter t, List<Pose> ps, ref int at, int dir)
    {
        float move = (t.Load != null ? loadedSpeed : emptySpeed) * dt, turn = turnSpeed * dt;
        if (move <= 0f) return true;
        bool any = false;
        while (true)
        {
            int next = at + dir;
            if (next < 0 || next >= ps.Count) return true;
            float sweep = dir > 0 ? ps[next].Sweep : -ps[at].Sweep;
            if (sweep != 0f)
            {
                if (turn <= 0f || (any && move <= 0f)) return true;
                float left = Mathf.DeltaAngle(t.Yaw, ps[next].Yaw), s = Mathf.Sign(left) * Mathf.Min(Mathf.Abs(left), turn);
                if (WouldHitSweep(t, t.Root.position, t.Yaw, t.Root.position, t.Yaw + s)) return any;
                if (GuardTurnHit(t, t.Root.position, t.Yaw, Mathf.Sign(left), Mathf.Abs(s))) { hitBy = null; return any; }
                t.Yaw += s; any = true;
                if (Mathf.Abs(left) - Mathf.Abs(s) > 0.01f) return true;
                t.Yaw = ps[next].Yaw; at = next; turn = 0f; move = 0f;
                return true;
            }
            if (move <= 0f) return true;
            Vector3 v = ps[next].P - t.Root.position; v.y = 0f;
            float len = v.magnitude, step = Mathf.Min(len, move);
            if (len > 1e-4f)
            {
                Vector3 np = t.Root.position + v * (step / len);
                if (WouldHitSweep(t, t.Root.position, t.Yaw, np, t.Yaw)) return any;
                if (GuardMoveHit(t, t.Root.position, np, t.Yaw)) { hitBy = null; return any; }
                t.Root.position = np; any = true; move -= step;
                Metrics.Drive(t.Load != null, step); AddCarM(t, step);
            }
            if (step >= len - 1e-4f) { t.Root.position = new Vector3(ps[next].P.x, t.Root.position.y, ps[next].P.z); at = next; turn = turnSpeed * dt; }
            else return true;
            if (move <= 0f) return true;
        }
    }
}
