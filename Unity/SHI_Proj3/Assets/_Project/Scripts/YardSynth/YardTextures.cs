using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 바닥·블록 텍스처를 코드로 만든다 (외부 이미지 없음, 이음매 없이 반복되는 주기 노이즈).
/// 한 번 만들면 재사용하고, 장면마다 색조·UV 위치만 바꿔 다양하게 보이게 한다.
/// </summary>
public static class YardTextures
{
    const int Size = 512;
    static readonly Dictionary<string, Texture2D> cache = new();

    /// <summary>텍스처 한 장이 덮는 실제 길이 m</summary>
    public static float TileMeters(string kind) => kind switch
    {
        "concrete" or "concrete_wet" => 6f,
        "asphalt" => 8f,
        "soil" => 10f,
        "gravel" => 6f,
        "grass" => 12f,
        "snow" => 10f,
        "block" => 4f,
        _ => 8f,
    };

    public static Texture2D Get(string kind)
    {
        if (kind == "concrete_wet") kind = "concrete";   // 젖은 콘크리트는 같은 무늬에 색·반질함만 다르게
        if (cache.TryGetValue(kind, out var t) && t != null) return t;
        t = Make(kind);
        cache[kind] = t;
        return t;
    }

    public static void ClearCache()
    {
        foreach (var t in cache.Values) if (t != null) Object.Destroy(t);
        cache.Clear();
    }

    static Texture2D Make(string kind)
    {
        var rng = new System.Random(kind.GetHashCode() & 0x7fffffff);
        var px = new Color32[Size * Size];
        float[] n1 = Fbm(rng, 8, 4), n2 = Fbm(rng, 32, 3), n3 = Fbm(rng, 128, 2);
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int i = y * Size + x;
                float a = n1[i], b = n2[i], c = n3[i];
                Color col = kind switch
                {
                    "concrete" => Grey(0.62f + 0.08f * a + 0.05f * b + 0.04f * c - Joint(x, y, 1, 3f) * 0.18f),
                    "asphalt" => Grey(0.24f + 0.03f * a + 0.03f * b + 0.07f * c),
                    "soil" => new Color(0.43f, 0.34f, 0.25f) * (0.85f + 0.2f * a + 0.1f * b + 0.06f * c),
                    "gravel" => new Color(0.5f, 0.47f, 0.43f) * (0.8f + 0.1f * a + 0.25f * c * c),
                    "grass" => Color.Lerp(new Color(0.32f, 0.38f, 0.2f), new Color(0.45f, 0.4f, 0.27f), Mathf.Clamp01(0.5f + a)) * (0.9f + 0.12f * c),
                    "snow" => new Color(0.9f, 0.92f, 0.96f) * (0.95f + 0.04f * a + 0.03f * c),
                    "block" => Grey(0.9f + 0.06f * a + 0.06f * b - Joint(x, y, 2, 2f) * 0.25f - Mathf.Max(0f, b) * 0.15f),
                    _ => Grey(0.5f),
                };
                col.a = 1f;
                px[i] = col;
            }
        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = "Yard_" + kind, wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
        tex.SetPixels32(px);
        tex.Apply(true, false);
        return tex;
    }

    static Color Grey(float v) => new(v, v, v);

    /// <summary>판 이음매·줄눈: 텍스처 안에 divisions칸마다 폭 width px 선 (0 ~ 1)</summary>
    static float Joint(int x, int y, int divisions, float width)
    {
        int step = Size / divisions;
        float dx = Mathf.Min(x % step, step - x % step), dy = Mathf.Min(y % step, step - y % step);
        return Mathf.Clamp01(1f - Mathf.Min(dx, dy) / width);
    }

    /// <summary>주기(이음매 없음) 값 노이즈 여러 옥타브. 결과 약 −1 ~ 1</summary>
    static float[] Fbm(System.Random rng, int cells, int octaves)
    {
        var o = new float[Size * Size];
        float amp = 1f, total = 0f;
        for (int k = 0; k < octaves; k++, cells *= 2, amp *= 0.5f)
        {
            if (cells > Size) break;
            var lat = new float[cells * cells];
            for (int i = 0; i < lat.Length; i++) lat[i] = (float)rng.NextDouble() * 2f - 1f;
            float scale = cells / (float)Size;
            for (int y = 0; y < Size; y++)
            {
                float fy = y * scale; int y0 = (int)fy; float ty = Smooth(fy - y0); int y1 = (y0 + 1) % cells;
                for (int x = 0; x < Size; x++)
                {
                    float fx = x * scale; int x0 = (int)fx; float tx = Smooth(fx - x0); int x1 = (x0 + 1) % cells;
                    float v = Mathf.Lerp(Mathf.Lerp(lat[y0 * cells + x0], lat[y0 * cells + x1], tx), Mathf.Lerp(lat[y1 * cells + x0], lat[y1 * cells + x1], tx), ty);
                    o[y * Size + x] += v * amp;
                }
            }
            total += amp;
        }
        for (int i = 0; i < o.Length; i++) o[i] /= total;
        return o;
    }

    static float Smooth(float t) => t * t * (3f - 2f * t);
}
