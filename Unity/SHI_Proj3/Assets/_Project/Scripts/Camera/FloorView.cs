using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 층 보기 (2026-12-09 냉동 전용 2층): 2층 것(슬래브·벽·냉동실·2층 흐름·트럭 데크·램프·1층 벽 윗부분)은 모두 레이어 "Floor2"에 있다.
/// 2층이 건물 전체를 덮어서 위에서 보면 1층이 가려지므로, 지금 보는 층이 1층이면 메인 카메라가 Floor2를 그리지 않는다.
///
/// 어느 층을 보나:
///   오빗: 카메라가 바라보는 점(OrbitCamera.Target)의 높이가 FloorY − 1 이상이면 2층. 단계 8(냉동 층) 버튼은 2층 바닥을 보므로 자동으로 2층.
///         F 키 = 지금 시점 그대로 한 층 위/아래로 (카메라와 바라보는 점을 FloorY만큼 같이 옮김)
///   1인칭: 사람 발 높이가 FloorY − 1 이상이면 2층 (계단을 올라가면 바뀜)
///
/// 카메라가 1층 천장(2층 슬래브 밑면)보다 낮으면 보는 층과 상관없이 Floor2를 그린다 (실사 조명, 2026-12-10):
/// 슬래브·윗벽이 1층을 막아서 하늘 대신 천장이 보이고, 햇빛이 슬래브 그림자에 가려 구운 천장 조명만 남는다.
/// 위에서 내려다볼 때(오빗)는 예전처럼 2층을 빼서 1층이 보인다.
/// 슬래브는 그림자를 안 드리우므로(그림자 거리 50 m 밖은 어차피 안 됨) 천장 밑에서는 해 밝기를 indoorSun으로 낮춘다.
/// 해는 남겨 두어 움직이는 AGV·상자·사람이 약한 그림자를 갖게 한다 (구운 조명은 움직이는 것에 그림자를 못 만듦).
/// </summary>
public class FloorView : MonoBehaviour
{
    public const string LayerName = "Floor2";

    [SerializeField] OrbitCamera orbit;
    [SerializeField] CameraModeSwitcher switcher;
    [SerializeField] Transform person;            // 1인칭 몸체 (Player)
    [SerializeField] float flyDuration = 0.6f;
    [SerializeField] Light sun;                   // 비우면 RenderSettings.sun
    [Tooltip("천장 밑에서 해 밝기 (바깥 밝기에 곱함)")]
    [SerializeField, Range(0f, 1f)] float indoorSun = 0.2f;
    float outdoorSun = -1f;

    int layer = -1;
    Camera cam;

    /// <summary>지금 2층을 보고 있나</summary>
    public bool Upper { get; private set; }

    void Start()
    {
        layer = LayerMask.NameToLayer(LayerName);
        if (layer < 0) Debug.LogWarning($"[FloorView] 레이어 {LayerName}가 없음 (Project Settings ▸ Tags and Layers)");
        if (sun == null) sun = RenderSettings.sun;
        if (sun != null) outdoorSun = sun.intensity;
    }

    void LateUpdate()
    {
        if (layer < 0) return;
        bool firstPerson = switcher != null && switcher.Current == CameraModeSwitcher.Mode.FirstPerson;
        float threshold = CenterLayout.FloorY - 1f;

        if (!firstPerson && orbit != null && !orbit.IsFlying && Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame)
        {
            float dy = orbit.Target.y >= threshold ? -CenterLayout.FloorY : CenterLayout.FloorY;
            orbit.FlyTo(orbit.transform.position + Vector3.up * dy, orbit.Target + Vector3.up * dy, flyDuration);
        }

        if (firstPerson) Upper = person != null && person.position.y >= threshold;
        else Upper = orbit != null && orbit.Target.y >= threshold;

        if (cam == null) cam = Camera.main;
        if (cam == null) return;
        bool underCeiling = cam.transform.position.y < CenterLayout.FloorY - CenterLayout.SlabThick;
        int bit = 1 << layer;
        cam.cullingMask = Upper || underCeiling ? cam.cullingMask | bit : cam.cullingMask & ~bit;
        if (sun != null && outdoorSun >= 0f) sun.intensity = underCeiling ? outdoorSun * indoorSun : outdoorSun;
    }
}
