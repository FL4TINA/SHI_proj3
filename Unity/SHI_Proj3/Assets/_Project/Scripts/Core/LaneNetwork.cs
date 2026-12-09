using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// AGV 일방통행 레인망 (순수 C#). 레인 폭이 AGV 한 대라서 양방향이면 마주 보고 서는 교착이 생긴다 →
/// 실제 GTP 창고처럼 레인마다 방향을 정하고, 경로는 그 방향을 지키는 최단 경로(다익스트라)로 찾는다.
///
/// 레인: 가로 레인 7개(z 19.4 ~ 41.0, StorageGrid.HorizontalLaneZs) + 세로 레인 6개
///   (블록 사이 4개 x ±4.2 ±12.6, 보관 구역 양옆 바깥 둘레 x ±21.6).
/// 방향 (도시 격자처럼 번갈아, 바깥 둘레는 한 바퀴 도는 고리):
///   가로: 앞 레인(19.4) +x(왼→오), 그다음부터 −x, +x … 번갈아, 맨 뒤 레인(41.0)은 −x
///   세로: 왼쪽 둘레(−21.6) −z(뒤→앞), 오른쪽 둘레(+21.6) +z, 안쪽 −12.6 +z, −4.2 −z, 4.2 +z, 12.6 −z
///   → 둘레가 반시계 고리(앞 +x → 오른쪽 +z → 뒤 −x → 왼쪽 −z)이고 모든 가로 레인이 둘레에서 둘레로 이어져 어디서든 어디로든 갈 수 있다.
/// 둘레 바깥(둘레 레인보다 바깥 x, 또는 뒤 레인보다 뒤 z — 주차 자리로 가는 짧은 가지)은 양방향 (주인 AGV만 씀).
/// 구역(GridZone)마다 하나씩. 상온 구역 숫자는 위 설명 그대로, 냉동 구역은 블록 1열이라 세로 레인이 둘레 2개뿐이다.
/// 칸 접근점·정차 칸 앞·주차 자리 같은 임의의 점은 그 점이 놓인 레인에 마디로 끼워 넣는다.
/// </summary>
public sealed class LaneNetwork
{
    const float Eps = 0.05f;

    readonly GridZone zone;
    float[] zs, xs;

    public LaneNetwork(GridZone zone) { this.zone = zone; }

    /// <summary>가로 레인 z (앞 → 뒤 순서. 상온은 오름차순, Dir −1 구역은 내림차순)</summary>
    public float[] Zs => zs ??= zone.HorizontalLaneZs();

    /// <summary>세로 레인 x (오름차순, 양 끝이 둘레)</summary>
    public float[] Xs
    {
        get
        {
            if (xs != null) return xs;
            var list = new List<float>(zone.VerticalLaneXs()) { zone.PerimeterLeft, zone.PerimeterRight };
            return xs = Sorted(list.ToArray());
        }
    }

    /// <summary>가로 레인 k의 진행 방향 (+1 = +x, −1 = −x)</summary>
    public int HorizontalDir(int k) => k == Zs.Length - 1 ? -1 : k % 2 == 0 ? 1 : -1;

    /// <summary>세로 레인 m의 진행 방향 (+1 = +z, −1 = −z). 앞 → 뒤 기준 방향에 구역 Dir을 곱한다 (Dir −1 구역은 z로 거울)</summary>
    public int VerticalDir(int m) => zone.Dir * (m == 0 ? -1 : m == Xs.Length - 1 ? 1 : m % 2 == 1 ? 1 : -1);

    static float[] Sorted(float[] a) { System.Array.Sort(a); return a; }

    /// <summary>레인망 바깥 가지 (주차 자리 쪽) 위의 점인가</summary>
    bool OnSpur(Vector2 n) => n.x < zone.PerimeterLeft - Eps || n.x > zone.PerimeterRight + Eps || (n.y - Zs[Zs.Length - 1]) * zone.Dir > Eps;

