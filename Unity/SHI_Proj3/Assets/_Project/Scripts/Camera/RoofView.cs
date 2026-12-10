using UnityEngine;

/// <summary>
/// 지붕 보기: 지붕 슬래브·벽 윗부분(2.5 m ~ 천장)·천장 조명 판은 모두 레이어 "Roof"에 있다 (CenterGraybox.BuildRoof).
/// 카메라가 천장(CenterLayout.CeilingY)보다 높으면(오빗으로 위에서 내려다볼 때) Roof를 그리지 않아 안이 보이고,
/// 천장보다 낮으면(1인칭, 낮은 오빗) Roof를 그려서 하늘 대신 천장이 보인다 (구운 조명은 지붕이 있는 상태로 구웠다).
/// 지붕은 그림자를 안 드리우므로(그림자 거리 50 m 밖은 어차피 안 됨) 천장 밑에서는 해 밝기를 indoorSun으로 낮춘다.
/// 해는 남겨 두어 움직이는 AGV·상자·사람이 약한 그림자를 갖게 한다 (구운 조명은 움직이는 것에 그림자를 못 만듦).
/// </summary>
public class RoofView : MonoBehaviour
{
    public const string LayerName = "Roof";

    [SerializeField] Light sun;                   // 비우면 RenderSettings.sun
    [Tooltip("천장 밑에서 해 밝기 (바깥 밝기에 곱함)")]
    [SerializeField, Range(0f, 1f)] float indoorSun = 0.2f;
    float outdoorSun = -1f;

    int layer = -1;
    Camera cam;

    void Start()
    {
        layer = LayerMask.NameToLayer(LayerName);
        if (layer < 0) Debug.LogWarning($"[RoofView] 레이어 {LayerName}가 없음 (Project Settings ▸ Tags and Layers)");
        if (sun == null) sun = RenderSettings.sun;
        if (sun != null) outdoorSun = sun.intensity;
    }

    void LateUpdate()
    {
        if (layer < 0) return;
        if (cam == null) cam = Camera.main;
        if (cam == null) return;
        bool underCeiling = cam.transform.position.y < CenterLayout.CeilingY;
        int bit = 1 << layer;
        cam.cullingMask = underCeiling ? cam.cullingMask | bit : cam.cullingMask & ~bit;
        if (sun != null && outdoorSun >= 0f) sun.intensity = underCeiling ? outdoorSun * indoorSun : outdoorSun;
    }
}
