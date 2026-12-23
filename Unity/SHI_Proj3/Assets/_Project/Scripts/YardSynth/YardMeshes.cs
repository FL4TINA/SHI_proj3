using System.Collections.Generic;
using UnityEngine;

/// <summary>적치장 장면용 메시: 바닥 다각형, 층을 쌓은 블록 (UV는 m 단위 → 텍스처 반복이 실제 크기를 따른다)</summary>
public static class YardMeshes
{
    /// <summary>바닥에 깐 평평한 다각형 (높이 y). UV = 월드 (x, z) m</summary>
    public static Mesh FlatPolygon(Vector2[] poly, float y)
    {
        var verts = new Vector3[poly.Length];
        var uv = new Vector2[poly.Length];
        for (int i = 0; i < poly.Length; i++) { verts[i] = new Vector3(poly[i].x, y, poly[i].y); uv[i] = poly[i]; }
        var tris = BlockGeometry.Triangulate(poly);
        // 위를 보게: Unity 왼손 좌표에서 위에서 본 시계 방향이 앞면
        for (int t = 0; t < tris.Count; t += 3)
        {
            Vector3 a = verts[tris[t]], b = verts[tris[t + 1]], c = verts[tris[t + 2]];
            if (Vector3.Cross(b - a, c - a).y < 0f) (tris[t + 1], tris[t + 2]) = (tris[t + 2], tris[t + 1]);
        }
        var m = new Mesh { name = "Flat" };
        m.SetVertices(verts);
        m.SetUVs(0, uv);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    /// <summary>
    /// 층마다 높이가 다른 블록 메시. 메시 원점 = 블록 자기 좌표 원점의 바닥.
    /// UV: 윗면·아랫면 = (x, y) m, 옆면 = (둘레 거리, 높이) m
    /// </summary>
    public static Mesh Block(Vector2[][] layers, float[] heights)
    {
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        float y0 = 0f;
        for (int l = 0; l < layers.Length; l++)
        {
            var poly = layers[l];
            float y1 = y0 + heights[l];
            var cap = BlockGeometry.Triangulate(poly);
            for (int t = 0; t < cap.Count; t += 3)
            {
                Tri(verts, uvs, tris, poly[cap[t]], poly[cap[t + 1]], poly[cap[t + 2]], y1, Vector3.up);
                Tri(verts, uvs, tris, poly[cap[t]], poly[cap[t + 1]], poly[cap[t + 2]], y0, Vector3.down);
            }
            bool ccw = BlockGeometry.SignedArea(poly) >= 0f;
            float run = 0f;
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Length];
                Vector2 e = b - a;
                float len = e.magnitude;
                if (len < 1e-4f) continue;
                Vector2 n2 = ccw ? new Vector2(e.y, -e.x) : new Vector2(-e.y, e.x);
                Vector3 outward = new(n2.x, 0f, n2.y);
                Vector3 p0 = new(a.x, y0, a.y), p1 = new(b.x, y0, b.y), p2 = new(b.x, y1, b.y), p3 = new(a.x, y1, a.y);
                Quad(verts, uvs, tris, p0, p1, p2, p3,
                     new Vector2(run, y0), new Vector2(run + len, y0), new Vector2(run + len, y1), new Vector2(run, y1), outward);
                run += len;
            }
            y0 = y1;
        }
        var m = new Mesh { name = "YardBlock" };
        if (verts.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.SetVertices(verts);
        m.SetUVs(0, uvs);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static void Tri(List<Vector3> v, List<Vector2> uv, List<int> t, Vector2 a, Vector2 b, Vector2 c, float y, Vector3 want)
    {
        Vector3 A = new(a.x, y, a.y), B = new(b.x, y, b.y), C = new(c.x, y, c.y);
        Vector2 ua = a, ub = b, uc = c;
        if (Vector3.Dot(Vector3.Cross(B - A, C - A), want) < 0f) { (B, C) = (C, B); (ub, uc) = (uc, ub); }
        int i = v.Count;
        v.Add(A); v.Add(B); v.Add(C);
        uv.Add(ua); uv.Add(ub); uv.Add(uc);
        t.Add(i); t.Add(i + 1); t.Add(i + 2);
    }

    static void Quad(List<Vector3> v, List<Vector2> uv, List<int> t, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
                     Vector2 u0, Vector2 u1, Vector2 u2, Vector2 u3, Vector3 want)
    {
        int i = v.Count;
        v.Add(p0); v.Add(p1); v.Add(p2); v.Add(p3);
        uv.Add(u0); uv.Add(u1); uv.Add(u2); uv.Add(u3);
        bool flip = Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), want) < 0f;
        if (!flip) { t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3); }
        else { t.Add(i); t.Add(i + 2); t.Add(i + 1); t.Add(i); t.Add(i + 3); t.Add(i + 2); }
    }
}
