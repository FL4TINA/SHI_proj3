using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 로봇팔 (P6 TwoLinkIK를 장면용으로 정리한 것). 입력·화면 표시 없이 "툴 끝을 이 점들로 직선 이동"만 한다.
/// P6 연습용 ArmController와 같은 방식: 명령점을 직선으로 옮기며 매 프레임 IK를 다시 풀고, 베이스 yaw만 회전 속도를 제한한다.
///
/// 계층 (Build Arm 메뉴가 만든다. 관절 오브젝트의 원점 = 회전축, 마디는 로컬 +Z로 뻗음. 이름은 CLAUDE.md 에셋 규칙):
///   RobotArm(이 스크립트, 받침대 윗면) ─ Base
///                                     └ Turret(yaw) └ Shoulder(pitch) ─ UpperArm
///                                                                     └ Elbow(pitch) ─ Forearm
///                                                                                     └ Wrist(pitch) ─ Tool
///                                                                                                     └ Tip ─ SuctionCup
/// Blender 모델(SK_RobotArm.fbx)로 바꾸려면 model 칸에 넣고 ⋮ → Use Model. 관절은 그대로, 큐브 대신 모델 마디가 붙는다.
/// </summary>
public class RobotArm : MonoBehaviour
{
    [Header("Joints (Build Arm이 채운다)")]
    [SerializeField] Transform turret;
    [SerializeField] Transform shoulder;
    [SerializeField] Transform elbow;
    [SerializeField] Transform wrist;
    [SerializeField] Transform tip;

    [Header("Size (m)")]
    [SerializeField] float shoulderHeight = 0.9f;
    [SerializeField] float upperLength = 1.9f;
    [SerializeField] float foreLength = 1.7f;
    [SerializeField] float toolLength = 0.35f;

    [Header("Motion")]
    [SerializeField] float tipSpeed = 1.6f;    // m/s 툴 끝 직선 속도
    [SerializeField] float yawSpeed = 150f;    // 도/s 베이스 회전 한도

    [Header("Materials")]
    [SerializeField] Material armMaterial;     // M_SafetyYellow
    [SerializeField] Material jointMaterial;   // M_Ink

    /// <summary>재생 속도 배율 (0이면 멈춤). ArmBoxPlacer가 LoadingPlayer의 일시정지·배속을 넘긴다</summary>
    public float SpeedScale { get; set; } = 1f;
    public bool IsMoving => waypoints.Count > 0;
    public Vector3 TipWorld => tip != null ? tip.position : transform.TransformPoint(pose.Tip);
    public float MaxReach => upperLength + foreLength;

    TwoLinkIK.Arm arm;
    TwoLinkIK.Result pose;
    Vector3 command;    // 루트 좌표 명령점
    float yaw;
    readonly Queue<Vector3> waypoints = new();

    void Awake()
    {
        arm = new TwoLinkIK.Arm(shoulderHeight, upperLength, foreLength, toolLength);
        command = RestPoint;
        pose = TwoLinkIK.Solve(command, arm);
        yaw = pose.Yaw;
        Apply(pose);
    }

    /// <summary>쉬는 자세: 앞쪽 위로 접은 곳</summary>
    Vector3 RestPoint => new(0f, shoulderHeight + 0.4f, arm.MaxReach * 0.45f);

    void Update()
    {
        float dt = Time.deltaTime * SpeedScale;
        if (waypoints.Count > 0)
        {
            Vector3 next = waypoints.Peek();
            command = Vector3.MoveTowards(command, next, tipSpeed * dt);
            if ((command - next).sqrMagnitude < 1e-8f) waypoints.Dequeue();
        }

        TwoLinkIK.Result goal = TwoLinkIK.Solve(command, arm, yaw);
        yaw = Mathf.MoveTowardsAngle(yaw, goal.Yaw, yawSpeed * dt);
        goal.Yaw = yaw;
        goal.Tip = TwoLinkIK.ForwardTip(goal, arm);
        pose = goal;
        Apply(pose);
    }

