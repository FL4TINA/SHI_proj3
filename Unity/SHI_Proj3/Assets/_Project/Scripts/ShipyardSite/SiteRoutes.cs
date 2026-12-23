using System.Linq;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 블록 받침대 한 곳: 블록이 놓이는 자리 (조립 칸, 반출대, 도장 셀, 적치장 칸).
/// 블록은 받침대 두 줄(윗면 높이 StandTop) 위에 놓이고, 트랜스포터는 받침대 사이로 짐칸을 낮춘 채 들어가 짐칸을 올려 블록을 든다.
/// </summary>
public class SiteStand
{
    public string Name;
    public string Node;      // 트랜스포터 길 그래프의 노드 (크레인만 쓰는 조립 칸은 null)
    public Vector3 Pos;      // 블록 가운데 바닥 지점 (y = 0)
    public float Yaw;        // 트랜스포터가 여기 설 때 바라보는 방향 = 블록 방향 (블록 길이가 차 옆으로 가로놓임)
    public int Zone = -1;    // 적치장 구역 번호 (적치장 칸만)
    /// <summary>받침대 없이 반목·잭 위에 놓는 자리 (적치장 칸, 2026-12-13 바닥 → 12-14 반목). 트랜스포터가 받침대 높이에서 블록을 떼고 빠진 뒤 블록을 반목까지 내린다</summary>
    public bool OnGround;
    /// <summary>놓인 블록 바닥 높이</summary>
    public float Top => OnGround ? SiteSupports.KeelTop : SiteRoutes.StandTop;   // 적치장 칸: 반목 위 (2026-12-14)
    /// <summary>조립 칸 중 곡블록용 핀 지그 칸 (공장마다 두 번째 칸). 나머지 조립 칸은 평블록 정반</summary>
    public bool PinJig;
}

/// <summary>트랜스포터가 다니는 길 그래프: 노드 = 교차점·받침대, 간선 = 직선 도로. 받침대 노드는 끝점으로만 쓰고 지나가지 않는다</summary>
public class SiteGraph
{
    public readonly Dictionary<string, Vector2> Pos = new();
    readonly Dictionary<string, List<string>> adj = new();
    readonly HashSet<string> endpointOnly = new();

    public void Node(string name, float x, float z, bool endpointOnly = false)
    {
        Pos[name] = new Vector2(x, z);
        adj[name] = new List<string>();
        if (endpointOnly) this.endpointOnly.Add(name);
    }

    /// <summary>나열한 노드를 차례로 잇는다 (양방향)</summary>
    public void Link(params string[] chain)
    {
        for (int i = 0; i + 1 < chain.Length; i++)
        {
            adj[chain[i]].Add(chain[i + 1]);
            adj[chain[i + 1]].Add(chain[i]);
        }
    }

    /// <summary>나열한 노드를 차례로 잇는다 (한쪽 방향만, 2026-12-15 도크 지나가기)</summary>
    public void LinkOneWay(params string[] chain)
    {
        for (int i = 0; i + 1 < chain.Length; i++) adj[chain[i]].Add(chain[i + 1]);
    }

    public Vector3 World(string node) => new(Pos[node].x, 0f, Pos[node].y);

    /// <summary>노드에서 갈 수 있는 이웃 (한쪽 방향 길 포함)</summary>
    public IReadOnlyList<string> Neighbors(string node) => adj[node];

    /// <summary>길 찾기 비용 배율 (a, b). null이면 1. 2026-12-15: 1차로(야적장 통로 · 받침대 진입로)는 비싸게 → 지나가는 차는 2차로 도로로</summary>
    public System.Func<string, string, float> EdgeFactor;

    /// <summary>최단 경로 (다익스트라, 거리 = 직선 길이). from·to를 뺀 받침대 노드는 지나가지 않는다. 길이 없으면 null</summary>
    public List<string> Path(string from, string to) => Path(from, to, null);

