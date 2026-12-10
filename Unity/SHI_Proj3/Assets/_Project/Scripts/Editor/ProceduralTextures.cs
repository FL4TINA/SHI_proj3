using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 그래픽 2단계: 바닥·벽 텍스처를 코드로 만든다 (사진 에셋 없이, 저장소에 PNG로 남김).
/// 메뉴 Tools/Art/Generate Procedural Textures. 다시 돌리면 같은 그림(시드 고정)으로 덮어쓴다.
///
/// - T_Concrete / T_Concrete_N : 폴리싱 콘크리트. 한 장 = 4 m × 4 m, 가장자리에 줄눈(컷 조인트) → 바닥에 4 m 격자
/// - T_WallPanel_N             : 샌드위치 패널 골. 한 장 = 1 m 폭, 골 하나
/// 모두 이음매 없이 반복된다 (노이즈 격자를 주기로 감음). 바닥은 머티리얼 색 × 텍스처라 텍스처는 흰색 근처로 둔다.
/// UV는 TiledBoxUv가 "1 UV = 1 m"로 만들어 준다 → 머티리얼 Tiling = 1 / 한 장 크기(m).
/// </summary>
public static class ProceduralTextures
{
    const string Dir = "Assets/_Project/Art/Textures";
    const int Seed = 20261209;

    [MenuItem("Tools/Art/Generate Procedural Textures")]
    public static void GenerateAll()
    {
        Directory.CreateDirectory(Dir);
        Concrete(1024);
        WallPanel(512);
        AssetDatabase.Refresh();
        Import($"{Dir}/T_Concrete.png", normal: false, maxSize: 1024);
        Import($"{Dir}/T_Concrete_N.png", normal: true, maxSize: 1024);
        Import($"{Dir}/T_WallPanel_N.png", normal: true, maxSize: 512);
        Debug.Log("[ProceduralTextures] T_Concrete, T_Concrete_N, T_WallPanel_N 생성");
    }

    // ───────────── 실사 PBR (2026-12-10) ─────────────
    // 색(_BaseMap, 머티리얼 색에 곱함) / 노멀(_N) / MS(_MS: R = 금속성, A = 매끄러움, 머티리얼 Smoothness에 곱함)
    // 이름        한 장     쓰는 곳
    // FloorPolished 16 m   1층·2층 바닥 (얼룩·타이어 자국·4 m 줄눈)
    // WallSheet     6 m    벽 샌드위치 패널 (골 1 m, 밑동 때, 세로 물때). 세로 6 m = 층 높이 → 층마다 밑에 때
    // PaintedMetal  2 m    칠한 강철 (선반·펜스·AGV·스테이션·트럭): 오렌지 필, 흠집, 얼룩
    // Belt          1 m    컨베이어 고무 벨트: 오돌토돌, 먼지
    // Parcel_N/_MS  상자   T_Parcel(색)에 맞춘 골판지 결, 라벨은 덜 거칠게

    [MenuItem("Tools/Art/Generate PBR Textures (실사)")]
    public static void GeneratePbr()
    {
        Directory.CreateDirectory(Dir);
        FloorPolished(2048);
        WallSheet(1024);
        PaintedMetal(1024);
        Belt(512);
        ParcelMaps();
        AssetDatabase.Refresh();
        foreach (var name in new[] { "FloorPolished", "WallSheet", "PaintedMetal", "Belt" })
        {
            Import($"{Dir}/T_{name}.png", normal: false, maxSize: name == "FloorPolished" ? 2048 : 1024);
            Import($"{Dir}/T_{name}_N.png", normal: true, maxSize: name == "FloorPolished" ? 2048 : 1024);
            ImportMask($"{Dir}/T_{name}_MS.png", 1024);
        }
        Import($"{Dir}/T_Parcel_N.png", normal: true, maxSize: 1024);
        ImportMask($"{Dir}/T_Parcel_MS.png", 1024);
        Debug.Log("[ProceduralTextures] 실사 PBR 텍스처 생성 (FloorPolished, WallSheet, PaintedMetal, Belt, Parcel_N/_MS)");
    }

