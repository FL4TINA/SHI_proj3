using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// P9 연습 화면: 임포트한 랙(SM_GtpRack)을 RackChecker로 재서 규격(RackSpec.Gtp)과 비교해 보여 준다.
///  - 각 단의 유효 공간(120×50×60 cm)을 반투명 상자로 표시 → 기둥·턱·위 선반판에 닿지 않고 딱 맞는지 눈으로도 확인
///  - 오른쪽 위 패널: 항목별 기대값 / 측정값 / 오차, 0.1 cm 넘으면 빨강
/// </summary>
public class RackInspector : MonoBehaviour
{
    [SerializeField] Transform rack;              // SM_GtpRack 인스턴스 (pivot = 바닥 중심)
    [SerializeField] Material volumeMaterial;     // 반투명 (M_BinClear)
    [SerializeField] bool showVolumes = true;

    readonly RackSpec spec = RackSpec.Gtp;
    List<RackChecker.Line> lines = new();
    readonly List<GameObject> volumes = new();
    int failures;
    bool agvOk;
    string agvReason = "";

    void Start()
    {
        Measure();
        BuildVolumes();
    }

    [ContextMenu("Measure")]
    void Measure()
    {
        if (rack == null) return;
        lines = RackChecker.Check(rack, spec);
        failures = 0;
        foreach (var l in lines)
        {
            if (!l.Ok) failures++;
            string msg = $"[P9] {l.Label}: 기대 {l.ExpectedCm:0.##} cm, 측정 {l.MeasuredCm:0.###} cm";
            if (l.Ok) Debug.Log(msg); else Debug.LogWarning(msg + " ← 오차 큼");
        }
        Debug.Log($"[P9] 랙 치수 검사: {lines.Count}항목 중 불일치 {failures}");
        agvOk = spec.AgvFits(out agvReason);
        Debug.Log($"[P9] AGV {AgvSpec.LengthCm}×{AgvSpec.WidthCm} cm: {agvReason}");
    }

    /// <summary>단마다 유효 공간 크기의 반투명 상자. 위치·크기는 RackSpec(cm) → Units로 m 변환</summary>
    void BuildVolumes()
    {
        foreach (var v in volumes) Destroy(v);
        volumes.Clear();
        if (rack == null || !showVolumes) return;

        for (int k = 1; k <= spec.Levels; k++)
            for (int face = 0; face < RackSpec.Faces; face++)
            {
                Vector3 size = Units.CmToM(spec.LevelInnerCm(k));
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = $"UsableVolume_{(face == 0 ? "A" : "B")}_L{k}";
                Destroy(go.GetComponent<Collider>());
                go.transform.SetParent(rack, false);
                // 원점(그 면 왼쪽 앞 바닥 모서리) + 면 방향으로 크기 절반 = 중심
                go.transform.localPosition = Units.CmToM(spec.FaceToRackCm(k, face, spec.LevelInnerCm(k) * 0.5f));
                go.transform.localScale = size;
                if (volumeMaterial != null) go.GetComponent<Renderer>().sharedMaterial = volumeMaterial;
                volumes.Add(go);
            }
    }

    void OnGUI()
    {
        UiFont.Apply();
        if (lines.Count == 0) return;

        GUILayout.BeginArea(new Rect(Screen.width - 330, 10, 320, 90 + lines.Count * 22), GUI.skin.box);
        GUILayout.Label($"P9 랙 치수 검사 · {spec.OuterWidthCm}×{spec.OuterDepthCm} cm 양면 · {spec.Levels}단 ({spec.LevelsText(false)} mm)");
        var ok = new GUIStyle(GUI.skin.label);
        var bad = new GUIStyle(GUI.skin.label) { normal = { textColor = new Color(1f, 0.45f, 0.4f) } };
        foreach (var l in lines)
            GUILayout.Label($"{(l.Ok ? "✓" : "✗")} {l.Label}: {l.MeasuredCm:0.##} / {l.ExpectedCm:0.##} cm", l.Ok ? ok : bad);
        var wrap = new GUIStyle(agvOk ? ok : bad) { wordWrap = true };
        GUILayout.Label($"{(agvOk ? "✓" : "✗")} AGV {AgvSpec.LengthCm}×{AgvSpec.WidthCm} cm: {agvReason}", wrap);
        GUILayout.EndArea();
    }
}