    /// <summary>avoid 노드를 지나가지 않는 최단 경로 (막힌 차를 돌아갈 때, 2026-12-15). from · to는 avoid에 있어도 됨</summary>
    public List<string> Path(string from, string to, HashSet<string> avoid)
    {
        var dist = new Dictionary<string, float>();
        var prev = new Dictionary<string, string>();
        var open = new List<string>();
        foreach (var n in Pos.Keys) dist[n] = float.MaxValue;
        dist[from] = 0f;
        open.Add(from);
        var done = new HashSet<string>();
        while (open.Count > 0)
        {
            int bi = 0;
            for (int i = 1; i < open.Count; i++) if (dist[open[i]] < dist[open[bi]]) bi = i;
            string u = open[bi];
            open.RemoveAt(bi);
            if (u == to) break;
            if (!done.Add(u)) continue;
            if (u != from && endpointOnly.Contains(u)) continue;   // 받침대는 들어갈 수만 있고 지나갈 수 없음
            foreach (var v in adj[u])
            {
                if (avoid != null && v != to && avoid.Contains(v)) continue;
                float d = dist[u] + Vector2.Distance(Pos[u], Pos[v]) * (EdgeFactor != null ? EdgeFactor(u, v) : 1f);
                if (d < dist[v]) { dist[v] = d; prev[v] = u; open.Add(v); }
            }
        }
        if (from != to && !prev.ContainsKey(to)) return null;
        var path = new List<string> { to };
        while (path[0] != from) path.Insert(0, prev[path[0]]);
        return path;
    }

    public float Length(List<string> path)
    {
        float s = 0f;
        for (int i = 0; i + 1 < path.Count; i++) s += Vector2.Distance(Pos[path[i]], Pos[path[i + 1]]);
        return s;
    }
}

/// <summary>조립 공장 하나: 대조립 칸들 + 반출대 (+ 움직이는 천장 크레인은 빌더가 만듦)</summary>
public class SiteShop
{
    public SiteStation Station;
    public SiteStand Transfer;
    public readonly List<SiteStand> Assembly = new();
}

/// <summary>
/// 블록이 오가는 자리와 길 (ShipyardSiteLayout 좌표에 맞춤, 2026-12-14 배치도 기준). 빌더는 여기 받침대 위치에 받침대를 짓고, 시뮬레이션은 이 그래프로 길을 찾는다.
///
///   동쪽 조립 공장 (대조립 칸 2개, 크레인 전용) → 반출대 TR_ASM-E (동문 안) → 도장 셀 C1 ~ C4 (남문 → 북문)
///   선행탑재 공정장 (서쪽, 칸 2개) ← 반입·반출대 TR_PE: 야적장 블록이 들어오고 그랜드 블록이 도크로 나감 (2026-12-14)
///   → 야적장 3곳 (W · E1 · E2) 칸 → 도크 OUT (탑재로 반출)
///   트랜스포터 대기 자리 P1 ~ P5 (큰길 남쪽)
///
/// 도로 노드는 ShipyardSiteLayout.Roads의 교차점 + 받침대·통로가 도로에 닿는 점. 도로마다 그 위 노드를 차례로 잇는다
/// </summary>
public static class SiteRoutes
{
    public const float StandTop = 1.6f;        // 받침대 윗면 = 놓인 블록 바닥 높이 m
    public const float DeckLow = 1.4f;         // 트랜스포터 짐칸 윗면 (내림) — 받침대보다 낮아 밑으로 들어갈 수 있음
    public const float DeckHigh = 2.0f;        // 짐칸 윗면 (올림) — 블록을 받침대에서 0.4 m 띄움
    public const float SupportOffset = 4.5f;   // 받침대 두 줄이 차 가운데에서 옆으로 떨어진 거리 (짐칸 폭 6.5 m 밖)

