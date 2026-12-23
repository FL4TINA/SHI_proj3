using UnityEngine;

/// <summary>바닥 평면(x, z → Vector2 x, y) 다각형 계산. 블록 배치 충돌 검사용 (순수 C#)</summary>
public static class Poly2D
{
    public static float Area(Vector2[] p) => Mathf.Abs(BlockGeometry.SignedArea(p));

    /// <summary>원점 기준 회전(도, 반시계) 후 pos만큼 이동</summary>
    public static Vector2[] Transform(Vector2[] p, Vector2 pos, float angleDeg)
    {
        float a = angleDeg * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
        var o = new Vector2[p.Length];
        for (int i = 0; i < p.Length; i++) o[i] = new Vector2(c * p[i].x - s * p[i].y, s * p[i].x + c * p[i].y) + pos;
        return o;
    }

    public static Rect Bounds(Vector2[] p) => BlockGeometry.Bounds(p);

    /// <summary>
    /// 볼록 다각형 둘이 gap보다 가까운가 (분리축 검사). 어떤 축에서든 gap 이상 떨어져 있으면 false.
    /// 분리축 거리는 실제 거리보다 작거나 같으므로 "가깝다"고 보수적으로 판정한다
    /// </summary>
    public static bool Near(Vector2[] a, Vector2[] b, float gap)
    {
        return !SeparatedOnAxes(a, a, b, gap) && !SeparatedOnAxes(b, a, b, gap);
    }

    static bool SeparatedOnAxes(Vector2[] edgesOf, Vector2[] a, Vector2[] b, float gap)
    {
        for (int i = 0; i < edgesOf.Length; i++)
        {
            Vector2 e = edgesOf[(i + 1) % edgesOf.Length] - edgesOf[i];
            if (e.sqrMagnitude < 1e-10f) continue;
            Vector2 n = new Vector2(-e.y, e.x).normalized;
            Project(a, n, out float aMin, out float aMax);
            Project(b, n, out float bMin, out float bMax);
            if (bMin - aMax >= gap || aMin - bMax >= gap) return true;
        }
        return false;
    }

    static void Project(Vector2[] p, Vector2 n, out float min, out float max)
    {
        min = max = Vector2.Dot(p[0], n);
        for (int i = 1; i < p.Length; i++)
        {
            float d = Vector2.Dot(p[i], n);
            if (d < min) min = d; else if (d > max) max = d;
        }
    }

    /// <summary>볼록 부품 목록 둘 중 어느 쌍이라도 가까운가</summary>
    public static bool Near(Vector2[][] a, Vector2[][] b, float gap)
    {
        foreach (var pa in a)
            foreach (var pb in b)
                if (Near(pa, pb, gap)) return true;
        return false;
    }

    public static bool Inside(Rect r, Vector2[] p)
    {
        foreach (var v in p) if (!r.Contains(v)) return false;
        return true;
    }

    public static Vector2[] RectPoly(Rect r) =>
        new[] { new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax) };

    public static Rect Shrink(Rect r, float m) => Rect.MinMaxRect(r.xMin + m, r.yMin + m, r.xMax - m, r.yMax - m);
}
