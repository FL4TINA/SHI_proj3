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
