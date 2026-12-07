using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// P6 큐브 로봇팔 조종기. 계산은 TwoLinkIK(순수 C#)가 하고, 이 클래스는 입력·이동·화면 표시만 맡는다.
///
/// 조작:
///   바닥 클릭 → 툴 끝이 그 점으로 간다 (들어 올림 → 수평 이동 → 수직 하강, P5 DropPath와 같은 경로)
///   F → 마우스 따라가기 켜기/끄기 (커서 아래 바닥점을 계속 쫓는다)
///   카메라는 OrbitCamera 그대로 (드래그 회전). 드래그와 클릭은 "누른 뒤 몇 픽셀 움직였나"로 구분
///
/// 움직임 방식:
///   관절 각을 직접 보간하지 않고, "명령점"(툴 끝이 가야 할 점)을 직선으로 옮기면서 매 프레임 IK를 다시 푼다.
///   → 툴 끝이 직선으로 움직인다 (상자를 내릴 때 수직으로 내려가야 옆 상자를 안 긁는다)
///   베이스 yaw만 회전 속도를 제한한다 (베이스 바로 위를 지나갈 때 yaw가 180° 튀는 것 방지)
///
/// 계층 (Build Cube Arm 메뉴가 만든다. 각 관절 오브젝트의 원점 = 회전축, 마디는 로컬 +Z로 뻗음):
///   ArmRoot(이 스크립트) ─ Base(받침대 큐브)
///                       └ Turret(yaw) └ Shoulder(pitch) ─ UpperArm 큐브
///                                                       └ Elbow(pitch) ─ Forearm 큐브
///                                                                       └ Wrist(pitch) ─ Tool 큐브
///                                                                                       └ Tip
/// </summary>
public class ArmController : MonoBehaviour
{
    [Header("Joints (Build Cube Arm이 채운다)")]
    [SerializeField] Transform turret;
    [SerializeField] Transform shoulder;
    [SerializeField] Transform elbow;
    [SerializeField] Transform wrist;
    [SerializeField] Transform tip;

    [Header("Arm size (m)")]
    [SerializeField] float shoulderHeight = 1.2f;
    [SerializeField] float upperLength = 1.8f;
    [SerializeField] float foreLength = 1.6f;
    [SerializeField] float toolLength = 0.4f;

    [Header("Motion")]
    [Tooltip("툴 끝 직선 이동 속도 (m/s)")]
    [SerializeField] float tipSpeed = 1.5f;
    [Tooltip("베이스 회전 최대 속도 (도/s)")]
    [SerializeField] float yawSpeed = 120f;
    [Tooltip("이동할 때 들어 올리는 높이 (루트 기준 m). 바닥을 끌고 가지 않게")]
    [SerializeField] float travelHeight = 1.0f;

    [Header("Input / View")]
    [SerializeField] Camera cam;
    [Tooltip("이 픽셀보다 많이 움직이면 클릭이 아니라 카메라 드래그로 본다")]
    [SerializeField] float clickSlopPixels = 6f;
    [SerializeField] bool followMouse;
    [SerializeField] bool showGui = true;

    [Header("Materials (URP 에셋 머티리얼. 비우면 WebGL에서 분홍색)")]
    [SerializeField] Material armMaterial;      // M_SafetyYellow
    [SerializeField] Material jointMaterial;    // M_Ink
    [SerializeField] Material markerMaterial;   // 목표 표시·도달 범위 원

    static readonly Color ReachableColor = new(0.2f, 0.8f, 0.3f);
    static readonly Color ClampedColor = new(0.85f, 0.14f, 0.1f);   // 파손 빨강 #D9231A 근처

    TwoLinkIK.Arm arm;
    TwoLinkIK.Result pose;          // 지금 적용된 각도
    Vector3 command;                // 명령점 (루트 좌표). 매 프레임 여기를 IK로 푼다
    float yaw;                      // 속도 제한이 걸린 실제 베이스 yaw
    readonly Queue<Vector3> waypoints = new();