    static void FloorPolished(int n)
    {
        const float tileM = 16f;
        float pxPerM = n / tileM;
        var stain = new float[n * n];
        var tyre = new float[n * n];

        // 얼룩: 부드러운 어두운 덩어리 26개 (기름, 젖은 자국). 가장자리는 노이즈로 깨뜨림
        for (int i = 0; i < 26; i++)
        {
            float cx = Hash(i, 1, 70) * n, cy = Hash(i, 2, 70) * n;
            float rx = (0.25f + 1.35f * Hash(i, 3, 70)) * pxPerM, ry = (0.25f + 1.35f * Hash(i, 4, 70)) * pxPerM;
            float k = 0.25f + 0.75f * Hash(i, 5, 70);
            int ext = Mathf.CeilToInt(Mathf.Max(rx, ry) * 2.6f);
            for (int dy = -ext; dy <= ext; dy++)
                for (int dx = -ext; dx <= ext; dx++)
                {
                    float e = (dx / rx) * (dx / rx) + (dy / ry) * (dy / ry);
                    if (e > 7f) continue;
                    int x = Mod(Mathf.RoundToInt(cx) + dx, n), y = Mod(Mathf.RoundToInt(cy) + dy, n);
                    stain[y * n + x] += k * Mathf.Exp(-e);
                }
        }
        // 타이어 자국: 두 바퀴 나란히, 살짝 굽은 줄 6개 (x 방향·z 방향 번갈아). 사인 주기가 정수라 이음매 없음
        for (int i = 0; i < 6; i++)
        {
            bool alongX = i % 2 == 0;
            int waves = 1 + (int)(Hash(i, 1, 90) * 2f);
            float amp = (0.15f + 0.45f * Hash(i, 2, 90)) * pxPerM, c0 = Hash(i, 3, 90) * n, ph = Hash(i, 4, 90) * 6.283f;
            float width = (0.08f + 0.08f * Hash(i, 5, 90)) * pxPerM, gap = (0.9f + 0.3f * Hash(i, 6, 90)) * pxPerM;
            float k = 0.3f + 0.4f * Hash(i, 7, 90);
            for (int t = 0; t < n; t++)
            {
                float centre = c0 + amp * Mathf.Sin(6.283f * waves * t / n + ph);
                float fade = Mathf.Clamp01(0.5f + 1.6f * (ValueNoise(3f * t / n, i * 0.37f, 3, 91 + i) - 0.5f));
                if (fade <= 0f) continue;
                foreach (float off in new[] { 0f, gap })
                {
                    int s0 = Mathf.RoundToInt(centre + off);
                    int ext = Mathf.CeilToInt(width * 2.5f);
                    for (int d = -ext; d <= ext; d++)
                    {
                        int s = Mod(s0 + d, n);
                        float w = Mathf.Exp(-(d / width) * (d / width)) * fade * k;
                        int idx = alongX ? s * n + t : t * n + s;
                        tyre[idx] = Mathf.Min(1f, tyre[idx] + w);
                    }
                }
            }
        }

        var albedo = new Color[n * n];
        var ms = new Color[n * n];
        var h = new float[n * n];
        float joint = 4f * pxPerM;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (float)x / n, v = (float)y / n;
                float mottle = (Fbm(u, v, 4, 5, 10) - 0.5f) * 2f;   // 4 m ~ 25 cm 얼룩
                float cloud = (Fbm(u, v, 16, 3, 30) - 0.5f) * 2f;   // 흙손 자국 1 m
                float fine = (Fbm(u, v, 256, 2, 50) - 0.5f) * 2f;   // 골재 6 cm
                float speck = (Hash(x, y, 60) - 0.5f) * 2f;
                int i = y * n + x;
                float st = Mathf.Min(1.4f, stain[i] * (0.6f + 0.4f * Fbm(u, v, 32, 3, 71)));
                float jx = Mathf.Min(x % joint, joint - x % joint), jy = Mathf.Min(y % joint, joint - y % joint);
                float jd = Mathf.Min(jx, jy);
                float groove = Mathf.Exp(-(jd / 1.3f) * (jd / 1.3f));     // 1.5 cm 줄눈
                float edge = 0.35f * Mathf.Exp(-(jd / 6f) * (jd / 6f));   // 줄눈 옆 때

                float a = 0.56f + 0.055f * mottle + 0.025f * cloud + 0.012f * fine + 0.008f * speck - 0.10f * st - 0.035f * tyre[i];
                a = Mathf.Clamp(a * (1f - 0.55f * groove) - 0.03f * edge, 0.05f, 0.95f);
                albedo[i] = new Color(a, a * 0.995f, a * 0.975f, 1f);
                h[i] = 0.25f * fine + 0.15f * cloud - 3f * groove;
                float sm = Mathf.Clamp(0.78f + 0.08f * cloud + 0.04f * mottle - 0.22f * Mathf.Min(1f, st) - 0.12f * tyre[i] - 0.45f * groove, 0.15f, 0.92f);
                ms[i] = new Color(0f, 0f, 0f, sm);
            }
        Save($"{Dir}/T_FloorPolished.png", albedo, n);
        Save($"{Dir}/T_FloorPolished_N.png", HeightToNormal(h, n, 1.2f), n);
        Save($"{Dir}/T_FloorPolished_MS.png", ms, n);
    }

    static void WallSheet(int n)
    {
        const float tileM = 6f;
        var albedo = new Color[n * n];
        var ms = new Color[n * n];
        var h = new float[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (float)x / n, v = (float)y / n;
                float um = u * tileM, frac = um - Mathf.Floor(um);
                float rib = Trapezoid(frac, 0.5f, 0.08f, 0.035f);
                float mini = 0.25f * (Trapezoid(frac, 0.2f, 0.01f, 0.01f) + Trapezoid(frac, 0.8f, 0.01f, 0.01f));
                float dent = Fbm(u, v, 12, 3, 120);
                h[y * n + x] = rib + mini + 0.04f * dent + 0.008f * Fbm(u, v, 256, 2, 121);

                float heightM = v * tileM;
                float bottom = 1f - Mathf.SmoothStep(0f, 1f, heightM / 0.7f);                 // 밑동 70 cm 때
                bottom *= 0.6f + 0.8f * Fbm(u, v, 48, 3, 122);
                float streak = Mathf.Clamp01((Noise2(u * 96f, v * 3f, 96, 3, 123) - 0.55f) * 3f); // 세로 물때
                streak *= Mathf.SmoothStep(0f, 1f, (heightM - 0.5f) / 3f);                     // 위에서 흘러내림
                float valley = 1f - rib;                                                        // 골 사이에 때가 낌
                float mottle = (Fbm(u, v, 6, 4, 124) - 0.5f) * 2f;
                float a = 0.94f + 0.025f * mottle - 0.22f * Mathf.Clamp01(bottom) - 0.06f * streak - 0.03f * valley;
                a = Mathf.Clamp01(a);
                albedo[y * n + x] = new Color(a, a * 0.99f, a * 0.97f, 1f);
                ms[y * n + x] = new Color(0f, 0f, 0f, Mathf.Clamp01(0.85f + 0.08f * mottle - 0.45f * Mathf.Clamp01(bottom) - 0.25f * streak));
            }
        Save($"{Dir}/T_WallSheet.png", albedo, n);
        Save($"{Dir}/T_WallSheet_N.png", HeightToNormal(h, n, 5f), n);
        Save($"{Dir}/T_WallSheet_MS.png", ms, n);
    }

    static void PaintedMetal(int n)
    {
        var albedo = new Color[n * n];
        var ms = new Color[n * n];
        var h = new float[n * n];
        var scratch = new float[n * n];
        // 흠집: 짧은 직선 260개 (방향 아무렇게), 폭 1 px 정도
        for (int i = 0; i < 260; i++)
        {
            float x0 = Hash(i, 1, 130) * n, y0 = Hash(i, 2, 130) * n, ang = Hash(i, 3, 130) * Mathf.PI;
            float len = (0.01f + 0.06f * Hash(i, 4, 130) * Hash(i, 5, 130)) * n, k = 0.4f + 0.6f * Hash(i, 6, 130);
            float cx = Mathf.Cos(ang), cy = Mathf.Sin(ang);
            for (float t = 0; t < len; t += 0.5f)
            {
                int x = Mod(Mathf.RoundToInt(x0 + cx * t), n), y = Mod(Mathf.RoundToInt(y0 + cy * t), n);
                scratch[y * n + x] = Mathf.Max(scratch[y * n + x], k * (1f - t / len * 0.5f));
            }
        }
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (float)x / n, v = (float)y / n;
                int i = y * n + x;
                float peel = Fbm(u, v, 192, 2, 131);                          // 오렌지 필 (1 cm)
                float mottle = (Fbm(u, v, 4, 4, 132) - 0.5f) * 2f;
                float grime = Mathf.Clamp01((Fbm(u, v, 8, 4, 133) - 0.58f) * 4f);   // 때 낀 곳
                float speck = Hash(x, y, 134) > 0.996f ? 1f : 0f;               // 작은 찍힘
                float a = Mathf.Clamp01(0.93f + 0.03f * mottle - 0.10f * grime - 0.25f * speck + 0.05f * scratch[i]);
                albedo[i] = new Color(a, a, a, 1f);
                h[i] = 0.5f * peel - 1.5f * scratch[i] - 1f * speck;
                ms[i] = new Color(0f, 0f, 0f, Mathf.Clamp01(0.88f + 0.06f * mottle - 0.35f * grime - 0.4f * scratch[i]));
            }
        Save($"{Dir}/T_PaintedMetal.png", albedo, n);
        Save($"{Dir}/T_PaintedMetal_N.png", HeightToNormal(h, n, 0.9f), n);
        Save($"{Dir}/T_PaintedMetal_MS.png", ms, n);
    }

    static void Belt(int n)
    {
        var albedo = new Color[n * n];
        var ms = new Color[n * n];
        var h = new float[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (float)x / n, v = (float)y / n;
                int i = y * n + x;
                float pebble = Fbm(u, v, 128, 2, 140);                                  // 오돌토돌 (8 mm)
                float dust = Mathf.Clamp01((Fbm(u, v, 6, 4, 141) - 0.5f) * 3f);
                float wear = Noise2(u * 3f, v * 40f, 3, 40, 142);                        // 결 따라 닳은 줄
                float a = Mathf.Clamp01(0.55f + 0.15f * dust + 0.08f * (wear - 0.5f) + 0.04f * (pebble - 0.5f));
                albedo[i] = new Color(a, a, a * 0.98f, 1f);
                h[i] = pebble;
                ms[i] = new Color(0f, 0f, 0f, Mathf.Clamp01(0.8f - 0.3f * dust + 0.1f * (wear - 0.5f)));
            }
        Save($"{Dir}/T_Belt.png", albedo, n);
        Save($"{Dir}/T_Belt_N.png", HeightToNormal(h, n, 3f), n);
        Save($"{Dir}/T_Belt_MS.png", ms, n);
    }

    /// <summary>T_Parcel(색, 1536 × 512)에 맞춘 노멀·MS. 골판지 결(가는 세로 골) + 섬유, 흰 라벨은 덜 거칠고 평평하게</summary>
    static void ParcelMaps()
    {
        var src = new Texture2D(2, 2);
        src.LoadImage(File.ReadAllBytes($"{Dir}/T_Parcel.png"));
        int w = src.width, hgt = src.height;
        var px = src.GetPixels();
        Object.DestroyImmediate(src);
        var h = new float[w * hgt];
        var ms = new Color[w * hgt];
        int period = Mathf.Max(1, w / hgt);
        for (int y = 0; y < hgt; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                Color c = px[i];
                float lum = 0.3f * c.r + 0.59f * c.g + 0.11f * c.b;
                bool label = lum > 0.85f || (c.r < 0.25f && c.g < 0.25f);
                float u = (float)x / w, v = (float)y / hgt;
                float fiber = Noise2(u * 256f * period, v * 256f, 256 * period, 256, 150) * 0.6f + Noise2(u * 512f * period, v * 512f, 512 * period, 512, 151) * 0.4f;
                float flute = 0.5f + 0.5f * Mathf.Sin(u * w / 6f * 6.283f);     // 6 px 마다 골
                h[i] = label ? 0.5f : 0.7f * fiber + 0.3f * flute;
                ms[i] = new Color(0f, 0f, 0f, label ? 0.45f : 0.12f + 0.1f * fiber);
            }
        SaveWH($"{Dir}/T_Parcel_N.png", HeightToNormalWH(h, w, hgt, 1.5f), w, hgt);
        SaveWH($"{Dir}/T_Parcel_MS.png", ms, w, hgt);
    }

    /// <summary>가로·세로 주기가 다른 반복 노이즈 (0~1). x, y는 격자 단위, px·py = 주기</summary>
    static float Noise2(float x, float y, int px, int py, int salt)
    {
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        float fx = x - x0, fy = y - y0;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
        float a = Hash(Mod(x0, px), Mod(y0, py), salt), b = Hash(Mod(x0 + 1, px), Mod(y0, py), salt);
        float c = Hash(Mod(x0, px), Mod(y0 + 1, py), salt), d = Hash(Mod(x0 + 1, px), Mod(y0 + 1, py), salt);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }

    static Color[] HeightToNormalWH(float[] h, int w, int hgt, float strength)
    {
        var o = new Color[w * hgt];
        for (int y = 0; y < hgt; y++)
            for (int x = 0; x < w; x++)
            {
                float dx = h[y * w + Mod(x + 1, w)] - h[y * w + Mod(x - 1, w)];
                float dy = h[Mod(y + 1, hgt) * w + x] - h[Mod(y - 1, hgt) * w + x];
                var nv = new Vector3(-dx * strength, -dy * strength, 1f).normalized;
                o[y * w + x] = new Color(nv.x * 0.5f + 0.5f, nv.y * 0.5f + 0.5f, nv.z * 0.5f + 0.5f, 1f);
            }
        return o;
    }

    static void SaveWH(string path, Color[] px, int w, int hgt)
    {
        var t = new Texture2D(w, hgt, TextureFormat.RGBA32, false, linear: true);
        t.SetPixels(px); t.Apply();
        File.WriteAllBytes(path, t.EncodeToPNG());
        Object.DestroyImmediate(t);
    }

    /// <summary>MS 마스크: 선형(sRGB 끔), 알파 그대로</summary>
    static void ImportMask(string path, int maxSize)
    {
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        ti.textureType = TextureImporterType.Default;
        ti.sRGBTexture = false;
        ti.alphaSource = TextureImporterAlphaSource.FromInput;
        ti.wrapMode = TextureWrapMode.Repeat;
        ti.mipmapEnabled = true;
        ti.anisoLevel = 8;          // 색·노멀 맵과 같게. 비스듬한 바닥에서 반질한 정도가 뭉개지지 않게
        ti.maxTextureSize = maxSize;
        ti.SaveAndReimport();
    }

    // ───────────── 콘크리트 ─────────────

    static void Concrete(int n)
    {
        var h = new float[n * n];      // 높이 (노멀용)
        var albedo = new Color[n * n];
        const float tileM = 4f;        // 한 장 = 4 m
        float joint = 0.006f * n / tileM * 1f; // 줄눈 폭 6 mm → 픽셀
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (float)x / n, v = (float)y / n;
                float big = Fbm(u, v, 3, 3, 1);          // 큰 얼룩 (1.3 m 정도)
                float mid = Fbm(u, v, 24, 3, 2);         // 골재 결
                float fine = Fbm(u, v, 160, 2, 3);       // 미세 입자
                float speck = Hash(x, y, 4) > 0.985f ? 1f : 0f; // 흰·검은 점 (골재)
                float speckDark = Hash(x, y, 5) > 0.99f ? 1f : 0f;

                // 줄눈: 장 가장자리 (u = 0, v = 0) 에 얇은 홈
                float dx = Mathf.Min(x, n - x), dy = Mathf.Min(y, n - y);
                float groove = Mathf.Clamp01(1f - Mathf.Min(dx, dy) / Mathf.Max(1f, joint));

                float c = 0.90f + 0.07f * (big - 0.5f) * 2f + 0.035f * (mid - 0.5f) * 2f + 0.02f * (fine - 0.5f) * 2f
                          + 0.05f * speck - 0.08f * speckDark - 0.35f * groove;
                c = Mathf.Clamp01(c);
                albedo[y * n + x] = new Color(c, c, c * 0.985f, 1f);
                h[y * n + x] = 0.6f * fine + 0.4f * mid - 2.5f * groove;
            }
        Save($"{Dir}/T_Concrete.png", albedo, n);
        Save($"{Dir}/T_Concrete_N.png", HeightToNormal(h, n, 1.6f), n);
    }

    // ───────────── 벽 샌드위치 패널 ─────────────

    static void WallPanel(int n)
    {
        // 가로(u) 1 m 안에 사다리꼴 골 하나 + 얕은 줄 두 개. 세로는 거의 평평 (미세 노이즈만)
        var h = new float[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (float)x / n, v = (float)y / n;
                float rib = Trapezoid(u, 0.5f, 0.08f, 0.035f);                     // 큰 골: 윗면 8 cm, 경사 3.5 cm
                float mini = 0.25f * (Trapezoid(u, 0.2f, 0.01f, 0.01f) + Trapezoid(u, 0.8f, 0.01f, 0.01f));
                h[y * n + x] = rib + mini + 0.01f * Fbm(u, v, 64, 2, 7);
            }
        Save($"{Dir}/T_WallPanel_N.png", HeightToNormal(h, n, 6f), n);
    }

    static float Trapezoid(float u, float center, float top, float slope)
    {
        float d = Mathf.Abs(u - center);
        if (d <= top / 2f) return 1f;
        return Mathf.Clamp01(1f - (d - top / 2f) / slope);
    }

    // ───────────── 공통 ─────────────

    /// <summary>반복되는 fBm (0~1). period = 장당 격자 수, 옥타브마다 2배.</summary>
    static float Fbm(float u, float v, int period, int octaves, int salt)
    {
        float sum = 0f, amp = 0.5f, norm = 0f;
        for (int o = 0; o < octaves; o++)
        {
            sum += amp * ValueNoise(u * period, v * period, period, salt + o * 17);
            norm += amp; amp *= 0.5f; period *= 2;
        }
        return sum / norm;
    }

    static float ValueNoise(float x, float y, int period, int salt)
    {
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        float fx = x - x0, fy = y - y0;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
        float a = Hash(Mod(x0, period), Mod(y0, period), salt), b = Hash(Mod(x0 + 1, period), Mod(y0, period), salt);
        float c = Hash(Mod(x0, period), Mod(y0 + 1, period), salt), d = Hash(Mod(x0 + 1, period), Mod(y0 + 1, period), salt);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }

    static int Mod(int a, int m) => ((a % m) + m) % m;

    static float Hash(int x, int y, int salt)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + salt * 2147483647 + Seed);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0x1000000;
        }
    }

    /// <summary>높이 → 접선 공간 노멀 (가장자리는 감아서 이음매 없음). strength가 클수록 울퉁불퉁.</summary>
    static Color[] HeightToNormal(float[] h, int n, float strength)
    {
        var o = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = h[y * n + Mod(x + 1, n)] - h[y * n + Mod(x - 1, n)];
                float dy = h[Mod(y + 1, n) * n + x] - h[Mod(y - 1, n) * n + x];
                var nv = new Vector3(-dx * strength, -dy * strength, 1f).normalized;
                o[y * n + x] = new Color(nv.x * 0.5f + 0.5f, nv.y * 0.5f + 0.5f, nv.z * 0.5f + 0.5f, 1f);
            }
        return o;
    }

    static void Save(string path, Color[] px, int n)
    {
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false, linear: true);
        t.SetPixels(px); t.Apply();
        File.WriteAllBytes(path, t.EncodeToPNG());
        Object.DestroyImmediate(t);
    }

    static void Import(string path, bool normal, int maxSize)
    {
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        ti.sRGBTexture = !normal;
        ti.wrapMode = TextureWrapMode.Repeat;
        ti.mipmapEnabled = true;
        ti.anisoLevel = 8;          // 바닥을 비스듬히 볼 때 뭉개지지 않게
        ti.maxTextureSize = maxSize;
        ti.SaveAndReimport();
    }
}
