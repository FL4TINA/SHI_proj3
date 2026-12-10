using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 실사 느낌 4단계: 후처리 색감 (2026-12-10).
/// 장면의 전역 Volume(PostFX)이 쓰는 VP_Center 프로필 값을 한 곳에서 정한다.
/// 톤매핑·화이트밸런스·색 조정·그림자/밝은 부분 색은 모두 색보정 LUT(32) 하나로 합쳐지므로
/// 항목을 늘려도 GPU 비용은 같다. 화면 전체를 다시 그리는 건 블룸과 비네트뿐이다.
/// </summary>
public static class PostFxPreset
{
    const string ProfilePath = "Assets/_Project/Art/Rendering/VP_Center.asset";

    [MenuItem("Tools/Art/Apply Post FX (실사)")]
    public static void Apply()
    {
        var p = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
        if (p == null) { Debug.LogError("[PostFx] 프로필 없음: " + ProfilePath); return; }

        // ACES: 밝은 곳(조명 패널, 반사)을 부드럽게 눌러 사진처럼 보이게 한다. Neutral보다 대비가 강하다
        var tm = Get<Tonemapping>(p);
        tm.mode.Override(TonemappingMode.ACES);

        // ACES가 화면을 어둡게 하므로 노출을 조금 올리고, 안전색이 튀지 않게 채도는 살짝 내린다
        var ca = Get<ColorAdjustments>(p);
        ca.postExposure.Override(0.3f);
        ca.contrast.Override(15f);
        ca.saturation.Override(-6f);
        ca.colorFilter.Override(Color.white);
        ca.hueShift.Override(0f);

        // 조명 색이 약간 따뜻하므로(1, 0.97, 0.92) 거의 중립에 둔다. 음수면 푸르게, 양수면 노랗게
        var wb = Get<WhiteBalance>(p);
        wb.temperature.Override(2f);
        wb.tint.Override(0f);

        // 그림자에 아주 옅은 푸른 기, 어두운 부분은 조금 더 가라앉힌다 (x,y,z = RGB, w = 밝기 오프셋)
        var smh = Get<ShadowsMidtonesHighlights>(p);
        smh.shadows.Override(new Vector4(0.99f, 1f, 1.02f, -0.03f));
        smh.midtones.Override(new Vector4(1f, 1f, 1f, 0f));
        smh.highlights.Override(new Vector4(1f, 1f, 1f, 0.02f));

        // 천장 LED 패널(발광 4)만 번지게: 문턱 0.8. 하얀 바닥·벽은 1 아래라 번지지 않는다
        var bl = Get<Bloom>(p);
        bl.threshold.Override(0.8f);
        bl.intensity.Override(0.8f);
        bl.scatter.Override(0.65f);
        bl.highQualityFiltering.Override(false); // WebGL 비용
        bl.downscale.Override(BloomDownscaleMode.Half);

        var vg = Get<Vignette>(p);
        vg.intensity.Override(0.24f);
        vg.smoothness.Override(0.45f);

        EditorUtility.SetDirty(p);
        AssetDatabase.SaveAssets();
        Debug.Log("[PostFx] VP_Center 적용");
    }

    static T Get<T>(VolumeProfile p) where T : VolumeComponent
    {
        if (!p.TryGet(out T c)) c = p.Add<T>();
        // 프로필에 새로 붙인 항목은 하위 에셋으로 저장해야 다시 열어도 남는다
        if (!AssetDatabase.Contains(c))
        {
            c.name = typeof(T).Name;
            c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(c, p);
        }
        c.active = true;
        return c;
    }
}