    Transform marker;
    Material markerMat;
    Vector2 pressPos;
    bool pressed;

    // ---- 바깥에서 쓰는 API (P5와 합칠 때 "집어서 놓기"에 쓴다) ----
    public bool IsMoving => waypoints.Count > 0;
    public bool LastReachable => pose.Reachable;
    public Vector3 TipWorld => tip ? tip.position : transform.TransformPoint(pose.Tip);
    public Transform Tip => tip;

    void Awake()
    {
        arm = new TwoLinkIK.Arm(shoulderHeight, upperLength, foreLength, toolLength);
        if (!cam) cam = Camera.main;

        // 시작 자세: 앞쪽 바닥을 짚은 상태
        command = new Vector3(0f, 0f, arm.MaxReach * 0.55f);
        pose = TwoLinkIK.Solve(command, arm);
        yaw = pose.Yaw;
        Apply(pose);
    }

    void Start()
    {
        markerMat = markerMaterial ? new Material(markerMaterial) : null;
        marker = CreateMarker();
        CreateReachRings();
    }

    void Update()
    {
        HandleInput();
        StepCommand(Time.deltaTime);

        // 매 프레임 명령점을 다시 푼다. yaw는 속도 제한을 걸어 따라가게 한다
        TwoLinkIK.Result goal = TwoLinkIK.Solve(command, arm, yaw);
        yaw = Mathf.MoveTowardsAngle(yaw, goal.Yaw, yawSpeed * Time.deltaTime);
        goal.Yaw = yaw;
        goal.Tip = TwoLinkIK.ForwardTip(goal, arm);
        pose = goal;
        Apply(pose);
    }

    /// <summary>툴 끝을 world 점으로 보낸다. 들어 올림 → 수평 → 수직 하강</summary>
    public void SetTarget(Vector3 world)
    {
        Vector3 goal = transform.InverseTransformPoint(world);
        waypoints.Clear();
        float travelY = Mathf.Max(travelHeight, goal.y, command.y);
        // P5 LoadingPlayer.DropPath와 같은 경로: [지금 위치 위] → [목표 위] → [목표]
        foreach (Vector3 p in LoadingPlayer.DropPath(command, goal, travelY)) waypoints.Enqueue(p);
    }

    /// <summary>코루틴용: 목표에 도착할 때까지 기다린다</summary>
    public IEnumerator MoveTipTo(Vector3 world)
    {
        SetTarget(world);
        while (IsMoving) yield return null;
    }

    void StepCommand(float dt)
    {
        if (waypoints.Count == 0) return;
        Vector3 next = waypoints.Peek();
        command = Vector3.MoveTowards(command, next, tipSpeed * dt);
        if ((command - next).sqrMagnitude < 1e-8f) waypoints.Dequeue();
    }

    void HandleInput()
    {
        var mouse = Mouse.current;
        var keyboard = Keyboard.current;
        if (keyboard != null && keyboard.fKey.wasPressedThisFrame)
        {
            followMouse = !followMouse;
            waypoints.Clear();
        }
        if (mouse == null || !cam) return;

        Vector2 pos = mouse.position.ReadValue();
        bool hasFloor = RaycastFloor(pos, out Vector3 floorWorld);

        // 목표 표시: 따라가기 모드면 커서 위치, 아니면 마지막 목표
        if (followMouse && hasFloor)
        {
            Vector3 goal = transform.InverseTransformPoint(floorWorld);
            waypoints.Clear();
            waypoints.Enqueue(goal);
            ShowMarker(floorWorld, TwoLinkIK.Solve(goal, arm, yaw).Reachable);
        }

        // 클릭 = 누른 곳과 뗀 곳이 거의 같을 때 (드래그는 OrbitCamera가 가져간다)
        if (mouse.leftButton.wasPressedThisFrame && !IsPointerOverUI())
        {
            pressed = true;
            pressPos = pos;
        }
        if (mouse.leftButton.wasReleasedThisFrame && pressed)
        {
            pressed = false;
            bool isClick = (pos - pressPos).sqrMagnitude <= clickSlopPixels * clickSlopPixels;
            if (isClick && hasFloor && !followMouse)
            {
                SetTarget(floorWorld);
                Vector3 goal = transform.InverseTransformPoint(floorWorld);
                ShowMarker(floorWorld, TwoLinkIK.Solve(goal, arm, yaw).Reachable);
            }
        }
    }