    /// <summary>
    /// from → to 경로 (출발점 빼고, 꺾이는 점 + 도착점). 두 점 모두 레인 위에 있어야 한다. 못 찾으면 null
    /// </summary>
    public List<Vector3> Route(Vector3 from, Vector3 to)
    {
        // 마디: 레인 교차점 + 출발 + 도착 (겹치면 하나로)
        var nodes = new List<Vector2>();
        foreach (float z in Zs) foreach (float x in Xs) nodes.Add(new Vector2(x, z));
        int start = AddNode(nodes, new Vector2(from.x, from.z));
        int goal = AddNode(nodes, new Vector2(to.x, to.z));
        if (start == goal) return new List<Vector3>();

        // 간선: 레인마다 그 위의 마디를 정렬해 이웃끼리 방향대로 잇는다
        var edges = new List<int>[nodes.Count];
        for (int i = 0; i < nodes.Count; i++) edges[i] = new List<int>();
        for (int k = 0; k < Zs.Length; k++)
            Link(nodes, edges, n => Mathf.Abs(n.y - Zs[k]) < Eps, n => n.x, HorizontalDir(k));
        for (int m = 0; m < Xs.Length; m++)
            Link(nodes, edges, n => Mathf.Abs(n.x - Xs[m]) < Eps, n => n.y, VerticalDir(m));

        // 다익스트라 (마디 50개 안팎이라 단순 배열)
        int count = nodes.Count;
        var dist = new float[count];
        var prev = new int[count];
        var done = new bool[count];
        for (int i = 0; i < count; i++) { dist[i] = float.MaxValue; prev[i] = -1; }
        dist[start] = 0f;
        for (int iter = 0; iter < count; iter++)
        {
            int u = -1;
            for (int i = 0; i < count; i++) if (!done[i] && (u < 0 || dist[i] < dist[u])) u = i;
            if (u < 0 || dist[u] == float.MaxValue) break;
            if (u == goal) break;
            done[u] = true;
            foreach (int v in edges[u])
            {
                float d = dist[u] + Vector2.Distance(nodes[u], nodes[v]);
                if (d < dist[v]) { dist[v] = d; prev[v] = u; }
            }
        }
        if (prev[goal] < 0) return null;

        var chain = new List<Vector2>();
        for (int v = goal; v >= 0; v = prev[v]) chain.Add(nodes[v]);
        chain.Reverse();

        // 같은 직선 위 중간 마디는 빼서 꺾이는 점만 남긴다 (직선마다 한 번에 달림)
        var path = new List<Vector3>();
        for (int i = 1; i < chain.Count; i++)
        {
            bool last = i == chain.Count - 1;
            if (!last)
            {
                Vector2 a = chain[i] - chain[i - 1], b = chain[i + 1] - chain[i];
                if (Mathf.Abs(a.x * b.y - a.y * b.x) < 1e-4f && Vector2.Dot(a, b) > 0f) continue;
            }
            path.Add(new Vector3(chain[i].x, 0f, chain[i].y));
        }
        return path;
    }

    static int AddNode(List<Vector2> nodes, Vector2 p)
    {
        for (int i = 0; i < nodes.Count; i++) if ((nodes[i] - p).sqrMagnitude < Eps * Eps) return i;
        nodes.Add(p);
        return nodes.Count - 1;
    }

    /// <summary>한 레인 위 마디를 좌표순으로 이어 방향대로 간선을 넣는다. 둘레 바깥 가지는 양방향</summary>
    void Link(List<Vector2> nodes, List<int>[] edges, System.Func<Vector2, bool> onLane, System.Func<Vector2, float> along, int dir)
    {
        var on = new List<int>();
        for (int i = 0; i < nodes.Count; i++) if (onLane(nodes[i])) on.Add(i);
        on.Sort((a, b) => along(nodes[a]).CompareTo(along(nodes[b])));
        for (int i = 0; i + 1 < on.Count; i++)
        {
            int a = on[i], b = on[i + 1];
            bool spur = OnSpur(nodes[a]) || OnSpur(nodes[b]);
            if (spur || dir > 0) edges[a].Add(b);
            if (spur || dir < 0) edges[b].Add(a);
        }
    }
}