    public static readonly SiteGraph Graph = new();
    public static readonly List<SiteShop> Shops = new();
    public static readonly List<SiteStand> Assembly = new(), PaintCells = new(), YardSlots = new();
    /// <summary>Assembly[i]가 있는 공장 (Shops 번호)</summary>
    public static readonly List<int> AssemblyShop = new();
    public static readonly List<Rect> YardZones = new();
    /// <summary>야적장마다 통로 · 출입구 폭 m (YardZones 순서). 블록 폭이 이보다 작아야 그 야적장에 둠 (2026-12-15 팀 답)</summary>
    public static readonly List<float> YardAisleW = new();
    /// <summary>야적장마다 울타리 출입구 x (남·북 변 같은 자리)</summary>
    public static readonly List<float[]> YardGates = new();
    /// <summary>야적장 가운데 통로 (세로 · 가로, 그리기용, 2026-12-15)</summary>
    public static readonly List<Rect> MidAisles = new();
    public static readonly string[] Parking = { "P1", "P2", "P3", "P4", "P5", "P6" };   // 트랜스포터 6대 (2026-12-15 팀 요청: 150 t급 3 · 250 t급 2 · 350 t급 1 → v1.2: 150 t급 3 · 300 t급 2 · 400 t급 1)
    public const string OutNode = "OUT";
    // 도크 동쪽 가장자리, 도크 골리앗 바로 밑 (2026-12-15: (−56, 280) → (−59, 270)). 차는 남북으로 서서(도로와 나란히) 기다림:
    //   동서로 서면 앞끝(x −45)이 도로 서쪽 차로(x −45 ± 3.25)에 걸려, 골리앗을 기다리는 동안(약 160 s) 지나가는 차와 겹쳤음
    public static readonly Vector3 OutPos = new(-59f, 0f, ShipyardSiteLayout.GoliathZ);
    const float OutTurnZ = ShipyardSiteLayout.GoliathZ - 22f;   // 도로에서 들어와 북쪽으로 꺾는 자리
    const float OutExitZ = ShipyardSiteLayout.GoliathZ + 22f;   // 인계 끝나고 북쪽으로 빠져나가 동쪽 길로 꺾는 자리

    static readonly List<string> roadNodes = new();
    static readonly HashSet<string> roadSet = new();
    /// <summary>도로 위 노드 (교차점 · 도로에서 갈라지는 곳). 도로 노드끼리 잇는 길은 왕복 2차로 (ShipyardSim.Drive가 오른쪽 차로로 달림)</summary>
    public static bool IsRoad(string node) => roadSet.Contains(node);
    static readonly HashSet<string> twoLane = new();
    /// <summary>a–b가 도로 · 앞마당 길을 따라가는 길(왕복 2차로)인가. 야적장 통로 · 받침대 진입로는 1차로</summary>
    public static bool IsTwoLane(string a, string b) => twoLane.Contains(a + "|" + b);

    /// <summary>선행탑재 반입대 대기 자리 (길 밖) 노드 · 앞마당 길 위 갈림 노드 · 자리 (x, z)</summary>
    public const string PeQueueNode = "Q_PE", PeQueueRoad = "R_Q_PE";
    public static readonly Vector2 PeQueuePos = new(-168f, 185f);   // −160이면 남쪽으로 나가는 차(차로 x −149)와 차체가 닿았음

    // ── 도로 구간 (2026-12-15 마스터 명세 11장 2번: 폭 10 m 넘는 블록은 도로 가운데로 혼자 통행, 구간 = 교차점 사이) ──
    //  교차점 = 이웃이 2개가 아닌 노드 (갈림길 · 받침대 진입로가 갈라지는 곳 포함). 2차로 간선을 교차점까지 이어 하나의 구간으로 본다
    static readonly Dictionary<string, string> segOfEdge = new();

    /// <summary>2차로 간선 (a, b)가 속한 구간 이름 ("교차점1~교차점2"). 2차로가 아니면 null</summary>
    public static string SegmentOf(string a, string b)
    {
        if (!IsTwoLane(a, b)) return null;
        if (segOfEdge.TryGetValue(a + "|" + b, out var s)) return s;
        string e1 = Walk(b, a), e2 = Walk(a, b);
        s = string.CompareOrdinal(e1, e2) <= 0 ? e1 + "~" + e2 : e2 + "~" + e1;
        segOfEdge[a + "|" + b] = s; segOfEdge[b + "|" + a] = s;
        return s;
    }

    /// <summary>from → at 방향으로 2차로를 따라가 처음 만나는 교차점</summary>
    static string Walk(string from, string at)
    {
        for (int guard = 0; guard < 200; guard++)
        {
            var nb = Graph.Neighbors(at);
            if (nb.Count != 2) return at;
            string next = nb[0] == from ? nb[1] : nb[0];
            if (!IsTwoLane(at, next)) return at;
            from = at; at = next;
        }
        return at;
    }