    bool RaycastFloor(Vector2 screen, out Vector3 world)
    {
        // 바닥 콜라이더 없이 수학 평면과 교차. 팔 루트 높이의 수평면
        var plane = new Plane(Vector3.up, transform.position);
        Ray ray = cam.ScreenPointToRay(screen);
        if (plane.Raycast(ray, out float t))
        {
            world = ray.GetPoint(t);
            return true;
        }
        world = default;
        return false;
    }

    static bool IsPointerOverUI() => EventSystem.current && EventSystem.current.IsPointerOverGameObject();

    void Apply(in TwoLinkIK.Result a)
    {
        TwoLinkIK.ToLocalRotations(a, out var qTurret, out var qShoulder, out var qElbow, out var qWrist);
        if (turret) turret.localRotation = qTurret;
        if (shoulder) shoulder.localRotation = qShoulder;
        if (elbow) elbow.localRotation = qElbow;
        if (wrist) wrist.localRotation = qWrist;
    }

    // ---------------- 표시 ----------------

    Transform CreateMarker()
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = "TargetMarker";
        Destroy(go.GetComponent<Collider>());
        if (markerMat) go.GetComponent<Renderer>().sharedMaterial = markerMat;
        go.transform.localScale = new Vector3(0.18f, 0.004f, 0.18f);
        go.SetActive(false);
        return go.transform;
    }

    void ShowMarker(Vector3 world, bool reachable)
    {
        if (!marker) return;
        marker.gameObject.SetActive(true);
        marker.position = world + Vector3.up * 0.005f;
        if (markerMat) markerMat.color = reachable ? ReachableColor : ClampedColor;
    }

    /// <summary>바닥에서 닿을 수 있는 범위 (바깥 원 = 최대, 안쪽 원 = 너무 가까워 접어도 못 닿는 곳)</summary>
    void CreateReachRings()
    {
        Vector2 reach = TwoLinkIK.FloorReach(arm);
        CreateRing("ReachMax", reach.y);
        if (reach.x > 0.01f) CreateRing("ReachMin", reach.x);
    }

    void CreateRing(string ringName, float radius)
    {
        var go = new GameObject(ringName);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.loop = true;
        lr.widthMultiplier = 0.03f;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (markerMaterial)
        {
            var m = new Material(markerMaterial) { color = new Color(1f, 0.77f, 0f) };   // 안전 노랑
            lr.sharedMaterial = m;
        }
        const int segments = 96;
        lr.positionCount = segments;
        for (int i = 0; i < segments; i++)
        {
            float a = i * Mathf.PI * 2f / segments;
            lr.SetPosition(i, new Vector3(Mathf.Sin(a) * radius, 0.01f, Mathf.Cos(a) * radius));
        }
    }

    void OnGUI()
    {
        UiFont.Apply();   // WebGL에서 한글이 보이도록 (UiFont 참고)
        if (!showGui) return;
        GUILayout.BeginArea(new Rect(Screen.width - 290, 10, 280, 200), GUI.skin.box);
        GUILayout.Label("P6 2마디 IK");
        GUILayout.Label(followMouse ? "모드: 마우스 따라가기 (F로 끄기)" : "모드: 바닥 클릭 (F: 따라가기)");
        GUILayout.Label($"yaw {pose.Yaw,6:F1}°  어깨 {pose.Shoulder,6:F1}°");
        GUILayout.Label($"팔꿈치 {pose.Elbow,6:F1}°  손목 {pose.Wrist,6:F1}°");
        GUILayout.Label(pose.Reachable ? "도달 가능" : "도달 불가 → 최대/최소 거리로 클램프");
        Vector2 reach = TwoLinkIK.FloorReach(arm);
        GUILayout.Label($"바닥 도달 반경 {reach.x:F2} ~ {reach.y:F2} m");
        GUILayout.EndArea();
    }

    void OnValidate()
    {
        arm = new TwoLinkIK.Arm(shoulderHeight, upperLength, foreLength, toolLength);
    }

    // ---------------- 큐브 팔 만들기 (에디터에서 컴포넌트 ⋮ 메뉴 → Build Cube Arm) ----------------

    [ContextMenu("Build Cube Arm")]
    void BuildCubeArm()
    {
        foreach (string n in new[] { "Base", "Turret" })
        {
            Transform old = transform.Find(n);
            if (old) DestroyImmediate(old.gameObject);
        }

        // 받침대 (회전 안 함)
        Cube("Base", transform, new Vector3(0f, shoulderHeight * 0.5f - 0.1f, 0f),
             new Vector3(0.6f, shoulderHeight - 0.2f, 0.6f), jointMaterial);

        turret = Joint("Turret", transform, Vector3.zero);
        Cube("TurretHead", turret, new Vector3(0f, shoulderHeight, 0f), new Vector3(0.45f, 0.3f, 0.45f), armMaterial);

        shoulder = Joint("Shoulder", turret, new Vector3(0f, shoulderHeight, 0f));
        Sphere("ShoulderPin", shoulder, 0.3f);
        Cube("UpperArm", shoulder, new Vector3(0f, 0f, upperLength * 0.5f), new Vector3(0.2f, 0.2f, upperLength), armMaterial);

        elbow = Joint("Elbow", shoulder, new Vector3(0f, 0f, upperLength));
        Sphere("ElbowPin", elbow, 0.24f);
        Cube("Forearm", elbow, new Vector3(0f, 0f, foreLength * 0.5f), new Vector3(0.16f, 0.16f, foreLength), armMaterial);

        wrist = Joint("Wrist", elbow, new Vector3(0f, 0f, foreLength));
        Sphere("WristPin", wrist, 0.18f);
        Cube("Tool", wrist, new Vector3(0f, 0f, toolLength * 0.5f), new Vector3(0.08f, 0.08f, toolLength), jointMaterial);

        tip = Joint("Tip", wrist, new Vector3(0f, 0f, toolLength));
        Cube("SuctionCup", tip, new Vector3(0f, 0f, -0.02f), new Vector3(0.22f, 0.22f, 0.04f), jointMaterial);

        arm = new TwoLinkIK.Arm(shoulderHeight, upperLength, foreLength, toolLength);
        pose = TwoLinkIK.Solve(new Vector3(0f, 0f, arm.MaxReach * 0.55f), arm);
        Apply(pose);
    }

    static Transform Joint(string jointName, Transform parent, Vector3 localPos)
    {
        var t = new GameObject(jointName).transform;
        t.SetParent(parent, false);
        t.localPosition = localPos;
        return t;
    }

    static void Cube(string cubeName, Transform parent, Vector3 localPos, Vector3 size, Material mat)
        => Prim(PrimitiveType.Cube, cubeName, parent, localPos, size, mat);

    void Sphere(string sphereName, Transform parent, float d)
        => Prim(PrimitiveType.Sphere, sphereName, parent, Vector3.zero, Vector3.one * d, jointMaterial);

    static void Prim(PrimitiveType type, string primName, Transform parent, Vector3 localPos, Vector3 size, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = primName;
        DestroyImmediate(go.GetComponent<Collider>());   // 클릭은 수학 평면으로 받으니 콜라이더 불필요
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = size;
        if (mat) go.GetComponent<Renderer>().sharedMaterial = mat;
    }
}
