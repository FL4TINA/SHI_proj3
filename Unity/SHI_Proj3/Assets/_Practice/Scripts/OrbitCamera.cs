using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// 한 점(target)을 바라보며 공전하는 카메라.
/// 상태는 target, yaw, pitch, distance 4개로만 들고, 매 프레임 이 값으로 위치를 계산한다.
///  - 좌클릭 드래그: 회전 / 휠: 확대·축소 / 우클릭 드래그: 바닥면 이동(pan)
///  - FlyTo(position, lookAt, duration): ease in-out으로 지정 시점까지 이동
/// Main Camera에 붙인다.
/// </summary>
public class OrbitCamera : MonoBehaviour
{
    [Header("State")]
    [SerializeField] Vector3 target = Vector3.zero;   // 바라보는 중심점 (시작값)
    float yaw;
    float pitch;
    float distance;

    [Header("Limits")]
    [SerializeField] float minPitch = 5f;
    [SerializeField] float maxPitch = 85f;
    [SerializeField] float minDistance = 2f;
    [SerializeField] float maxDistance = 80f;

    [Header("Sensitivity")]
    [SerializeField] float rotateSpeed = 0.2f;   // 도 / 픽셀
    [SerializeField] float zoomStep = 0.1f;      // 휠 한 칸에 거리의 10%
    [SerializeField] float panSpeed = 0.0015f;   // 거리 1 m당, 픽셀당 이동량

    [Header("Fly")]
    [SerializeField] float defaultFlyDuration = 1.5f;

    bool rotating;   // 좌클릭 드래그 중
    bool panning;    // 우클릭 드래그 중
    Coroutine flyRoutine;

    public bool IsFlying => flyRoutine != null;
    public Vector3 Target => target;

    void Start()
    {
        // 씬에 놓인 카메라 위치와 target으로부터 yaw/pitch/distance를 계산해서 시작
        SyncFromTransform();
    }

    void OnDisable()
    {
        // 1인칭으로 전환되는 등 꺼질 때 날아가던 중이면 멈춘다
        if (flyRoutine != null)
        {
            StopCoroutine(flyRoutine);
            flyRoutine = null;
        }
        rotating = panning = false;
    }

    // 카메라는 다른 오브젝트가 다 움직인 뒤에 따라가야 떨리지 않으므로 LateUpdate
    void LateUpdate()
    {
        if (IsFlying) return;                 // 날아가는 중에는 입력 무시
        if (Mouse.current == null) return;

        HandleInput();
        ApplyTransform();
    }

    // ───────────────────────── 입력 ─────────────────────────

    void HandleInput()
    {
        var mouse = Mouse.current;

        // 드래그 시작: UI 위에서 누른 클릭은 카메라 조작으로 치지 않는다
        if (mouse.leftButton.wasPressedThisFrame && !IsPointerOverUI()) rotating = true;
        if (mouse.rightButton.wasPressedThisFrame && !IsPointerOverUI()) panning = true;
        if (mouse.leftButton.wasReleasedThisFrame) rotating = false;
        if (mouse.rightButton.wasReleasedThisFrame) panning = false;

        Vector2 delta = mouse.delta.ReadValue();   // 이번 프레임 이동 픽셀 (deltaTime 곱하지 않음)

        if (rotating) Rotate(delta);
        if (panning) Pan(delta);

        float scroll = mouse.scroll.ReadValue().y;
        if (!Mathf.Approximately(scroll, 0f) && !IsPointerOverUI()) Zoom(scroll);
    }

    void Rotate(Vector2 delta)
    {
        yaw += delta.x * rotateSpeed;
        pitch -= delta.y * rotateSpeed;           // 마우스를 올리면 수평에 가까워지게
        pitch = Mathf.Clamp(pitch, minPitch, maxPitch);
    }

    void Zoom(float scroll)
    {
        // 휠 값은 OS/브라우저마다 크기가 달라서(Windows 120, 브라우저 100 등) 부호만 쓴다
        float notch = Mathf.Sign(scroll);
        distance *= 1f - notch * zoomStep;        // 거리에 비례: 가까이선 섬세, 멀리선 크게
        distance = Mathf.Clamp(distance, minDistance, maxDistance);
    }

    void Pan(Vector2 delta)
    {
        // 카메라의 오른쪽/앞 방향을 바닥면(XZ)에 눌러 붙인다.
        // 그냥 forward를 쓰면 내려다보는 각도 때문에 target이 땅속으로 들어간다.
        Vector3 right = Vector3.ProjectOnPlane(transform.right, Vector3.up).normalized;
        Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;

        // 마우스를 끄는 방향으로 "바닥을 잡아끄는" 느낌이 나도록 반대로 이동
        Vector3 move = -(right * delta.x + forward * delta.y) * panSpeed * distance;
        target += move;
    }

    static bool IsPointerOverUI()
    {
        // uGUI 버튼 위에 마우스가 있으면 true. IMGUI 패널은 HudWindow로 그린 창만 (2026-12-22: 패널을 끌 때 카메라가 같이 돌지 않게)
        if (Mouse.current != null && HudWindow.IsOverScreen(Mouse.current.position.ReadValue())) return true;
        return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    }