    static SiteRoutes()
    {
        Build();
        Graph.EdgeFactor = (a, b) => IsTwoLane(a, b) ? 1f : 5f;
    }

    static void RoadNode(string name, float x, float z)
    {
        if (Graph.Pos.ContainsKey(name)) return;
        Graph.Node(name, x, z);
        roadNodes.Add(name);
        roadSet.Add(name);
    }

    static void Build()
    {
        var g = Graph;
        var roads = ShipyardSiteLayout.DriveLanes;   // 도로 + 문 앞마당 길

        // 1) 도로 교차점
        for (int i = 0; i < roads.Length; i++)
            for (int j = 0; j < roads.Length; j++)
            {
                var h = roads[i]; var v = roads[j];
                if (!h.AlongX || v.AlongX) continue;
                if (v.At < h.From - 0.01f || v.At > h.To + 0.01f || h.At < v.From - 0.01f || h.At > v.To + 0.01f) continue;
                RoadNode($"X{i}_{j}", v.At, h.At);
            }

        // 2) 트랜스포터 대기 자리: 남쪽 도로 남쪽(z −9), 도로를 바라봄 (2026-12-14: 큰길 남쪽 → 임시 야적장 자리를 비우려고 옮김)
        // 2026-12-15: x 14 ~ 84 (14 m 간격) → 100 ~ 220 (24 m 간격). 임시 야적장 동쪽 통로(x 54) 바로 밑이라 드나드는 차와 겹쳤고,
        //   간격이 차 길이(22 m)보다 좁아 옆 자리 차가 돌 때 서로 막았음
        float[] parkX = { 100f, 124f, 148f, 172f, 196f, 220f };
        for (int i = 0; i < parkX.Length; i++)
        {
            RoadNode($"M_P{i + 1}", parkX[i], ShipyardSiteLayout.SouthZ);
            g.Node($"P{i + 1}", parkX[i], -24f, endpointOnly: true);   // 2026-12-15: −20 → −24. 차 앞끝 z −13: 남쪽 차로(z 2)에서 제자리로 도는 차(반지름 11.5 m)가 닿지 않음   // 2026-12-15: −9 → −16 (차 앞끝이 도로 가장자리 z 0에서 3 m 떨어짐 → 지나가는 차와 안 겹침)
            g.Link($"M_P{i + 1}", $"P{i + 1}");
        }

        // 3) 조립 공장: 반출대는 동문 안쪽 12 m. 트랜스포터는 서쪽(−x)을 보고 들어간다
        foreach (var s in ShipyardSiteLayout.Stations)
        {
            if (s.Role != SiteRole.Assembly) continue;
            var shop = new SiteShop { Station = s };
            shop.Transfer = new SiteStand { Name = s.PreErection ? $"반입·반출대 ({s.Name})" : $"반출대 ({s.Name})", Node = "TR_" + s.Code, Pos = new Vector3(s.Area.xMax - 12f, 0f, s.TransferZ), Yaw = -90f };
            float roadX = RoadEastOf(s.Area.xMax);
            RoadNode("R_" + shop.Transfer.Node, roadX, s.TransferZ);
            g.Node(shop.Transfer.Node, shop.Transfer.Pos.x, shop.Transfer.Pos.z, endpointOnly: true);
            g.Link("R_" + shop.Transfer.Node, shop.Transfer.Node);
            int nBay = s.AssemblyAt.Length > 0 ? s.AssemblyAt.Length : s.AssemblyZ.Length;
            for (int k = 0; k < nBay; k++)
            {
                // 블록 방향 = 반출대 방향(−90°)이라 크레인이 돌리지 않고 옮긴다
                var at = s.AssemblyAt.Length > 0 ? s.AssemblyAt[k] : new Vector2(s.AssemblyX, s.AssemblyZ[k]);
                var st = new SiteStand { Name = s.PreErection ? $"{s.Name} 정반 {k + 1}" : $"{s.Name} 조립 {k + 1}", Pos = new Vector3(at.x, 0f, at.y), Yaw = -90f, PinJig = k == 1 && !s.PreErection };
                shop.Assembly.Add(st);
                Assembly.Add(st);
                AssemblyShop.Add(Shops.Count);
            }
            Shops.Add(shop);
            if (s.PreErection)
            {
                // 반입대 대기 자리 (2026-12-16 「줄서기 허용」): 반입대 진입로(앞마당 길)는 큰길 X1_6에서만 들어가는 막다른 길.
                //  다음 차가 교차점에서 기다리면 내린 빈 차가 못 나와 서로 막혔음 → 공장 남쪽 빈 땅(z 165 ~ 194)에 길 밖 대기 자리 하나.
                //  차는 서쪽을 보고 서 있음 (차체 x −179 ~ −157, z 182 ~ 188: 큰길 가장자리 z 165, 공장 남벽 z 194와 안 닿음)
                RoadNode(PeQueueRoad, roadX, PeQueuePos.y);
                g.Node(PeQueueNode, PeQueuePos.x, PeQueuePos.y, endpointOnly: true);
                g.Link(PeQueueRoad, PeQueueNode);
            }
        }

        // 4) 도장 셀: 남쪽 안길에서 들어와 북쪽 해안 도로로 나감. 셀 가운데 x = 남문 자리
        var paint = System.Array.Find(ShipyardSiteLayout.Stations, s => s.Role == SiteRole.Paint);
        int ci = 0;
        foreach (var d in paint.Doors)
        {
            if (d.Side != 'S') continue;
            ci++;
            var c = new SiteStand { Name = $"셀 {ci}", Node = $"C{ci}", Pos = new Vector3(d.Center, 0f, paint.Area.center.y), Yaw = 0f };
            PaintCells.Add(c);
            RoadNode($"CS{ci}", d.Center, ShipyardSiteLayout.PaintApronZ);   // 남문 앞마당
            RoadNode($"CN{ci}", d.Center, ShipyardSiteLayout.ShoreZ);
            g.Node(c.Node, c.Pos.x, c.Pos.z, endpointOnly: true);
            g.Link($"CS{ci}", c.Node, $"CN{ci}");
        }

        // 5) 도크: 동쪽 길에서 도크 가장자리로 (탑재)
        //    2026-12-15 (선행탑재 끔 → 도크로 시간당 6대): 지나가는 길. 남쪽(OUT_IN)으로만 들어오고 북쪽(OUT_X)으로만 나감.
        //    예전에는 막다른 자리라 나가는 빈 차와 들어오는 차가 1차로 OUT_IN에서 마주쳐 겹쳤음 (41 h에 177번)
        RoadNode("R_OUT", ShipyardSiteLayout.DockEastX, OutTurnZ);
        RoadNode("R_OUTX", ShipyardSiteLayout.DockEastX, OutExitZ);
        g.Node("OUT_IN", OutPos.x, OutTurnZ);
        g.Node(OutNode, OutPos.x, OutPos.z, endpointOnly: true);
        g.Node("OUT_X", OutPos.x, OutExitZ);
        g.LinkOneWay("R_OUT", "OUT_IN", OutNode, "OUT_X", "R_OUTX");

        // 6) 야적장 (도장 앞마당 동쪽 끝 = 동쪽 야적장 2 서쪽 통로에 잇는 점을 먼저 만듦)
        RoadNode("PA_E", ShipyardSiteLayout.E2AisleX, ShipyardSiteLayout.PaintApronZ);
        RoadNode("E2_GE", ShipyardSiteLayout.E2EastAisleX, ShipyardSiteLayout.E2MidLaneZ);   // 동쪽 야적장 2 가운데 통로 → 동쪽 끝 도로 (2026-12-21)
        foreach (var s in ShipyardSiteLayout.Stations)
            if (s.Role == SiteRole.Yard) Yard(s);

        // 7) 도로마다 위에 있는 노드를 차례로 잇는다
        foreach (var r in roads)
        {
            var on = new List<string>();
            foreach (var n in roadNodes)
            {
                var p = g.Pos[n];
                float along = r.AlongX ? p.x : p.y, across = r.AlongX ? p.y : p.x;
                if (Mathf.Abs(across - r.At) < 0.01f && along >= r.From - 0.01f && along <= r.To + 0.01f) on.Add(n);
            }
            on.Sort((a, b) => (r.AlongX ? g.Pos[a].x : g.Pos[a].y).CompareTo(r.AlongX ? g.Pos[b].x : g.Pos[b].y));
            if (on.Count > 1) g.Link(on.ToArray());
            for (int k = 0; k + 1 < on.Count; k++) { twoLane.Add(on[k] + "|" + on[k + 1]); twoLane.Add(on[k + 1] + "|" + on[k]); }
        }
    }

