using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 적치장 점검 드론 조종 (2026-12-14). InspectionDrone 루트에 Rigidbody(중력 끔, 감쇠 1.5 / 3)와 함께 붙인다.
/// 기수 = 로컬 +z (transform.forward). 원점 = 스키드 바닥.
///
/// 수동 (기본): W/S 앞뒤 · A/D 좌우 · Q/E 기수 회전 · Space 상승 · Left Ctrl 하강 · Shift 빠르게
///              마우스 오른쪽 드래그 = 짐벌 Yaw·Pitch, 휠 = 짐벌 카메라 줌(FOV)
///              스테이션에 있을 때 Space = 문 열고 패드 올린 뒤 이륙. 패드 위 0.15 m 안에서 멈추면 착륙
/// 자동 (Tab): DroneAutopilot 상태 머신 Idle → Takeoff(순항 고도) → Patrol("Inspectable" 대상 경유점) → Return → Land
///              H = 지금 순찰을 그만두고 스테이션으로 복귀·착륙
/// 비행 금지 조건(FlightBlocked, 예: 조선소 비·눈)이면 이륙하지 않고, 날고 있으면 복귀한다
/// 로직은 DroneAutopilot·DronePatrolRoute(순수 C#)에 있고, 여기서는 입력·Rigidbody·부품 회전만 한다
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class DroneInspectorController : MonoBehaviour
{
    [Header("부품 (비우면 이름으로 찾음)")]
    [SerializeField] Transform frame;            // 기울어지는 몸체 (Body·Arms·LandingGear·Propeller)
    [SerializeField] Transform gimbalYaw, gimbalPitch;
    [SerializeField] Transform[] propellers = new Transform[4];   // FL, FR, RL, RR
    [SerializeField] Camera gimbalCamera;
    [SerializeField] DroneDock dock;

    [Header("비행")]
    [SerializeField] float manualSpeed = DroneSpec.ManualSpeed;
    [SerializeField] float fastMultiplier = 2f;
    [SerializeField] float acceleration = 6f;
    [SerializeField] float climbSpeed = DroneSpec.ClimbSpeed;
    [SerializeField] float yawSpeed = DroneSpec.YawSpeed;
    [SerializeField] float maxTilt = 14f;

    [Header("자동 순찰")]
    [SerializeField] string inspectableTag = "Inspectable";
    [SerializeField] float patrolAltitude = DroneSpec.PatrolAltitude;
    [Tooltip("스테이션에서 순찰 구역까지 가는 고도. 경로 위 건물이 순찰 고도보다 높으면 올린다 (0 = 순찰 고도와 같음)")]
    [SerializeField] float transitAltitude = 0f;
    [Tooltip("켜면 이 XZ 사각형 안에 중심이 있는 대상만 순찰 (조선소 = 적치장)")]
    [SerializeField] bool usePatrolArea;
    [SerializeField] Rect patrolArea;

    [Header("짐벌")]
    [SerializeField] float gimbalMouseSensitivity = 0.15f;
    [SerializeField] float minFov = 8f, maxFov = 70f;

    public bool InputEnabled = true;
    /// <summary>false면 수동 비행·짐벌 마우스·휠 줌·Space 이륙을 끈다 (조선소: 정사영상 촬영 전용, 자동 비행만). Tab = 시작 / 중단(복귀)</summary>
    public bool ManualControl = true;
    /// <summary>자동 비행 경유점을 만드는 함수. 비우면 "Inspectable" 대상 순찰 (BuildRoute). 조선소는 DroneSurvey.StartRoute</summary>
    public System.Func<List<DroneWaypoint>> RouteProvider;
    public float PatrolAltitude { get => patrolAltitude; set => patrolAltitude = value; }
    /// <summary>비행 금지면 이유 문자열, 아니면 null (예: 조선소 날씨)</summary>
    public System.Func<string> FlightBlocked;

    public bool AutoMode { get; private set; }
    public bool Docked { get; private set; }
    public bool Preparing { get; private set; }     // 스테이션 문 여는 중 (이륙 대기)
    public DroneAutopilot Autopilot { get; } = new();
    public string BlockReason { get; private set; }
    public float GimbalPitch => gPitch;
    public float GimbalYaw => gYaw;
    public float Fov => gimbalCamera != null ? gimbalCamera.fieldOfView : 0f;
    public float Altitude => transform.position.y;
    public float Speed => rb != null ? rb.linearVelocity.magnitude : 0f;
    public Camera GimbalCamera => gimbalCamera;
    public DroneDock Dock => dock;
    public int RouteCount => Autopilot.Route.Count;
    public string InspectableTag => inspectableTag;

    public void SetPatrolArea(Rect area) { usePatrolArea = true; patrolArea = area; }
    public void SetTransitAltitude(float y) => transitAltitude = y;

    Rigidbody rb;
    Transform homeParent;
    float yaw, gPitch = -30f, gYaw, propSpin;
    float gPitchTarget = -30f, gYawTarget;
    bool takeoffRequested;
    DroneAutopilot.Command lastCmd;

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        rb.useGravity = false;
        rb.linearDamping = 1.5f;
        rb.angularDamping = 3f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        rb.maxAngularVelocity = 0f;

        if (frame == null) frame = transform.Find("Frame");
        if (gimbalYaw == null) gimbalYaw = FindDeep(transform, "Gimbal_Yaw");
        if (gimbalPitch == null) gimbalPitch = FindDeep(transform, "Gimbal_Pitch");
        string[] names = { "Propeller_FL", "Propeller_FR", "Propeller_RL", "Propeller_RR" };
        for (int i = 0; i < 4; i++) if (propellers[i] == null) propellers[i] = FindDeep(transform, names[i]);
        if (gimbalCamera == null && gimbalPitch != null) gimbalCamera = gimbalPitch.GetComponentInChildren<Camera>(true);
        homeParent = transform.parent;
        yaw = transform.eulerAngles.y;
    }

    void Start()
    {
        if (dock != null)
        {
            transform.position = dock.PadTop;
            AttachToPad();
        }
    }

    static Transform FindDeep(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
        return null;
    }

    // ---------------- 입력 ----------------
    void Update()
    {
        BlockReason = FlightBlocked?.Invoke();
        if (Docked && dock != null) transform.position = dock.PadTop;   // 패드 리프트와 같이 오르내림
        var kb = Keyboard.current;
        var mouse = Mouse.current;
        if (InputEnabled && kb != null)
        {
            if (kb.tabKey.wasPressedThisFrame) ToggleAuto();
            if (kb.hKey.wasPressedThisFrame) ReturnHome();
            if (ManualControl && !AutoMode && Docked && kb.spaceKey.wasPressedThisFrame) takeoffRequested = true;
        }
        if (InputEnabled && ManualControl && mouse != null && !AutoMode)
        {
            if (mouse.rightButton.isPressed)
            {
                var d = mouse.delta.ReadValue() * gimbalMouseSensitivity;
                gYawTarget = Mathf.Clamp(gYawTarget + d.x, -170f, 170f);
                gPitchTarget = Mathf.Clamp(gPitchTarget + d.y, DroneSpec.GimbalPitchMin, DroneSpec.GimbalPitchMax);
            }
        }
        if (InputEnabled && ManualControl && mouse != null && gimbalCamera != null)
        {
            float s = mouse.scroll.ReadValue().y;   // 에디터 ±120, WebGL은 브라우저마다 달라 부호만 쓴다
            if (Mathf.Abs(s) > 0.01f) gimbalCamera.fieldOfView = Mathf.Clamp(gimbalCamera.fieldOfView - Mathf.Sign(s) * 4f, minFov, maxFov);
        }
    }

    public void ToggleAuto()
    {
        if (AutoMode && !ManualControl) { ReturnHome(); return; }   // 수동 조종이 없으면 중단 = 복귀
        if (AutoMode)
        {
            AutoMode = false;            // 수동으로 넘김: 그 자리에서 정지 비행
            Autopilot.Stop();
            return;
        }
        if (BlockReason != null && Docked) return;
        if (!Docked && !ManualControl) return;   // 복귀 중에는 다시 시작하지 않음 (착륙 뒤에)
        var route = RouteProvider != null ? RouteProvider() : BuildRoute();
        var home = dock != null ? new Vector3(dock.transform.position.x, Units.CmToM(DroneSpec.PadRaisedCm) + dock.transform.position.y, dock.transform.position.z) : transform.position;
        Autopilot.Begin(route, home, Mathf.Max(patrolAltitude, transitAltitude));
        AutoMode = true;
        if (Docked) takeoffRequested = true;
    }

    public void ReturnHome()
    {
        if (Docked) return;
        if (!AutoMode)
        {
            var home = dock != null ? new Vector3(dock.transform.position.x, Units.CmToM(DroneSpec.PadRaisedCm) + dock.transform.position.y, dock.transform.position.z) : transform.position;
            Autopilot.Begin(new List<DroneWaypoint>(), home, Mathf.Max(transform.position.y, Mathf.Min(patrolAltitude, transform.position.y + 5f)));
            AutoMode = true;
        }
        Autopilot.ReturnHome();
    }

    /// <summary>"Inspectable" 태그 대상 → 순찰 경유점</summary>
    public List<DroneWaypoint> BuildRoute()
    {
        var targets = new List<InspectTarget>();
        GameObject[] tagged;
        try { tagged = GameObject.FindGameObjectsWithTag(inspectableTag); }
        catch (UnityException) { Debug.LogWarning($"Drone: 태그 '{inspectableTag}'가 없음"); tagged = new GameObject[0]; }
        foreach (var go in tagged)
        {
            if (!TryBounds(go, out var b)) continue;
            if (usePatrolArea && !patrolArea.Contains(new Vector2(b.center.x, b.center.z))) continue;
            var ins = go.GetComponent<IInspectable>();
            targets.Add(new InspectTarget(ins != null ? ins.InspectName : go.name, b));
        }
        var home = dock != null ? dock.transform.position : transform.position;
        return DronePatrolRoute.Build(home, targets, patrolAltitude);
    }

    static bool TryBounds(GameObject go, out Bounds b)
    {
        b = default;
        bool any = false;
        foreach (var c in go.GetComponentsInChildren<Collider>())
        {
            if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
        }
        if (any) return true;
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return any;
    }

    // ---------------- 스테이션 붙고 떼기 ----------------
    void AttachToPad()
    {
        Docked = true;
        rb.isKinematic = true;
        rb.interpolation = RigidbodyInterpolation.None;   // 보간을 켜 두면 패드가 움직여도 Rigidbody가 옛 위치로 되돌림
        if (dock != null)
        {
            transform.SetParent(dock.Pad, true);
            transform.position = dock.PadTop;
            dock.Stow();
        }
    }

    void Detach()
    {
        Docked = false;
        transform.SetParent(homeParent, true);
        rb.isKinematic = false;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.linearVelocity = Vector3.zero;
        yaw = transform.eulerAngles.y;
    }

    // ---------------- 비행 ----------------
    void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        if (Docked)
        {
            Preparing = false;
            if (!takeoffRequested) return;
            if (BlockReason != null) { takeoffRequested = false; if (AutoMode) { AutoMode = false; Autopilot.Stop(); } return; }
            if (dock != null && (!dock.IsDeployed || dock.Busy))
            {
                Preparing = true;
                dock.Deploy();
                return;
            }
            takeoffRequested = false;
            Detach();
            if (!AutoMode) rb.linearVelocity = Vector3.up * climbSpeed;   // 패드에서 살짝 떠오름
            return;
        }

        Vector3 desired;
        float? yawTarget = null;
        if (AutoMode)
        {
            if (BlockReason != null) Autopilot.ReturnHome();
            lastCmd = Autopilot.Tick(rb.position, dt);
            desired = lastCmd.Velocity;
            yawTarget = lastCmd.Yaw;
            gPitchTarget = lastCmd.GimbalPitch;
            gYawTarget = lastCmd.GimbalYawWorld.HasValue ? Mathf.DeltaAngle(yaw, lastCmd.GimbalYawWorld.Value) : 0f;
            if (lastCmd.Landed)
            {
                AutoMode = false;
                Autopilot.Stop();
                rb.linearVelocity = Vector3.zero;
                AttachToPad();
                return;
            }
        }
        else desired = ManualVelocity(dt);

        if (yawTarget.HasValue) yaw = Mathf.MoveTowardsAngle(yaw, yawTarget.Value, yawSpeed * dt);
        rb.MoveRotation(Quaternion.Euler(0f, yaw, 0f));

        var v = Vector3.MoveTowards(rb.linearVelocity, desired, acceleration * dt);
        if (rb.position.y > DroneSpec.MaxAltitude && v.y > 0f) v.y = 0f;
        rb.linearVelocity = v;

        if (!AutoMode) TryManualLanding();
    }

    Vector3 ManualVelocity(float dt)
    {
        var kb = Keyboard.current;
        if (!InputEnabled || !ManualControl || kb == null) return Vector3.zero;   // 손을 떼면 그 자리 정지 비행
        float x = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
        float z = (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f);
        float y = (kb.spaceKey.isPressed ? 1f : 0f) - (kb.leftCtrlKey.isPressed ? 1f : 0f);
        float r = (kb.eKey.isPressed ? 1f : 0f) - (kb.qKey.isPressed ? 1f : 0f);
        yaw += r * yawSpeed * dt;
        float speed = manualSpeed * (kb.leftShiftKey.isPressed ? fastMultiplier : 1f);
        var rot = Quaternion.Euler(0f, yaw, 0f);
        var h = rot * Vector3.ClampMagnitude(new Vector3(x, 0f, z), 1f) * speed;
        return new Vector3(h.x, y * climbSpeed, h.z);
    }

    void TryManualLanding()
    {
        if (dock == null || !dock.IsDeployed || dock.Busy) return;
        var top = dock.PadTop;
        var p = rb.position;
        var flat = new Vector2(p.x - top.x, p.z - top.z);
        if (flat.magnitude < 0.5f && p.y - top.y < 0.15f && p.y - top.y > -0.05f && rb.linearVelocity.magnitude < 0.8f)
            AttachToPad();
    }

    // ---------------- 보이는 것: 몸체 기울기, 프로펠러, 짐벌 ----------------
    void LateUpdate()
    {
        float dt = Time.deltaTime;
        bool motors = !Docked || Preparing;
        propSpin = Mathf.MoveTowards(propSpin, motors ? 2160f : 0f, 1800f * dt);   // 초당 6바퀴 (눈에 보이는 속도)
        for (int i = 0; i < propellers.Length; i++)
        {
            if (propellers[i] == null) continue;
            float dir = (i == 0 || i == 3) ? -1f : 1f;   // FL·RR 반시계, FR·RL 시계 (위에서 볼 때)
            propellers[i].Rotate(0f, dir * propSpin * dt, 0f, Space.Self);
        }

        if (frame != null)
        {
            var local = Quaternion.Inverse(transform.rotation) * (rb != null && !Docked ? rb.linearVelocity : Vector3.zero);
            float max = DroneSpec.CruiseSpeed;
            var tilt = Quaternion.Euler(Mathf.Clamp(local.z / max, -1f, 1f) * maxTilt, 0f, -Mathf.Clamp(local.x / max, -1f, 1f) * maxTilt);
            frame.localRotation = Quaternion.Slerp(frame.localRotation, tilt, 1f - Mathf.Exp(-6f * dt));
        }

        gPitch = Mathf.MoveTowards(gPitch, gPitchTarget, 120f * dt);
        gYaw = Mathf.MoveTowardsAngle(gYaw, gYawTarget, 120f * dt);
        if (gimbalYaw != null) gimbalYaw.localRotation = Quaternion.Euler(0f, gYaw, 0f);
        if (gimbalPitch != null) gimbalPitch.localRotation = Quaternion.Euler(-gPitch, 0f, 0f);   // −90 → 아래를 봄
    }

    public string StateText
    {
        get
        {
            if (Preparing) return "이륙 준비 (스테이션 여는 중)";
            if (Docked) return dock != null ? "스테이션 " + dock.Status : "착륙";
            if (!AutoMode) return "수동 비행";
            return Autopilot.State switch
            {
                DroneState.Takeoff => "이륙",
                DroneState.Patrol => $"순찰 {Mathf.Min(Autopilot.Index + 1, Autopilot.Route.Count)}/{Autopilot.Route.Count} · {Autopilot.Target}",
                DroneState.Return => "복귀",
                DroneState.Land => "착륙 중",
                _ => "대기",
            };
        }
    }
}
