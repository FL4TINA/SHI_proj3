using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 블록 층 다각형 계산 (순수 C#, 씬 없이 테스트 가능). 평면 좌표는 작업장 (x, y), 단위 m.
///
/// 놓기 규칙 (대회 utils.Block과 같음): 기준점 = 첫 층의 첫 꼭짓점(원본에서 늘 (0, 0)).
///   위치 (x, y)에 놓으면 모든 층을 (x − 기준점.x, y − 기준점.y)만큼 옮긴다. 층끼리 상대 위치는 그대로.
/// 층 번호 0이 맨 아래. 층 높이는 원본에 없어 LayerHeight로 정한다.
/// </summary>
public static class BlockGeometry
{
    // TODO(팀 확정) 블록 한 층 높이 m. 원본은 층 수만 주고 높이는 없다 (모든 층 높이가 같다는 가정만 있음)
    public const float LayerHeight = 3f;

    /// <summary>한 방향(orient)의 층 다각형, 기준점이 (0, 0)이 되도록 옮긴 것</summary>
    public static Vector2[][] LocalLayers(BlockDto block, int orient)
    {
        var raw = block.shape[orient].layers;
        var layers = new Vector2[raw.Length][];
        Vector2 refPt = raw.Length > 0 && raw[0].Length > 0 ? new Vector2(raw[0][0][0], raw[0][0][1]) : Vector2.zero;
        for (int l = 0; l < raw.Length; l++)
        {
            layers[l] = new Vector2[raw[l].Length];
            for (int k = 0; k < raw[l].Length; k++) layers[l][k] = new Vector2(raw[l][k][0], raw[l][k][1]) - refPt;
        }
        return layers;
    }

    /// <summary>다각형의 축 정렬 외접 사각형</summary>
    public static Rect Bounds(Vector2[] poly)
    {
        if (poly == null || poly.Length == 0) return new Rect();
        Vector2 min = poly[0], max = poly[0];
        foreach (var p in poly) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    /// <summary>모든 층을 합친 외접 사각형 (위에서 본 블록 전체 자리)</summary>
    public static Rect UnionBounds(Vector2[][] layers)
    {
        bool any = false;
        Rect r = new();
        foreach (var l in layers)
        {
            if (l == null || l.Length == 0) continue;
            Rect b = Bounds(l);
            r = any ? Rect.MinMaxRect(Mathf.Min(r.xMin, b.xMin), Mathf.Min(r.yMin, b.yMin), Mathf.Max(r.xMax, b.xMax), Mathf.Max(r.yMax, b.yMax)) : b;
            any = true;
        }
        return r;
    }

    /// <summary>부호 있는 넓이 (반시계 +)</summary>
    public static float SignedArea(Vector2[] poly)
    {
        float a = 0f;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++) a += poly[j].x * poly[i].y - poly[i].x * poly[j].y;
        return a / 2f;
    }

    /// <summary>
    /// 오목 다각형도 되는 귀 자르기 삼각 분할. 반시계로 맞춘 꼭짓점 번호 삼각형 목록 (원본 번호).
    /// 귀를 못 찾으면(자기 교차 등) 남은 꼭짓점을 부채꼴로 채운다
    /// </summary>
    public static List<int> Triangulate(Vector2[] poly)
    {
        var tris = new List<int>();
        int n = poly.Length;
        if (n < 3) return tris;
        var idx = new List<int>(n);
        if (SignedArea(poly) >= 0f) for (int i = 0; i < n; i++) idx.Add(i);
        else for (int i = n - 1; i >= 0; i--) idx.Add(i);

        int guard = 0;
        while (idx.Count > 3 && guard++ < n * n)
        {
            bool clipped = false;
            for (int k = 0; k < idx.Count; k++)
            {
                int a = idx[(k + idx.Count - 1) % idx.Count], b = idx[k], c = idx[(k + 1) % idx.Count];
                if (Cross(poly[a], poly[b], poly[c]) <= 1e-7f) continue;   // 오목하거나 일직선
                bool inside = false;
                foreach (int p in idx)
                {
                    if (p == a || p == b || p == c) continue;
                    if (InTriangle(poly[p], poly[a], poly[b], poly[c])) { inside = true; break; }
                }
                if (inside) continue;
                tris.Add(a); tris.Add(b); tris.Add(c);
                idx.RemoveAt(k);
                clipped = true;
                break;
            }
            if (!clipped) break;
        }
        for (int k = 1; k + 1 < idx.Count; k++) { tris.Add(idx[0]); tris.Add(idx[k]); tris.Add(idx[k + 1]); }
        return tris;
    }

    static float Cross(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

    static bool InTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c) =>
        Cross(a, b, p) >= 0f && Cross(b, c, p) >= 0f && Cross(c, a, p) >= 0f;

    /// <summary>
    /// 층 다각형들을 층 높이만큼 올려 쌓은 메시 (평면 (x, y) → Unity (x, 높이, z = y)). 면마다 꼭짓점을 따로 둬서 모서리가 각지게 보인다.
    /// 메시 원점 = 블록 기준점 바닥
    /// </summary>
    public static Mesh BuildMesh(Vector2[][] layers, float layerHeight = LayerHeight)
    {
        var verts = new List<Vector3>();
        var tris = new List<int>();
        for (int l = 0; l < layers.Length; l++)
        {
            var poly = layers[l];
            if (poly == null || poly.Length < 3) continue;
            float y0 = l * layerHeight, y1 = (l + 1) * layerHeight;
            var cap = Triangulate(poly);
            // 윗면·아랫면
            foreach (var (y, up) in new[] { (y1, Vector3.up), (y0, Vector3.down) })
                for (int t = 0; t < cap.Count; t += 3)
                    AddTri(verts, tris, P(poly[cap[t]], y), P(poly[cap[t + 1]], y), P(poly[cap[t + 2]], y), up);
            // 옆면: 변마다 바깥을 보는 사각형
            bool ccw = SignedArea(poly) >= 0f;
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Length];
                Vector2 e = b - a;
                if (e.sqrMagnitude < 1e-8f) continue;
                Vector2 n2 = ccw ? new Vector2(e.y, -e.x) : new Vector2(-e.y, e.x);   // 반시계면 오른쪽이 바깥
                Vector3 outward = new(n2.x, 0f, n2.y);
                AddTri(verts, tris, P(a, y0), P(b, y0), P(b, y1), outward);
                AddTri(verts, tris, P(a, y0), P(b, y1), P(a, y1), outward);
            }
        }
        var mesh = new Mesh { name = "Block" };
        if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Vector3 P(Vector2 p, float y) => new(p.x, y, p.y);

    /// <summary>삼각형 하나. 앞면(Unity: 법선 = (b − a) × (c − a))이 want 쪽을 보도록 순서를 맞춘다</summary>
    static void AddTri(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 want)
    {
        if (Vector3.Dot(Vector3.Cross(b - a, c - a), want) < 0f) (b, c) = (c, b);
        int i = verts.Count;
        verts.Add(a); verts.Add(b); verts.Add(c);
        tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
    }
}
