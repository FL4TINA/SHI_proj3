using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 카메라 하나를 두고, 조종하는 스크립트를 바꿔 1인칭 ↔ 오빗을 전환한다.
///  - 1인칭: 카메라를 Player/CameraPivot 자식으로, FirstPersonController 켬
///  - 오빗:  카메라를 부모에서 떼고, OrbitCamera 켬
/// Tab 키 또는 ViewpointMenu 버튼으로 전환. 빈 오브젝트(예: "CameraRig")에 붙인다.
/// </summary>
public class CameraModeSwitcher : MonoBehaviour
{
    public enum Mode { Orbit, FirstPerson }

    [SerializeField] Transform cameraTransform;            // Main Camera
    [SerializeField] OrbitCamera orbit;                    // Main Camera에 붙은 것
    [SerializeField] FirstPersonController firstPerson;    // Player에 붙은 것
    [SerializeField] Transform cameraPivot;                // Player/CameraPivot
    [SerializeField] Mode startMode = Mode.Orbit;

    [Tooltip("1인칭 → 오빗 전환 시 바라볼 지점까지의 거리 (m)")]
    [SerializeField] float orbitLookAhead = 8f;

    [Header("Orbit entry (오빗으로 바뀔 때 눈높이에서 위로 떠오르는 시점)")]
    [Tooltip("내려다보는 각도. 0 = 수평, 90 = 바로 위")]
    [SerializeField, Range(5f, 85f)] float orbitEntryPitch = 45f;
    [Tooltip("바라보는 점까지 거리 (m)")]
    [SerializeField] float orbitEntryDistance = 15f;

    public Mode Current { get; private set; }

    void Start()
    {
        if (startMode == Mode.Orbit) EnterOrbit(); else EnterFirstPerson();
    }

    void Update()
    {
        if (Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame)
            Toggle();
    }

    public void Toggle()
    {
        if (Current == Mode.Orbit) EnterFirstPerson(); else EnterOrbit();
    }

    public void EnterOrbit()
    {
        firstPerson.enabled = false;

        // 부모에서 떼되 월드 위치/회전은 유지 → 화면이 튀지 않는다
        cameraTransform.SetParent(null, worldPositionStays: true);

        // 지금 바라보는 방향 앞쪽 바닥 지점을 새 target으로
        Vector3 flatForward = Vector3.ProjectOnPlane(cameraTransform.forward, Vector3.up).normalized;
        if (flatForward.sqrMagnitude < 1e-6f) flatForward = Vector3.forward;
        Vector3 lookAt = cameraTransform.position + flatForward * orbitLookAhead;
        lookAt.y = 0f;

        orbit.enabled = true;
        orbit.SetTargetKeepPosition(lookAt);   // 현재 위치에서 yaw/pitch/distance 역계산

        // 눈높이(1.65 m) 그대로면 너무 낮으므로, 같은 방향을 유지한 채 위로 떠올라 내려다본다
        float yaw = cameraTransform.eulerAngles.y;
        Vector3 entryPos = lookAt - Quaternion.Euler(orbitEntryPitch, yaw, 0f) * Vector3.forward * orbitEntryDistance;
        orbit.FlyTo(entryPos, lookAt);

        Cursor.lockState = CursorLockMode.None;  // 오빗에서는 커서가 보여야 한다
        Cursor.visible = true;
        Current = Mode.Orbit;
    }

    public void EnterFirstPerson()
    {
        orbit.enabled = false;   // OnDisable에서 FlyTo도 멈춤

        // 카메라를 눈높이 피벗에 다시 붙이고 로컬 0으로
        cameraTransform.SetParent(cameraPivot, worldPositionStays: false);
        cameraTransform.localPosition = Vector3.zero;
        cameraTransform.localRotation = Quaternion.identity;

        firstPerson.enabled = true;   // 커서 잠금은 FirstPersonController가 클릭 시 처리
        Current = Mode.FirstPerson;
    }
}