    /// <summary>x 동쪽에서 가장 가까운 세로 길 (조립 공장 동문 앞): 도로 · 앞마당 길 · 야적장 서쪽 세로 통로</summary>
    static float RoadEastOf(float x)
    {
        float best = float.MaxValue;
        foreach (var r in ShipyardSiteLayout.DriveLanes) if (!r.AlongX && r.At > x && r.At < best) best = r.At;
        foreach (var s in ShipyardSiteLayout.Stations)
            if (s.Role == SiteRole.Yard) { float vx = s.YardWestAisleX; if (vx > x && vx < best) best = vx; }
        return best;
    }

    /// <summary>
    /// 야적장 하나의 칸과 통로. 칸 크기는 팀 크기 카탈로그(BlockCatalog)의 가장 큰 블록 + 사방 여유 1 m: 깊이 22 m(길이, z) × 폭 18 m(x). 통로 폭 8 m.
    /// 줄 통로는 동서 방향, 통로 하나가 양옆 두 줄을 맡는다 (남 → 북: R L R R L R …). 높이에 맞춰 줄 수를 가장 많이.
    /// 양끝 세로 통로가 남·북 도로에 이어진다 (울타리 출입구). 칸 이름 = 야적장 코드-줄 글자 열 번호 (예: E2-C03)
    /// 칸이 가장 큰 블록에 맞춰져 있어 작은 블록이 놓이면 칸 안에 빈 땅이 남는다 (크기별 빈칸 채우기는 팀 적치 최적화의 몫)
    /// </summary>
    /// <summary>야적장 남(북)쪽 끝 바로 바깥이 공장 · 건물(Building)인가 (가로 25 · 50 · 75 % 세 점 모두)</summary>
    static bool WallBeyond(Rect yard, bool south)
    {
        float z = south ? yard.yMin - 2f : yard.yMax + 2f;
        foreach (float f in new[] { 0.25f, 0.5f, 0.75f })
        {
            var p = new Vector2(Mathf.Lerp(yard.xMin, yard.xMax, f), z);
            bool hit = false;
            foreach (var st in ShipyardSiteLayout.Stations) if (st.Kind == SiteKind.Building && st.Area.Contains(p)) { hit = true; break; }
            if (!hit) return false;
        }
        return true;
    }

