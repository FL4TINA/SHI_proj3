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
    /// <summary>받침대 없이 바닥에 바로 놓는 자리 (적치장 칸, 2026-12-13). 트랜스포터가 받침대 높이에서 블록을 떼고 빠진 뒤 블록을 바닥까지 내린다</summary>
    public bool OnGround;
    /// <summary>놓인 블록 바닥 높이</summary>
    public float Top => OnGround ? 0f : SiteRoutes.StandTop;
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

    public Vector3 World(string node) => new(Pos[node].x, 0f, Pos[node].y);

    /// <summary>최단 경로 (다익스트라, 거리 = 직선 길이). from·to를 뺀 받침대 노드는 지나가지 않는다. 길이 없으면 null</summary>
    public List<string> Path(string from, string to)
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
                float d = dist[u] + Vector2.Distance(Pos[u], Pos[v]);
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

/// <summary>
/// 블록이 오가는 자리와 길 (ShipyardSiteLayout 좌표에 맞춤). 빌더는 여기 받침대 위치에 받침대를 짓고, 시뮬레이션은 이 그래프로 길을 찾는다.
///
///   조립 칸 2 (대조립 베이, 크레인 전용) → 반출대 TR (생산 공장 동문 안) → 도장 셀 C1 ~ C4 → 적치장 칸 48 → 안벽 OUT (탑재로 반출)
///   트랜스포터 대기 자리 P1 ~ P3 (남쪽 외곽 도로 밖)
///
/// 도로 노드: 생산·도장 사이 길 x −2.5, 도장 동쪽 길 x 86, 큰길 z 131, 남쪽 도로 z −1, 안벽 도로 z 285,
/// 적치장 안 세로 통로 x −55 · 7.5 · 70 · 132.5 · 195, 가로 통로 z 150 · 210 · 270
/// </summary>
public static class SiteRoutes
{
    public const float StandTop = 1.6f;        // 받침대 윗면 = 놓인 블록 바닥 높이 m
    public const float DeckLow = 1.4f;         // 트랜스포터 짐칸 윗면 (내림) — 받침대보다 낮아 밑으로 들어갈 수 있음
    public const float DeckHigh = 2.0f;        // 짐칸 윗면 (올림) — 블록을 받침대에서 0.4 m 띄움
    public const float SupportOffset = 4.5f;   // 받침대 두 줄이 차 가운데에서 옆으로 떨어진 거리 (짐칸 폭 6.5 m 밖)

    public static readonly SiteGraph Graph = new();
    public static readonly List<SiteStand> Assembly = new(), PaintCells = new(), YardSlots = new();
    public static readonly List<Rect> YardZones = new();
    public static SiteStand Transfer;
    public static readonly string[] Parking = { "P1", "P2", "P3" };
    public const string OutNode = "OUT";

    static SiteRoutes() { Build(); }

