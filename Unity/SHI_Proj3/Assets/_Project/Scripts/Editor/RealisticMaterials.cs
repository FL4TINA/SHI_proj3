using UnityEditor;
using UnityEngine;

/// <summary>
/// 실사 머티리얼 (2026-12-10): ProceduralTextures의 PBR 텍스처를 머티리얼에 붙이고 금속성·매끄러움을 맞춘다.
/// 메뉴 Tools/Art/Apply Realistic Materials. 다시 돌려도 같은 결과 (값은 여기 표가 기준).
///
/// URP Lit 규칙: MS 맵(_MetallicGlossMap)을 붙이면 금속성 = 맵 R, 매끄러움 = 맵 A × Smoothness.
/// 그래서 칠한 강철(금속성 0)은 MS 맵을 붙이고, 맨 금속(롤테이너 아연도금, 선반 프레임)은 색·노멀만 붙이고 숫자 금속성을 그대로 쓴다.
/// 색은 머티리얼 색 × 텍스처라 원래 색(안전 노랑 등)은 그대로다. 그 뒤 조명을 다시 굽는다 (반사광 색이 바뀜).
/// </summary>
public static class RealisticMaterials
{
    const string Mat = "Assets/_Project/Art/Materials/";
    const string Tex = "Assets/_Project/Art/Textures/";

    // (머티리얼, 텍스처 세트, 한 장 크기 m, Smoothness, MS 맵 사용)
    static readonly (string mat, string set, float tileM, float smooth, bool useMs)[] Table =
    {
        ("M_FloorDark",    "FloorPolished", 16f, 1f,    true),
        ("M_WallPanel",    "WallSheet",      6f, 0.55f, true),
        ("M_FreezerPanel", "WallSheet",      6f, 0.6f,  true),
        ("M_Conveyor",     "Belt",           1f, 0.4f,  true),
        ("M_SafetyYellow", "PaintedMetal",   2f, 0.6f,  true),
        ("M_RackBlue",     "PaintedMetal",   2f, 0.6f,  true),
        ("M_RackFreezer",  "PaintedMetal",   2f, 0.6f,  true),
        ("M_ShelfYellow",  "PaintedMetal",   2f, 0.45f, true),
        ("M_AGVOrange",    "PaintedMetal",   2f, 0.6f,  true),
        ("M_AGVFreezer",   "PaintedMetal",   2f, 0.6f,  true),
        ("M_AGVBlack",     "PaintedMetal",   2f, 0.45f, true),
        ("M_StationGray",  "PaintedMetal",   2f, 0.55f, true),
        ("M_BoardWhite",   "PaintedMetal",   2f, 0.5f,  true),
        ("M_TruckWhite",   "PaintedMetal",   2f, 0.75f, true),
        ("M_TruckBlue",    "PaintedMetal",   2f, 0.75f, true),
        ("M_TruckGreen",   "PaintedMetal",   2f, 0.75f, true),
        ("M_RollFrame",    "PaintedMetal",   2f, 0.6f,  false),   // 아연도금: 금속성 0.8 유지
        ("M_ShelfFrame",   "PaintedMetal",   2f, 0.55f, false),
        ("M_LiftGray",     "PaintedMetal",   2f, 0.6f,  false),
    };

    [MenuItem("Tools/Art/Apply Realistic Materials")]
    public static void Apply()
    {
        int n = 0;
        foreach (var e in Table)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>($"{Mat}{e.mat}.mat");
            if (m == null) { Debug.LogWarning($"[RealisticMaterials] {e.mat} 없음"); continue; }
            var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Tex}T_{e.set}.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Tex}T_{e.set}_N.png");
            var mask = AssetDatabase.LoadAssetAtPath<Texture2D>($"{Tex}T_{e.set}_MS.png");
            if (baseMap == null || normal == null) { Debug.LogWarning($"[RealisticMaterials] T_{e.set} 없음 (Tools/Art/Generate PBR Textures 먼저)"); continue; }
            SetMaps(m, baseMap, normal, e.useMs ? mask : null, 1f / e.tileM, e.smooth);
            n++;
        }

        // 택배 상자: 색은 원래 T_Parcel, 노멀·MS만 추가 (상자 면마다 UV 0~1)
        var parcel = AssetDatabase.LoadAssetAtPath<Material>($"{Mat}M_Parcel.mat");
        if (parcel != null)
        {
            SetMaps(parcel, parcel.GetTexture("_BaseMap") as Texture2D,
                AssetDatabase.LoadAssetAtPath<Texture2D>($"{Tex}T_Parcel_N.png"),
                AssetDatabase.LoadAssetAtPath<Texture2D>($"{Tex}T_Parcel_MS.png"), 1f, 1f);
            n++;
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[RealisticMaterials] 머티리얼 {n}개 적용. 조명을 다시 구울 것 (Lighting ▸ Generate Lighting)");
    }

    static void SetMaps(Material m, Texture2D baseMap, Texture2D normal, Texture2D mask, float tiling, float smooth)
    {
        if (baseMap != null) m.SetTexture("_BaseMap", baseMap);
        m.SetTextureScale("_BaseMap", new Vector2(tiling, tiling));
        if (normal != null)
        {
            m.SetTexture("_BumpMap", normal);
            m.SetFloat("_BumpScale", 1f);
            m.EnableKeyword("_NORMALMAP");
        }
        if (mask != null)
        {
            m.SetTexture("_MetallicGlossMap", mask);
            m.EnableKeyword("_METALLICSPECGLOSSMAP");
            m.SetFloat("_SmoothnessTextureChannel", 0f);   // 매끄러움 = MS 맵 알파
        }
        else
        {
            m.SetTexture("_MetallicGlossMap", null);
            m.DisableKeyword("_METALLICSPECGLOSSMAP");
        }
        m.SetFloat("_Smoothness", smooth);
        m.SetFloat("_EnvironmentReflections", 1f);
        EditorUtility.SetDirty(m);
    }
}