    static void Yard(SiteStation s)
    {
        var g = Graph;
        Rect yard = s.Area;
        int zone = YardZones.Count;
        YardZones.Add(yard);
        YardAisleW.Add(s.YardAisleWidth);
        // 2026-12-15 팀 답: 블록 사이 1 m (칸 사방 0.5 m), 통로 · 출입구 폭은 야적장마다 (15 · 20 m), 칸 폭은 그 야적장에 들어갈 수 있는 가장 넓은 블록 기준
        float margin = ShipyardSiteLayout.BlockGap / 2f;
        float rowDepth = BlockCatalog.MaxLength + 2f * margin, laneW = s.YardAisleWidth, pitch = s.YardMaxBlockWidth + 2f * margin;
        float midW = laneW;
        // 남 · 북 끝이 공장 건물 벽이면 그 쪽 줄은 벽에 붙여도 됨. 울타리 쪽은 블록과 1 m (칸 여유 0.5 + 0.5)
        bool wallS = WallBeyond(yard, south: true), wallN = WallBeyond(yard, south: false);
        float fence = margin;
        int cols = Mathf.FloorToInt((yard.width - 2f * laneW - (s.YardMidAisle ? midW : 0f)) / pitch);
        int westCols = s.YardMidAisle ? (cols + 1) / 2 : cols;   // 가운데 세로 통로 서쪽 열 수

        // 줄 수: 통로 n개면 2n줄(52n m) 또는 2n − 1줄(52n − 22 m, 남쪽 끝이 통로). 가운데 가로 통로(M)가 있으면 그만큼 빼고 셈
        string Rows(float avail)
        {
            string q = "";
            for (int n = 1; n < 20; n++)
            {
                string full = string.Concat(Enumerable.Repeat("RLR", n));
                if (n * 2f * rowDepth + n * laneW <= avail + 0.01f) { q = full; continue; }
                if ((2 * n - 1) * rowDepth + n * laneW <= avail + 0.01f) q = full.Substring(1);
                break;
            }
            return q;
        }
        static int NearMid(string q, System.Func<int, bool> ok)
        {
            int best = -1;
            for (int k = 0; k < q.Length; k++)
                if (ok(k) && (best < 0 || Mathf.Abs(k + 0.5f - q.Length / 2f) < Mathf.Abs(best + 0.5f - q.Length / 2f))) best = k;
            return best;
        }
        float availAll = yard.height - 2f * fence;
        string seq = Rows(availAll);
        int midLaneAt = -1;   // 줄 통로(L)를 그대로 가운데 가로 통로로 쓸 때 그 자리
        if (s.YardMidLane)
        {
            // 등을 맞댄 두 줄(RR) 사이 중 가운데에 가까운 곳에 가로 통로를 끼움. 그런 자리가 없으면(줄 2개뿐) 가운데 줄 통로가 곧 가로 통로
            string q = Rows(availAll - midW);
            int rr = NearMid(q, k => k > 0 && q[k - 1] == 'R' && q[k] == 'R');
            if (rr > 0) seq = q.Insert(rr, "M");
            else midLaneAt = NearMid(seq, k => seq[k] == 'L');
        }
        float used = 0f;
        foreach (char ch in seq) used += ch == 'R' ? rowDepth : ch == 'M' ? midW : laneW;
        float zCur = wallS && seq[0] == 'R' ? yard.yMin - margin
            : wallN && seq[seq.Length - 1] == 'R' ? yard.yMax + margin - used
            : yard.yMin + (yard.height - used) / 2f;
        var laneZ = new List<float>();
        var rowsZ = new List<(float z, int lane, float yaw)>();
        for (int k = 0; k < seq.Length; k++)
        {
            char ch = seq[k];
            float d = ch == 'R' ? rowDepth : ch == 'M' ? midW : laneW;
            if (ch == 'L' || ch == 'M') laneZ.Add(zCur + d / 2f);
            if (ch == 'M' || k == midLaneAt) MidAisles.Add(Rect.MinMaxRect(yard.xMin, zCur, yard.xMax, zCur + d));
            if (ch == 'R')
            {
                // 바로 옆 통로: 북쪽에 통로가 있으면 북쪽에서 들어감(180°), 아니면 남쪽 통로에서(0°)
                bool north = k + 1 < seq.Length && (seq[k + 1] == 'L' || seq[k + 1] == 'M');
                int lane = north ? laneZ.Count : laneZ.Count - 1;
                rowsZ.Add((zCur + d / 2f, lane, north ? 180f : 0f));
            }
            zCur += d;
        }

        float vW = yard.xMin + laneW / 2f, vE = yard.xMax - laneW / 2f;
        YardGates.Add(new[] { vW, vE });
        float usedX = cols * pitch + (s.YardMidAisle ? midW : 0f);
        float x0 = yard.center.x - usedX / 2f + pitch / 2f;
        float ColX(int c) => x0 + c * pitch + (s.YardMidAisle && c >= westCols ? midW : 0f);
        Rect bld = s.CenterBuildingRect;
        bool hasBld = bld.width > 0f;
        var laneNodes = new List<(float x, string n)>[laneZ.Count];
        for (int l = 0; l < laneZ.Count; l++) laneNodes[l] = new List<(float, string)>();
        string pre = s.Code;
        foreach (var (vx, tag) in new[] { (vW, "W"), (vE, "E") })
        {
            var chain = new List<string>();
            if (s.YardSouthSides.IndexOf(tag[0]) >= 0) { RoadNode($"{pre}_S{tag}", vx, s.YardSouthRoadZ); chain.Add($"{pre}_S{tag}"); }
            RoadNode($"{pre}_N{tag}", vx, s.YardNorthRoadZ);
            for (int l = 0; l < laneZ.Count; l++)
            {
                string n = $"{pre}_V{tag}{l}";
                // 그 자리에 이미 길 노드가 있으면(예: 동쪽 야적장 2 동쪽 출입구 E2_GE) 그것을 씀
                var here = new Vector2(vx, laneZ[l]);
                string same = roadNodes.Find(rn => (g.Pos[rn] - here).sqrMagnitude < 0.01f);
                if (same != null) n = same; else g.Node(n, vx, laneZ[l]);
                laneNodes[l].Add((vx, n)); chain.Add(n);
                if (tag == "W" && !float.IsNaN(s.YardWestRoadX))   // 줄 통로 서쪽 끝 → 세로 도로 (출입구)
                {
                    RoadNode($"{pre}_G{l}", s.YardWestRoadX, laneZ[l]);
                    g.Link(n, $"{pre}_G{l}");
                }
            }
            // 세로 통로 위에 이미 있는 길 노드 (조립 공장 반출대 앞 · 앞마당 끝)도 끼워 넣음
            foreach (var rn in roadNodes)
            {
                var p = g.Pos[rn];
                if (Mathf.Abs(p.x - vx) < 0.01f && p.y > yard.yMin && p.y < yard.yMax && !chain.Contains(rn)) chain.Add(rn);
            }
            chain.Add($"{pre}_N{tag}");
            chain.Sort((a, b) => g.Pos[a].y.CompareTo(g.Pos[b].y));
            g.Link(chain.ToArray());
        }
        if (s.YardMidAisle)
        {
            // 가운데 세로 통로: 줄 통로마다 노드 + 북쪽 도로로 나감
            float vM = x0 + westCols * pitch - pitch / 2f + midW / 2f;
            var chain = new List<string>();
            for (int l = 0; l < laneZ.Count; l++)
            {
                string n = $"{pre}_VM{l}";
                g.Node(n, vM, laneZ[l]); laneNodes[l].Add((vM, n)); chain.Add(n);
            }
            RoadNode($"{pre}_NM", vM, s.YardNorthRoadZ);
            chain.Add($"{pre}_NM");
            g.Link(chain.ToArray());
            MidAisles.Add(Rect.MinMaxRect(vM - midW / 2f, yard.yMin, vM + midW / 2f, yard.yMax));
        }
        for (int c = 0; c < cols; c++)
        {
            float x = ColX(c);
            for (int l = 0; l < laneZ.Count; l++)
            {
                if (hasBld && bld.Contains(new Vector2(x, laneZ[l]))) continue;   // 건물 자리
                string n = $"{pre}_L{l}_{c}"; g.Node(n, x, laneZ[l]); laneNodes[l].Add((x, n));
            }
            for (int r = 0; r < rowsZ.Count; r++)
            {
                if (hasBld && bld.Overlaps(new Rect(x - pitch / 2f, rowsZ[r].z - rowDepth / 2f, pitch, rowDepth))) continue;   // 건물과 겹치는 칸은 뺌
                if (hasBld && !g.Pos.ContainsKey($"{pre}_L{rowsZ[r].lane}_{c}")) continue;
                var slot = new SiteStand
                {
                    Name = $"{pre}-{(char)('A' + r)}{c + 1:00}", Node = $"{pre}_Y{r}_{c}",
                    Pos = new Vector3(x, 0f, rowsZ[r].z), Yaw = rowsZ[r].yaw, Zone = zone, OnGround = true,
                };
                YardSlots.Add(slot);
                g.Node(slot.Node, x, rowsZ[r].z, endpointOnly: true);
                g.Link($"{pre}_L{rowsZ[r].lane}_{c}", slot.Node);
            }
        }
        foreach (var list in laneNodes)
        {
            list.Sort((p, q) => p.x.CompareTo(q.x));
            for (int k = 0; k + 1 < list.Count; k++)
            {
                // 가운데 건물을 가로지르는 통로 구간은 잇지 않음
                if (hasBld)
                {
                    float z = g.Pos[list[k].n].y;
                    if (z > bld.yMin && z < bld.yMax && list[k].x < bld.xMax && list[k + 1].x > bld.xMin) continue;
                }
                g.Link(list[k].n, list[k + 1].n);
            }
        }
    }
}
