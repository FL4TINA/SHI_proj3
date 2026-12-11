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
/// 종류 (설명서 4장):
///   flat           평블록: 직사각형(일부 모서리 따냄), 낮음 1.2 ~ 4 m
///   curved         곡블록: 한쪽 긴 변이 휘고 한쪽 끝이 좁아짐, 2 ~ 3층 4 ~ 10 m
///   l_shape        L형: 한 모서리를 잘라낸 모양, 3 ~ 8 m
///   superstructure 상부구조(test_ood 전용): 위로 갈수록 작아지는 계단형 3 ~ 5층
/// </summary>
public class YardBlockShape
{
    public string Type;
    public Vector2[][] Layers;      // 층 다각형 (아래 → 위)
    public float[] LayerHeights;    // 층마다 높이 m
    public Vector2[][] Parts;       // 맨 아래 층을 볼록 다각형으로 나눈 것 (충돌 검사용)
    public float Length, Width, Height, FootprintArea;

    /// <param name="fitWidth">0보다 크면 평블록 폭을 이 값에 맞춘다 (줄 채우기에서 줄 높이를 꽉 채우려고)</param>
    public static YardBlockShape Make(string type, System.Random r, float sizeScale = 1f, float fitWidth = 0f)
    {
        var s = type switch
        {
            "flat" => Flat(r, sizeScale, fitWidth),
            "curved" => Curved(r, sizeScale),
            "l_shape" => LShape(r, sizeScale),
            "superstructure" => Superstructure(r, sizeScale),
            _ => throw new System.ArgumentException("알 수 없는 블록 종류: " + type),
        };
        s.Type = type;
        Rect b = BlockGeometry.Bounds(s.Layers[0]);
        s.Length = Mathf.Max(b.width, b.height);   // 길이 = 긴 변 (위에서 본 외접 사각형, 블록 자기 좌표)
        s.Width = Mathf.Min(b.width, b.height);
        s.Height = 0f;
        foreach (float h in s.LayerHeights) s.Height += h;
        s.FootprintArea = Poly2D.Area(s.Layers[0]);
        return s;
    }

    static float Len(System.Random r, float min, float max, float scale) =>
        Mathf.Max(YardSynthSpec.BlockLengthMin, r.U(min, max) * scale);

    static YardBlockShape Flat(System.Random r, float scale, float fitWidth)
    {
        float L = Len(r, YardSynthSpec.BlockLengthMin, YardSynthSpec.BlockLengthMax, scale);
        float W = fitWidth > 0f ? Mathf.Clamp(fitWidth * r.U(0.94f, 1f), 6f, 22f) : Mathf.Clamp(L * r.U(0.45f, 0.9f), 6f, 22f);
        if (fitWidth > 0f) L = Mathf.Max(L, W * r.U(1f, 1.6f));   // 줄에 맞춘 블록도 길이가 폭보다 길게
        Vector2[] bottom;
        if (r.Chance(0.3f))
        {
            float c = r.U(0.6f, 2.0f);   // 모서리 따냄 (팔각형, 볼록)
            bottom = new[]
            {
                new Vector2(-L / 2 + c, -W / 2), new Vector2(L / 2 - c, -W / 2), new Vector2(L / 2, -W / 2 + c), new Vector2(L / 2, W / 2 - c),
                new Vector2(L / 2 - c, W / 2), new Vector2(-L / 2 + c, W / 2), new Vector2(-L / 2, W / 2 - c), new Vector2(-L / 2, -W / 2 + c),
            };
        }
        else bottom = Poly2D.RectPoly(new Rect(-L / 2, -W / 2, L, W));

        var layers = new List<Vector2[]> { bottom };
        var heights = new List<float> { r.U(1.2f, 2.5f) };
        if (r.Chance(0.35f))   // 위에 올린 칸막이·보강재 층 (안쪽으로 들어감)
        {
            layers.Add(Scale(bottom, r.U(0.6f, 0.9f), r.U(0.6f, 0.9f)));
            heights.Add(r.U(0.8f, 1.5f));
        }
        return new YardBlockShape { Layers = layers.ToArray(), LayerHeights = heights.ToArray(), Parts = new[] { bottom } };
    }