    // ─────────────────── 상태(4개 값) ↔ Transform ───────────────────

    /// <summary>yaw/pitch/distance/target → 카메라 위치·회전</summary>
    void ApplyTransform()
    {
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
        transform.position = target - rotation * Vector3.forward * distance;
        transform.rotation = rotation;            // = LookAt(target)과 같은 결과
    }

    /// <summary>
    /// 현재 카메라 위치와 target → yaw/pitch/distance 역계산.
    /// FlyTo 도착 후, 1인칭에서 전환할 때, 시작할 때 쓴다.
    /// </summary>
    public void SyncFromTransform()
    {
        if (!AnglesFrom(transform.position, target, out yaw, out pitch, out distance)) return;
        ApplyTransform();   // clamp로 값이 바뀌었으면 위치도 맞춰 준다
    }

    /// <summary>
    /// 카메라 위치 + 바라볼 점 → yaw/pitch/distance (제한 범위로 clamp).
    /// Quaternion.Euler(pitch, yaw, 0) * forward = (sin yaw·cos pitch, -sin pitch, cos yaw·cos pitch) 를 거꾸로 푼 것
    /// </summary>
    bool AnglesFrom(Vector3 cameraPos, Vector3 lookAt, out float outYaw, out float outPitch, out float outDistance)
    {
        Vector3 offset = cameraPos - lookAt;             // target → 카메라
        outDistance = Mathf.Clamp(offset.magnitude, minDistance, maxDistance);
        outYaw = yaw;
        outPitch = pitch;
        if (offset.sqrMagnitude < 1e-6f) return false;   // 같은 점이면 각도를 정할 수 없음

        Vector3 dir = -offset.normalized;                // 카메라 → target (바라보는 방향)
        outPitch = Mathf.Clamp(Mathf.Asin(-dir.y) * Mathf.Rad2Deg, minPitch, maxPitch);
        outYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
        return true;
    }

    /// <summary>바라보는 점을 바꾸고 현재 위치 기준으로 다시 계산 (1인칭 → 오빗 전환용)</summary>
    public void SetTargetKeepPosition(Vector3 newTarget)
    {
        target = newTarget;
        SyncFromTransform();
    }

    // ───────────────────────── FlyTo ─────────────────────────

    public void FlyTo(Vector3 cameraPosition, Vector3 lookAt)
        => FlyTo(cameraPosition, lookAt, defaultFlyDuration);

    public void FlyTo(Vector3 cameraPosition, Vector3 lookAt, float duration)
    {
        if (flyRoutine != null) StopCoroutine(flyRoutine);   // 날아가는 중 다시 누르면 새 목적지로
        rotating = panning = false;
        flyRoutine = StartCoroutine(FlyRoutine(cameraPosition, lookAt, duration));
    }

    /// <summary>
    /// 카메라 위치를 직선으로 옮기지 않고, 궤도 값(target, yaw, pitch, distance)을 각각 보간한다.
    ///  - 위치를 직선 보간 + LookAt 하면, 목적지가 반대편일 때 카메라가 target 근처를 지나가며
    ///    시선이 한순간에 180° 뒤집힌다
    ///  - 각도를 보간하면 target 둘레를 호를 그리며 돌아서 시선이 일정하게 돈다
    ///  - yaw는 LerpAngle로 짧은 쪽(최대 180°)으로 돈다 (350° → 10°는 20°만 회전)
    ///  - distance는 로그 공간에서 보간: 10 m → 50 m처럼 크게 바뀌어도 확대 속도가 일정하게 느껴진다
    /// </summary>
    IEnumerator FlyRoutine(Vector3 endPos, Vector3 endTarget, float duration)
    {
        Vector3 startTarget = target;
        float startYaw = yaw, startPitch = pitch;
        float startDistance = Mathf.Max(distance, minDistance);   // Log(0) 방지 (Start 전에 호출된 경우)

        if (!AnglesFrom(endPos, endTarget, out float endYaw, out float endPitch, out float endDistance))
        {
            endYaw = yaw; endPitch = pitch; endDistance = distance;
        }

        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;                        // 시간 누적에는 deltaTime을 쓴다
            float t = Mathf.Clamp01(elapsed / duration);      // 진행률 0 → 1
            float eased = t * t * (3f - 2f * t);              // smoothstep: ease in-out

            target = Vector3.Lerp(startTarget, endTarget, eased);
            yaw = Mathf.LerpAngle(startYaw, endYaw, eased);
            pitch = Mathf.Lerp(startPitch, endPitch, eased);
            distance = Mathf.Exp(Mathf.Lerp(Mathf.Log(startDistance), Mathf.Log(endDistance), eased));
            ApplyTransform();
            yield return null;                                // 다음 프레임까지 대기
        }

        // 마지막 프레임 오차 없이 정확히 도착. 상태 값이 이미 맞으므로 바로 오빗 조작 가능
        target = endTarget;
        yaw = endYaw; pitch = endPitch; distance = endDistance;
        ApplyTransform();
        flyRoutine = null;
    }
}
