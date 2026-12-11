using System.Collections.Generic;
using UnityEngine;

/// <summary>System.Random 편의 함수 (UnityEngine.Random은 시드 재현이 전역 상태에 묶여 쓰지 않는다)</summary>
public static class RandomExt
{
    public static float U(this System.Random r, float a, float b) => a + (float)r.NextDouble() * (b - a);
    public static bool Chance(this System.Random r, float p) => r.NextDouble() < p;
    public static T Pick<T>(this System.Random r, IList<T> list) => list[r.Next(list.Count)];

    /// <summary>표준 정규분포 (Box–Muller)</summary>
    public static float Gauss(this System.Random r)
    {
        double u1 = 1.0 - r.NextDouble(), u2 = r.NextDouble();
        return (float)(System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * System.Math.Cos(2.0 * System.Math.PI * u2));
    }
}

/// <summary>
/// 블록 한 개의 모양 (블록 자기 좌표: x = 길이 방향, y = 폭 방향, 외접 사각형 가운데가 원점, 단위 m).
/// 층은 아래 → 위. 위층은 늘 맨 아래 층 안쪽에 있다 → 위에서 본 면적(footprint) = 맨 아래 층 넓이.
///
/// 설명서 v0.4: 종류 × 위에서 본 윤곽
///   종류  flat 평블록 (낮음 2 ~ 3.5 m, 1 ~ 2층) · curved 곡블록 (3 ~ 5 m, 2 ~ 3층으로 좁아짐)
///         superstructure 상부구조 (test_ood 전용, 계단형 3 ~ 5층, 높이 범위 밖)
///   윤곽  rect 사각형 · l_shape 한 모서리를 잘라낸 L형 · chamfered 모서리 깎은 팔각형 · arc 한쪽 긴 변이 휜 곡선 윤곽
///   치수  윤곽을 감싸는 사각형이 정확히 길이 12 ~ 20 × 폭 10 ~ 16 m (폭 ≤ 길이)
/// </summary>
public class YardBlockShape
{
    public string Type, Outline;
    public Vector2[][] Layers;      // 층 다각형 (아래 → 위)
    public float[] LayerHeights;    // 층마다 높이 m
    public Vector2[][] Parts;       // 맨 아래 층을 볼록 다각형으로 나눈 것 (충돌 검사용)
    public float Length, Width, Height, FootprintArea;

    /// <param name="sizeScale">1 = 범위 전체에서 뽑기, 0에 가까울수록 최소 치수 쪽 (자리가 없을 때 작은 블록으로)</param>
    /// <param name="fitWidth">0보다 크면 폭을 이 값에 맞춘다 (줄 채우기에서 줄 높이를 꽉 채우려고)</param>
    public static YardBlockShape Make(string type, string outline, System.Random r, float sizeScale = 1f, float fitWidth = 0f)
    {
        if (type == "superstructure") outline = "rect";
        float L = Mathf.Lerp(YardSynthSpec.BlockLengthMin, r.U(YardSynthSpec.BlockLengthMin, YardSynthSpec.BlockLengthMax), sizeScale);
        float W = fitWidth > 0f
            ? Mathf.Clamp(fitWidth * r.U(0.94f, 1f), YardSynthSpec.BlockWidthMin, YardSynthSpec.BlockWidthMax)
            : Mathf.Lerp(YardSynthSpec.BlockWidthMin, r.U(YardSynthSpec.BlockWidthMin, Mathf.Min(YardSynthSpec.BlockWidthMax, L)), sizeScale);
        L = Mathf.Max(L, W);

        // 맨 아래 층 윤곽과 볼록 조각
        Vector2[] bottom;
        Vector2[][] parts;
        Vector2[] upperBase;   // 위층을 줄여 만들 볼록 다각형 (아래 층 안쪽)
        bool symmetric = true; // 가로·세로 대칭이면 위층을 가로·세로 따로 줄여도 안쪽에 남는다
        switch (outline)
        {
            case "chamfered":
            {
                float c = Mathf.Min(r.U(0.8f, 2.5f), W * 0.2f);
                bottom = new[]
                {
                    new Vector2(-L / 2 + c, -W / 2), new Vector2(L / 2 - c, -W / 2), new Vector2(L / 2, -W / 2 + c), new Vector2(L / 2, W / 2 - c),
                    new Vector2(L / 2 - c, W / 2), new Vector2(-L / 2 + c, W / 2), new Vector2(-L / 2, W / 2 - c), new Vector2(-L / 2, -W / 2 + c),
                };
                parts = new[] { bottom };
                upperBase = bottom;
                break;
            }
            case "l_shape":
            {
                float nw = L * r.U(0.3f, 0.5f), nh = W * r.U(0.3f, 0.5f);   // 잘라낸 모서리 (오른쪽 위)
                float x0 = -L / 2, x1 = L / 2, y0 = -W / 2, y1 = W / 2;
                bottom = new[]
                {
                    new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1 - nh), new Vector2(x1 - nw, y1 - nh), new Vector2(x1 - nw, y1), new Vector2(x0, y1),
                };
                var partA = Poly2D.RectPoly(Rect.MinMaxRect(x0, y0, x1, y1 - nh));        // 아래 긴 띠
                var partB = Poly2D.RectPoly(Rect.MinMaxRect(x0, y1 - nh, x1 - nw, y1));    // 왼쪽 위 팔
                parts = new[] { partA, partB };
                upperBase = r.Chance(0.5f) ? partA : partB;
                break;
            }
            case "arc":
                bottom = Arc(r, L, W);
                parts = new[] { bottom };
                upperBase = bottom;
                symmetric = false;
                break;
            default:
                bottom = Poly2D.RectPoly(new Rect(-L / 2, -W / 2, L, W));
                parts = new[] { bottom };
                upperBase = bottom;
                break;
        }