    /// <summary>툴 끝이 world 점들을 차례로 직선으로 지나가게 한다 (앞의 경로는 취소)</summary>
    public void MoveThrough(params Vector3[] world)
    {
        waypoints.Clear();
        foreach (Vector3 p in world) waypoints.Enqueue(transform.InverseTransformPoint(p));
    }

    /// <summary>yaw가 명령 방향을 따라잡았는가 (돌면서 끝이 잠깐 경로를 벗어나므로, 집기·놓기 전에 기다린다)</summary>
    public bool Settled => !IsMoving && Mathf.Abs(Mathf.DeltaAngle(yaw, TwoLinkIK.Solve(command, arm, yaw).Yaw)) < 0.5f;

    public bool CanReach(Vector3 world) => TwoLinkIK.Solve(transform.InverseTransformPoint(world), arm, yaw).Reachable;

    void Apply(in TwoLinkIK.Result a)
    {
        TwoLinkIK.ToLocalRotations(a, out var qTurret, out var qShoulder, out var qElbow, out var qWrist);
        if (turret) turret.localRotation = qTurret;
        if (shoulder) shoulder.localRotation = qShoulder;
        if (elbow) elbow.localRotation = qElbow;
        if (wrist) wrist.localRotation = qWrist;
    }

    void OnValidate() => arm = new TwoLinkIK.Arm(shoulderHeight, upperLength, foreLength, toolLength);

    // ───────────── 큐브 팔 만들기 (컴포넌트 ⋮ → Build Arm) ─────────────

    [ContextMenu("Build Arm")]
    public void BuildArm()
    {
        foreach (string n in new[] { "Base", "Turret" })
        {
            Transform old = transform.Find(n);
            if (old) DestroyImmediate(old.gameObject);
        }

        Prim(PrimitiveType.Cylinder, "Base", transform, new Vector3(0f, 0.15f, 0f), new Vector3(0.7f, 0.15f, 0.7f), jointMaterial);
        turret = Joint("Turret", transform, Vector3.zero);
        Prim(PrimitiveType.Cube, "TurretBody", turret, new Vector3(0f, shoulderHeight * 0.5f + 0.15f, 0f),
            new Vector3(0.45f, shoulderHeight - 0.3f, 0.45f), armMaterial);

        shoulder = Joint("Shoulder", turret, new Vector3(0f, shoulderHeight, 0f));
        Prim(PrimitiveType.Sphere, "ShoulderPin", shoulder, Vector3.zero, Vector3.one * 0.34f, jointMaterial);
        Prim(PrimitiveType.Cube, "UpperArm", shoulder, new Vector3(0f, 0f, upperLength * 0.5f), new Vector3(0.22f, 0.24f, upperLength), armMaterial);

        elbow = Joint("Elbow", shoulder, new Vector3(0f, 0f, upperLength));
        Prim(PrimitiveType.Sphere, "ElbowPin", elbow, Vector3.zero, Vector3.one * 0.26f, jointMaterial);
        Prim(PrimitiveType.Cube, "Forearm", elbow, new Vector3(0f, 0f, foreLength * 0.5f), new Vector3(0.17f, 0.18f, foreLength), armMaterial);

        wrist = Joint("Wrist", elbow, new Vector3(0f, 0f, foreLength));
        Prim(PrimitiveType.Sphere, "WristPin", wrist, Vector3.zero, Vector3.one * 0.18f, jointMaterial);
        Prim(PrimitiveType.Cube, "Tool", wrist, new Vector3(0f, 0f, toolLength * 0.5f), new Vector3(0.08f, 0.08f, toolLength), jointMaterial);

        tip = Joint("Tip", wrist, new Vector3(0f, 0f, toolLength));
        Prim(PrimitiveType.Cube, "SuctionCup", tip, new Vector3(0f, 0f, -0.02f), new Vector3(0.26f, 0.26f, 0.04f), jointMaterial);

        arm = new TwoLinkIK.Arm(shoulderHeight, upperLength, foreLength, toolLength);
        command = RestPoint;
        pose = TwoLinkIK.Solve(command, arm);
        Apply(pose);
    }

    // ───────────── Blender 모델로 바꾸기 (컴포넌트 ⋮ → Use Model) ─────────────

