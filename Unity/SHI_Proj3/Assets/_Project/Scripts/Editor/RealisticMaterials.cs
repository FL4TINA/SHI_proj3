using UnityEditor;
using UnityEngine;

/// <summary>
/// 실사 머티리얼 (2026-12-10): ProceduralTextures의 PBR 텍스처를 머티리얼에 붙이고 금속성·매끄러움을 맞춘다.
/// 메뉴 Tools/Art/Apply Realistic Materials. 다시 돌려도 같은 결과 (값은 여기 표가 기준).
///
/// URP Lit 규칙: MS 맵(_MetallicGlossMap)을 붙이면 금속성 = 맵 R, 매끄러움 = 맵 A × Smoothness.
/// 그래서 칠한 강철(금속성 0)은 MS 맵을 붙이고, 맨 금속(롤테이너 아연도금, 선반 프레임)은 색·노멀만 붙이고 숫자 금속성을 그대로 쓴다.
/// 예외: AGV 선반(SM_GtpRack)은 맨 금속 세트 Galvanized(프레임)·BrushedSteel(칸 판)를 쓰고 금속성도 그 MS 맵에 들어 있다.
/// 두 세트는 Real Materials vol.0 텍스처를 Models/tools/metal_tex.py로 1024로 줄여 만든 것 (원본 팩 폴더는 커밋하지 않음).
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
        ("M_RackBlue",     "Galvanized",     1f, 1f,    true),    // 선반 프레임: 아연도금 강판 (2026-12-10 피드백 "금속 질감")
        ("M_RackFreezer",  "Galvanized",     1f, 1f,    true),
        ("M_RackBoard",    "BrushedSteel", 0.33f, 1f,   true),    // 선반 칸 판: 헤어라인 강판 (결이 가늘게 보이도록 33 cm)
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

    // 맨 금속 선반 색. 금속은 주변(보관 구역의 남색 바닥·어두운 천장)이 비쳐 푸르게 보이므로
    // 색을 조금 따뜻하게 둬서 회색 강철로 보이게 상쇄한다. 냉동 선반만 살짝 차갑게.
    // 금속성·매끄러움은 _MS 맵에 들어 있다 (프레임 0.45, 칸 판 0.55).
    // 텍스처 원본: Real Materials vol.0 (RM zinc old, RM steel N, RM pattern 10 brushed) → 1024로 줄여 T_Galvanized*, T_BrushedSteel*
    static readonly (string mat, Color color)[] MetalColors =
    {
        ("M_RackBlue",    new Color(1.00f, 0.96f, 0.90f)),   // 이름은 옛 파란 선반 그대로 (FBX 머티리얼 이름과 맞춤)
        ("M_RackFreezer", new Color(0.92f, 0.95f, 1.00f)),
        ("M_RackBoard",   new Color(1.00f, 0.97f, 0.92f)),
    };

    [MenuItem("Tools/Art/Apply Realistic Materials")]
    public static void Apply()
    {
        EnsureRackBoard();
        foreach (var set in new[] { "Galvanized", "BrushedSteel" }) ImportSet(set);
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
        foreach (var (mat, color) in MetalColors)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>($"{Mat}{mat}.mat");
            if (m == null) continue;
            m.SetColor("_BaseColor", color);
            EditorUtility.SetDirty(m);
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[RealisticMaterials] 머티리얼 {n}개 적용. 조명을 다시 구울 것 (Lighting ▸ Generate Lighting)");
    }

    /// <summary>
    /// 선반 칸 판은 M_BoardWhite를 작업자 등과 같이 쓰므로, 선반 전용 M_RackBoard를 만들어
    /// SM_GtpRack FBX의 M_BoardWhite 칸만 그쪽으로 바꿔 끼운다 (다른 모델은 그대로).
    /// </summary>
    static void EnsureRackBoard()
    {
        string path = $"{Mat}M_RackBoard.mat";
        var board = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (board == null)
        {
            board = new Material(AssetDatabase.LoadAssetAtPath<Material>($"{Mat}M_BoardWhite.mat")) { name = "M_RackBoard" };
            AssetDatabase.CreateAsset(board, path);
        }
        const string rackFbx = "Assets/_Project/Art/Models/SM_GtpRack.fbx";
        var imp = (ModelImporter)AssetImporter.GetAtPath(rackFbx);
        var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), "M_BoardWhite");
        imp.GetExternalObjectMap().TryGetValue(id, out var cur);
        if (cur != board)
        {
            imp.AddRemap(id, board);
            imp.SaveAndReimport();
        }
    }

    /// <summary>바깥에서 가져온 텍스처 세트의 임포트 설정 (ProceduralTextures가 만든 세트와 같은 규칙)</summary>
    static void ImportSet(string set)
    {
        foreach (var (suffix, normal, srgb) in new[] { ("", false, true), ("_N", true, false), ("_MS", false, false) })
        {
            var ti = AssetImporter.GetAtPath($"{Tex}T_{set}{suffix}.png") as TextureImporter;
            if (ti == null) continue;
            bool dirty = ti.textureType != (normal ? TextureImporterType.NormalMap : TextureImporterType.Default)
                      || ti.sRGBTexture != srgb || ti.anisoLevel != 8 || ti.maxTextureSize != 1024;
            if (!dirty) continue;
            ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.sRGBTexture = srgb;
            if (suffix == "_MS") ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.wrapMode = TextureWrapMode.Repeat;
            ti.mipmapEnabled = true;
            ti.anisoLevel = 8;
            ti.maxTextureSize = 1024;
            ti.SaveAndReimport();
        }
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