    static YardBlockShape Curved(System.Random r, float scale)
    {
        float L = Len(r, YardSynthSpec.BlockLengthMin, 24f, scale);
        float W = Mathf.Clamp(L * r.U(0.5f, 0.9f), 6f, 20f);
        float taper = r.U(0.5f, 1.0f);            // 좁은 쪽 끝의 폭 비율
        float sag = r.U(0.12f, 0.3f) * W;         // 휜 변이 바깥으로 불룩한 정도
        // 아래 변은 곧고, 위 변이 (L/2, −W/2 + W·taper) → (−L/2, W/2)로 불룩하게 휜다 → 볼록 다각형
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
        var bottom = Center(pts.ToArray());

        int n = r.Next(2, 4);
        float total = r.U(4f, 10f);
        var layers = new Vector2[n][];
        var heights = new float[n];
        layers[0] = bottom;
        for (int k = 0; k < n; k++)
        {
            heights[k] = total / n;
            if (k > 0) { float s = r.U(0.86f, 0.97f); layers[k] = Scale(layers[k - 1], s, s); }   // 같은 비율이어야 안쪽에 남는다
        }
        return new YardBlockShape { Layers = layers, LayerHeights = heights, Parts = new[] { bottom } };
    }

    static YardBlockShape LShape(System.Random r, float scale)
    {
        float L = Len(r, 10f, YardSynthSpec.BlockLengthMax, scale);
        float W = Mathf.Clamp(L * r.U(0.5f, 0.9f), 8f, 24f);
        float nw = L * r.U(0.35f, 0.6f), nh = W * r.U(0.35f, 0.6f);   // 잘라낸 모서리 (오른쪽 위)
        float x0 = -L / 2, x1 = L / 2, y0 = -W / 2, y1 = W / 2;
        var bottom = new[]
        {
            new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1 - nh), new Vector2(x1 - nw, y1 - nh), new Vector2(x1 - nw, y1), new Vector2(x0, y1),
        };
        var partA = Poly2D.RectPoly(Rect.MinMaxRect(x0, y0, x1, y1 - nh));        // 아래 긴 띠
        var partB = Poly2D.RectPoly(Rect.MinMaxRect(x0, y1 - nh, x1 - nw, y1));    // 왼쪽 위 팔

        var layers = new List<Vector2[]> { bottom };
        float total = r.U(3f, 8f);
        var heights = new List<float>();
        if (r.Chance(0.5f))
        {
            heights.Add(total * 0.6f);
            var arm = r.Chance(0.5f) ? partA : partB;
            layers.Add(Scale(arm, r.U(0.75f, 0.95f), r.U(0.75f, 0.95f)));   // 볼록 띠를 가운데 기준으로 줄임 → 아래 층 안
            heights.Add(total * 0.4f);
        }
        else heights.Add(total);
        return new YardBlockShape { Layers = layers.ToArray(), LayerHeights = heights.ToArray(), Parts = new[] { partA, partB } };
    }

    static YardBlockShape Superstructure(System.Random r, float scale)
    {
        float L = Mathf.Max(YardSynthSpec.BlockLengthMin, r.U(10f, 22f) * scale);
        float W = Mathf.Clamp(L * r.U(0.55f, 0.85f), 8f, 16f);
        int n = r.Next(3, 6);
        var layers = new Vector2[n][];
        var heights = new float[n];
        Rect rect = new(-L / 2, -W / 2, L, W);
        for (int k = 0; k < n; k++)
        {
            layers[k] = Poly2D.RectPoly(rect);
            heights[k] = r.U(2.5f, 3.2f);
            // 다음 층: 변마다 따로 0.5 ~ 2.5 m 들여서 계단처럼 (최소 4 m)
            float l = r.U(0.5f, 2.5f), rr = r.U(0.5f, 2.5f), b = r.U(0.5f, 2.5f), t = r.U(0.5f, 2.5f);
            var next = Rect.MinMaxRect(rect.xMin + l, rect.yMin + b, rect.xMax - rr, rect.yMax - t);
            if (next.width < 4f || next.height < 4f) next = Poly2D.Shrink(rect, 0.5f);
            rect = next;
        }
        return new YardBlockShape { Layers = layers, LayerHeights = heights, Parts = new[] { layers[0] } };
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