    [Header("Model")]
    [Tooltip("SK_RobotArm.fbx. 마디 6개(Base, Turret, UpperArm, Forearm, Wrist, SuctionCup)가 루트 바로 밑에 있고,\n" +
             "각 원점 = 회전 관절, 쉬는 자세 = 팔이 +Z로 수평. 크기는 위 Size 값과 같아야 한다")]
    [SerializeField] GameObject model;

    /// <summary>
    /// 관절 Transform 사슬(Turret → Shoulder → Elbow → Wrist → Tip)은 코드로 만들고, 모델 마디를 각 관절 밑에 붙인다.
    /// FBX 안에서 마디를 중첩시키면 Blender의 축 변환(bake_space_transform)이 중첩 계층에서 로컬 회전을 틀리게 써서,
    /// 모델은 한 층(루트 밑에 나란히)으로 내보내고 계층은 여기서 만든다. 관절 위치는 모델 마디 원점에서 읽어 Size와 비교한다.
    /// </summary>
    [ContextMenu("Use Model")]
    public void UseModel()
    {
        if (model == null) { Debug.LogWarning("[RobotArm] model(SK_RobotArm)을 넣어 주세요"); return; }
        foreach (string n in new[] { "Base", "Turret", "Model" })
        {
            Transform old = transform.Find(n);
            if (old) DestroyImmediate(old.gameObject);
        }

        // 모델을 쉬는 자세로 루트에 맞춰 놓고 마디를 하나씩 떼어 관절에 붙인다
        var inst = Instantiate(model, transform, false);
        inst.name = "Model";
        Transform Part(string n) => inst.transform.Find(n);

        Vector3 Pos(string n) => Part(n) != null ? Part(n).localPosition : Vector3.zero;
        CheckSize("어깨 높이", shoulderHeight, Pos("UpperArm").y);
        CheckSize("상완", upperLength, Pos("Forearm").z - Pos("UpperArm").z);
        CheckSize("전완", foreLength, Pos("Wrist").z - Pos("Forearm").z);
        CheckSize("툴", toolLength, Pos("SuctionCup").z - Pos("Wrist").z);

        turret = Joint("Turret", transform, Vector3.zero);
        shoulder = Joint("Shoulder", turret, new Vector3(0f, shoulderHeight, 0f));
        elbow = Joint("Elbow", shoulder, new Vector3(0f, 0f, upperLength));
        wrist = Joint("Wrist", elbow, new Vector3(0f, 0f, foreLength));
        tip = Joint("Tip", wrist, new Vector3(0f, 0f, toolLength));

        Attach(Part("Base"), transform);
        Attach(Part("Turret"), turret);
        Attach(Part("UpperArm"), shoulder);
        Attach(Part("Forearm"), elbow);
        Attach(Part("Wrist"), wrist);
        Attach(Part("SuctionCup"), tip);
        DestroyImmediate(inst);

        arm = new TwoLinkIK.Arm(shoulderHeight, upperLength, foreLength, toolLength);
        command = RestPoint;
        pose = TwoLinkIK.Solve(command, arm);
        Apply(pose);
    }

    static void Attach(Transform part, Transform joint)
    {
        if (part == null) return;
        part.SetParent(joint, false);     // 마디 원점 = 관절 → 로컬 0
        part.localPosition = Vector3.zero;
        part.localRotation = Quaternion.identity;
    }

    static void CheckSize(string label, float expected, float model)
    {
        if (Mathf.Abs(expected - model) > 0.001f) Debug.LogWarning($"[RobotArm] {label}: 코드 {expected} m ≠ 모델 {model:0.###} m");
    }

    static Transform Joint(string jointName, Transform parent, Vector3 localPos)
    {
        var t = new GameObject(jointName).transform;
        t.SetParent(parent, false);
        t.localPosition = localPos;
        return t;
    }

    static void Prim(PrimitiveType type, string primName, Transform parent, Vector3 localPos, Vector3 size, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = primName;
        DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = size;
        if (mat) go.GetComponent<Renderer>().sharedMaterial = mat;
    }
}