    static void Build()
    {
        var g = Graph;
        Rect prod = ShipyardSiteLayout.Stations[0].Area, paint = ShipyardSiteLayout.Stations[1].Area, yard = ShipyardSiteLayout.Stations[2].Area;
        const float gapX = -2.5f, eastX = 86f, mainZ = 131f, southZ = -1f, quayZ = 285f;

        // 남쪽 도로 + 대기 자리 (도로 밖 남쪽 15 m, 지나가는 차를 막지 않게 끝점 노드)
        g.Node("S_P1", -40f, southZ); g.Node("S_G", gapX, southZ); g.Node("S_P2", 30f, southZ); g.Node("S_P3", 60f, southZ); g.Node("S_E", eastX, southZ);
        g.Link("S_P1", "S_G", "S_P2", "S_P3", "S_E");
        for (int i = 1; i <= 3; i++)
        {
            g.Node($"P{i}", g.Pos[$"S_P{i}"].x, southZ - 15f, endpointOnly: true);
            g.Link($"S_P{i}", $"P{i}");
        }

        // 도장 셀 가운데 z
        var cellZ = new float[4];
        for (int i = 0; i < 4; i++) cellZ[i] = paint.yMin + 12.5f + i * 25f;

        // 생산·도장 사이 길 (서쪽): 남 → 북. 반출대 높이 z 62에 노드 G_T
        g.Node("G1", gapX, cellZ[0]); g.Node("G2", gapX, cellZ[1]); g.Node("G_T", gapX, 62f); g.Node("G3", gapX, cellZ[2]); g.Node("G4", gapX, cellZ[3]);
        g.Node("M_G", gapX, mainZ);
        g.Link("S_G", "G1", "G2", "G_T", "G3", "G4", "M_G");

        // 반출대: 생산 공장 동문 안쪽. 트랜스포터는 서쪽(−x)을 보고 들어간다
        Transfer = new SiteStand { Name = "반출대", Node = "TR", Pos = new Vector3(prod.xMax - 12f, 0f, 62f), Yaw = -90f };
        g.Node("TR", Transfer.Pos.x, Transfer.Pos.z, endpointOnly: true);
        g.Link("G_T", "TR");

        // 도장 동쪽 길
        for (int i = 0; i < 4; i++) g.Node($"E{i + 1}", eastX, cellZ[i]);
        g.Node("M_E", eastX, mainZ);
        g.Link("S_E", "E1", "E2", "E3", "E4", "M_E");

        // 도장 셀: 서문 → 셀 → 동문
        string[] gw = { "G1", "G2", "G3", "G4" };
        for (int i = 0; i < 4; i++)
        {
            var c = new SiteStand { Name = $"셀 {i + 1}", Node = $"C{i + 1}", Pos = new Vector3(paint.center.x, 0f, cellZ[i]), Yaw = 90f };
            PaintCells.Add(c);
            g.Node(c.Node, c.Pos.x, c.Pos.z, endpointOnly: true);
            g.Link(gw[i], c.Node, $"E{i + 1}");
        }

        // 적치장: 구역 4열 × 2줄, 통로 10 m (빌더의 구역 선과 같은 계산)
        const int cols = 4, rows = 2;
        const float aisle = 10f;
        float zw = (yard.width - aisle * (cols + 1)) / cols, zh = (yard.height - aisle * (rows + 1)) / rows;
        var vx = new float[cols + 1];
        for (int c = 0; c <= cols; c++) vx[c] = yard.xMin + aisle / 2 + c * (zw + aisle);
        var az = new float[rows + 1];
        for (int r = 0; r <= rows; r++) az[r] = yard.yMin + aisle / 2 + r * (zh + aisle);

        // 큰길: 서 → 동으로 세로 통로 입구, 생산·도장 사이 길, 도장 동쪽 길을 잇는다
        var main = new List<(float x, string n)> { (gapX, "M_G"), (eastX, "M_E") };
        for (int c = 0; c <= cols; c++) { g.Node($"M_V{c}", vx[c], mainZ); main.Add((vx[c], $"M_V{c}")); }
        main.Sort((p, q) => p.x.CompareTo(q.x));
        g.Link(main.ConvertAll(p => p.n).ToArray());

        // 안벽 도로: 서쪽 끝 OUT이 탑재로 나가는 곳
        g.Node(OutNode, -215f, quayZ, endpointOnly: true);
        var quay = new List<string> { OutNode };
        for (int c = 0; c <= cols; c++) { g.Node($"Q_V{c}", vx[c], quayZ); quay.Add($"Q_V{c}"); }
        g.Link(quay.ToArray());

        // 세로 통로: 큰길 → 가로 통로 3개 → 안벽 도로
        for (int c = 0; c <= cols; c++)
        {
            var chain = new List<string> { $"M_V{c}" };
            for (int r = 0; r <= rows; r++) { g.Node($"V{c}_{r}", vx[c], az[r]); chain.Add($"V{c}_{r}"); }
            chain.Add($"Q_V{c}");
            g.Link(chain.ToArray());
        }

        // 구역과 칸: 구역마다 3열 × 2줄 (남쪽 줄은 아래 통로에서, 북쪽 줄은 위 통로에서 들어감)
        var aisleNodes = new List<(float x, string n)>[rows + 1];
        for (int r = 0; r <= rows; r++)
        {
            aisleNodes[r] = new List<(float, string)>();
            for (int c = 0; c <= cols; c++) aisleNodes[r].Add((vx[c], $"V{c}_{r}"));
        }
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int zone = r * cols + c;
                var zr = new Rect(yard.xMin + aisle + c * (zw + aisle), yard.yMin + aisle + r * (zh + aisle), zw, zh);
                YardZones.Add(zr);
                for (int k = 0; k < 3; k++)
                {
                    float x = zr.xMin + zw / 6f + k * zw / 3f;
                    foreach (bool south in new[] { true, false })
                    {
                        int ar = south ? r : r + 1;                  // 들어가는 가로 통로
                        string an = $"A{ar}_{zone}_{k}";
                        if (!g.Pos.ContainsKey(an)) { g.Node(an, x, az[ar]); aisleNodes[ar].Add((x, an)); }
                        float z = south ? zr.yMin + 10f : zr.yMax - 10f;
                        var slot = new SiteStand
                        {
                            Name = $"{(char)('A' + zone)}-{k + 1}{(south ? "S" : "N")}", Node = $"Y{zone}_{k}_{(south ? "S" : "N")}",
                            // 구역은 하나로 통합 (2026-12-13): Zone = 0. 칸 이름(A-1S …)은 계획 파일과 맞추려고 그대로 둔다
                            Pos = new Vector3(x, 0f, z), Yaw = south ? 0f : 180f, Zone = 0, OnGround = true,
                        };
                        YardSlots.Add(slot);
                        g.Node(slot.Node, x, z, endpointOnly: true);
                        g.Link(an, slot.Node);
                    }
                }
            }
        for (int r = 0; r <= rows; r++)
        {
            aisleNodes[r].Sort((p, q) => p.x.CompareTo(q.x));
            g.Link(aisleNodes[r].ConvertAll(p => p.n).ToArray());
        }

        // 대조립 칸 2개 (크레인이 집음). 블록 방향 = 반출대 방향(−90°)이라 크레인이 돌리지 않고 옮긴다
        float bayX = (-60f + prod.xMax) / 2f;
        Assembly.Add(new SiteStand { Name = "조립 1", Pos = new Vector3(bayX, 0f, prod.yMin + 22f), Yaw = -90f });
        Assembly.Add(new SiteStand { Name = "조립 2", Pos = new Vector3(bayX, 0f, prod.yMax - 22f), Yaw = -90f });
    }
}