        var layers = new List<Vector2[]> { bottom };
        var heights = new List<float>();
        switch (type)
        {
            case "superstructure":
                Superstructure(r, L, W, layers, heights);
                break;
            case "curved":
            {
                int n = r.Next(2, 4);
                float H = r.U(3f, YardSynthSpec.BlockHeightMax);
                for (int k = 0; k < n; k++)
                {
                    heights.Add(H / n);
                    if (k == 0) continue;
                    float sc = r.U(0.82f, 0.95f);   // 같은 비율로 줄여야 볼록 다각형 안쪽에 남는다
                    layers.Add(Scale(k == 1 ? upperBase : layers[k - 1], sc, sc));
                }
                break;
            }
            default:   // flat
            {
                float H = r.U(YardSynthSpec.BlockHeightMin, 3.5f);
                if (r.Chance(0.35f))   // 위에 올린 칸막이·보강재 층
                {
                    float sx = r.U(0.6f, 0.9f), sy = symmetric ? r.U(0.6f, 0.9f) : sx;
                    layers.Add(Scale(upperBase, sx, sy));
                    heights.Add(H * 0.65f);
                    heights.Add(H * 0.35f);
                }
                else heights.Add(H);
                break;
            }
        }

        var s = new YardBlockShape { Type = type, Outline = outline, Layers = layers.ToArray(), LayerHeights = heights.ToArray(), Parts = parts };
        Rect b = BlockGeometry.Bounds(bottom);
        s.Length = Mathf.Max(b.width, b.height);   // 윤곽을 감싸는 사각형 (블록 자기 좌표)
        s.Width = Mathf.Min(b.width, b.height);
        s.Height = 0f;
        foreach (float h in s.LayerHeights) s.Height += h;
        s.FootprintArea = Poly2D.Area(bottom);
        return s;
    }

    /// <summary>곡선 윤곽: 아래 변은 곧고, 위 변이 한쪽으로 좁아지며 바깥으로 불룩하게 휜다 (볼록). 감싸는 사각형을 정확히 L × W로 맞춘다</summary>
    static Vector2[] Arc(System.Random r, float L, float W)
    {
        float taper = r.U(0.45f, 0.85f);          // 좁은 쪽 끝의 폭 비율
        float sag = r.U(0.12f, 0.3f) * W;         // 휜 변이 바깥으로 불룩한 정도
        var pts = new List<Vector2> { new(-L / 2, -W / 2), new(L / 2, -W / 2) };
        Vector2 c0 = new(L / 2, -W / 2 + W * taper), c1 = new(-L / 2, W / 2);
        Vector2 mid = (c0 + c1) / 2f, dir = (c1 - c0).normalized, outward = new(dir.y, -dir.x);
        if (Vector2.Dot(outward, mid) < 0f) outward = -outward;   // 가운데(원점) 반대쪽이 바깥
        const int seg = 12;
        for (int i = 0; i <= seg; i++)
        {
            float t = i / (float)seg;
            pts.Add(Vector2.Lerp(c0, c1, t) + outward * (sag * 4f * t * (1f - t)));
        }
        var p = Center(pts.ToArray());
        Rect b = BlockGeometry.Bounds(p);
        for (int i = 0; i < p.Length; i++) p[i] = new Vector2(p[i].x * L / b.width, p[i].y * W / b.height);   // 가로·세로 따로 늘려도 볼록은 유지
        return p;
    }

    /// <summary>상부구조(test_ood): 위로 갈수록 변마다 0.5 ~ 2.5 m씩 들어가는 계단형 3 ~ 5층</summary>
    static void Superstructure(System.Random r, float L, float W, List<Vector2[]> layers, List<float> heights)
    {
        int n = r.Next(3, 6);
        Rect rect = new(-L / 2, -W / 2, L, W);
        for (int k = 0; k < n; k++)
        {
            if (k > 0) layers.Add(Poly2D.RectPoly(rect));
            heights.Add(r.U(2.5f, 3.2f));
            float l = r.U(0.5f, 2.5f), rr = r.U(0.5f, 2.5f), b = r.U(0.5f, 2.5f), t = r.U(0.5f, 2.5f);
            var next = Rect.MinMaxRect(rect.xMin + l, rect.yMin + b, rect.xMax - rr, rect.yMax - t);
            if (next.width < 4f || next.height < 4f) next = Poly2D.Shrink(rect, 0.5f);
            rect = next;
        }
    }

    /// <summary>외접 사각형 가운데를 원점으로</summary>
    static Vector2[] Center(Vector2[] p)
    {
        Vector2 c = BlockGeometry.Bounds(p).center;
        var o = new Vector2[p.Length];
        for (int i = 0; i < p.Length; i++) o[i] = p[i] - c;
        return o;
    }

    /// <summary>볼록 다각형을 꼭짓점 평균(안쪽 점) 기준으로 축소 → 원래 다각형 안에 들어간다</summary>
    static Vector2[] Scale(Vector2[] p, float sx, float sy)
    {
        Vector2 c = Vector2.zero;
        foreach (var v in p) c += v;
        c /= p.Length;
        var o = new Vector2[p.Length];
        for (int i = 0; i < p.Length; i++) o[i] = c + Vector2.Scale(p[i] - c, new Vector2(sx, sy));
        return o;
    }
}
