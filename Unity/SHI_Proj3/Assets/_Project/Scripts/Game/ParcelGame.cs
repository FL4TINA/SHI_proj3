using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 택배 검사 게임 (장면 ParcelGame). 1인칭으로 택배를 집어 저울 · 줄자로 라벨을 확인하고, 도장을 찍어 분류함에 넣는다.
/// 문제와 채점은 ParcelDay(순수 C#), 여기서는 집기 · 도구 · 하루 진행만. 화면은 ParcelGame.Hud.cs
/// </summary>
public partial class ParcelGame : MonoBehaviour
{
    public enum Phase { Loading, Title, Work, Result }

    [Header("Scene")]
    [SerializeField] Camera cam;
    [SerializeField] FirstPersonController player;
    [SerializeField] Vector3 start = new(0f, 0f, 3.2f), startLook = new(0f, 0f, 7f);
    [Tooltip("첫 택배 자리 (왼쪽 앞). 5개씩 줄을 맞춰 놓는다")]
    [SerializeField] Vector3 unload = new(-7f, 0f, 4.4f);
    [SerializeField] BoxCollider scalePad;
    [SerializeField] Collider departButton;
    [SerializeField] SortBin[] bins;

    [Header("Assets")]
    [SerializeField] GameObject parcelPrefab;
    [SerializeField] Material approveMaterial, rejectMaterial, tapeMaterial;

    [Header("Day")]
    [Tooltip("0이면 켤 때마다 새 문제")]
    [SerializeField] int seed;

    const float Reach = 2.6f, UnloadStep = 0.8f;

    public Phase Now { get; private set; } = Phase.Loading;
    public string Error { get; private set; }
    public ParcelDay Today { get; private set; }
    public float TimeLeft { get; private set; }
    public GameParcel Held { get; private set; }
    public GameParcel OnScale { get; private set; }
    public IReadOnlyList<GameParcel> Parcels => parcels;
    public IReadOnlyList<SortBin> Bins => bins;
    public IReadOnlyList<(GameParcel parcel, ParcelDay.Outcome outcome, string why)> Report => report;
    public FirstPersonController Player => player;
    public Camera Cam => cam;
    public Vector3 ScaleTop => scalePad.bounds.center + Vector3.up * scalePad.bounds.extents.y;

    ItemDto[] items; BoxSizeDto[] boxes;
    readonly List<GameParcel> parcels = new();
    readonly List<(GameParcel, ParcelDay.Outcome, string)> report = new();
    Transform props, tape;
    CharacterController body;
    Quaternion heldTurn;                 // 몸 방향 기준 회전 (90° 단위)
    float holdDistance, stuck, departAsked = -99f;
    bool wasLocked;

    // 이번 프레임에 보고 있는 것
    GameParcel aimed; RaycastHit aim; bool aimButton;
    (Vector3 mid, float cm)? reading;

    async void Start()
    {
        body = player.GetComponent<CharacterController>();
        player.enabled = false;
        player.gameObject.layer = 2;     // Ignore Raycast: 아래를 볼 때 조준선이 자기 몸에 닿지 않게
        try
        {
            IDataSource data = new MockDataSource();
            items = await data.GetItems("inbound");
            boxes = await data.GetBoxSizes();
            if (this == null) return;
            if (seed == 0) seed = new System.Random().Next(1, 100000);
            Load(1);
        }
        catch (Exception e) { Error = e.Message; Debug.LogException(e); }
    }

    // ───────────── 하루 진행 ─────────────

    public void Restart(int newSeed) { seed = newSeed; Load(1); }

    /// <summary>그날의 택배를 하역장에 놓고 안내 화면을 띄운다</summary>
    public void Load(int day)
    {
        if (props != null) Destroy(props.gameObject);
        props = new GameObject("Parcels").transform;
        parcels.Clear(); report.Clear(); Held = null; OnScale = null; reading = null; toast = null;
        Today = ParcelDay.Generate(items, boxes, day, seed);
        TimeLeft = ParcelDay.Seconds;
        var rng = new System.Random(seed + day);
        for (int k = 0; k < Today.Cases.Length; k++)
        {
            Vector3 at = unload + new Vector3(k % 5 * UnloadStep, 0.35f, k / 5 * UnloadStep);
            parcels.Add(GameParcel.Create(Today.Cases[k], parcelPrefab, props, at, rng.Next(4) * 90f + rng.Next(-12, 13)));
        }
        tape = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
        var tapeCollider = tape.GetComponent<Collider>(); tapeCollider.enabled = false; Destroy(tapeCollider);
        tape.SetParent(props, false);
        tape.GetComponent<Renderer>().sharedMaterial = tapeMaterial;
        tape.gameObject.SetActive(false);
        MovePlayer(start, startLook);
        SetCursor(false);
        Now = Phase.Title;
    }

    public void Begin() { Now = Phase.Work; SetCursor(true); Say("왼쪽 노란 칸의 택배를 집어 저울에 올려 보세요", true); }

    /// <summary>트럭 출발 = 하루 끝. 남은 택배가 있으면 한 번 더 물어본다</summary>
    public void AskDepart()
    {
        int left = parcels.Count - parcels.Count(Sorted);
        if (left > 0 && Time.time - departAsked > 4f) { departAsked = Time.time; Say($"아직 {left}개 남았어요. 그래도 보내려면 한 번 더 누르세요", false); return; }
        Depart();
    }

    public void Depart()
    {
        if (Now != Phase.Work) return;
        Release();
        report.Clear();
        foreach (var p in parcels)
        {
            var bin = BinOf(p);
            var (o, why) = Today.Judge(p.Case, p.Stamp, bin == null ? null : bin.Mode, bin != null && bin.reject);
            report.Add((p, o, why));
        }
        reading = null; tape.gameObject.SetActive(false);
        SetCursor(false);
        Now = Phase.Result;
    }

    public SortBin BinOf(GameParcel p) => p == Held ? null : bins.FirstOrDefault(b => b.Contains(p.Box.bounds.center));
    public bool Sorted(GameParcel p) => p.Stamp != Stamp.None && BinOf(p) != null;

    void SetCursor(bool work)
    {
        player.enabled = work;
        Cursor.lockState = work ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !work;
        wasLocked = false;
    }

    public void MovePlayer(Vector3 at, Vector3 look)
    {
        // CharacterController가 켜져 있으면 직접 옮긴 위치를 되돌린다
        body.enabled = false;
        player.transform.position = at + Vector3.up * 0.05f;
        player.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(look - at, Vector3.up));
        body.enabled = true;
    }

    // ───────────── 집기 ─────────────

    public void Grab(GameParcel p)
    {
        if (Now != Phase.Work || Held != null || p == null) return;
        Held = p; stuck = 0f;
        p.Body.useGravity = false;
        Physics.IgnoreCollision(p.Box, body, true);
        heldTurn = Snap(Quaternion.Inverse(Yaw) * p.transform.rotation);
        holdDistance = Mathf.Clamp(0.65f + p.Size.magnitude / 2f, 0.85f, 1.3f);
    }

    public void Release()
    {
        if (Held == null) return;
        Held.Body.useGravity = true;
        Held.Body.linearVelocity = Vector3.ClampMagnitude(Held.Body.linearVelocity, 1f);
        Held.Body.angularVelocity = Vector3.zero;
        Physics.IgnoreCollision(Held.Box, body, false);
        Held = null;
    }

    /// <summary>든 택배를 앞으로 밀기 · 당기기 (눈에서 m)</summary>
    public void Push(float distance) { if (Held != null) holdDistance = Mathf.Clamp(distance, 0.6f + Held.Size.magnitude / 2f * 0.7f, 1.9f); }

    /// <summary>90° 돌리기: axis는 몸 기준 (위 = 옆으로 돌리기, 오른쪽 = 앞으로 굴리기)</summary>
    public void Turn(Vector3 axis, float deg) { if (Held != null) heldTurn = Snap(Quaternion.AngleAxis(deg, axis) * heldTurn); }

    /// <summary>든 택배의 중심이 갈 곳</summary>
    public Vector3 HandPoint => cam.transform.position + cam.transform.forward * holdDistance;

    Quaternion Yaw => Quaternion.Euler(0f, player.transform.eulerAngles.y, 0f);

    static Quaternion Snap(Quaternion q)
    {
        static Vector3 Axis(Vector3 v) { int a = GameParcel.MainAxis(v); var r = Vector3.zero; r[a] = Mathf.Sign(v[a]); return r; }
        Vector3 f = Axis(q * Vector3.forward);
        return Quaternion.LookRotation(f, Axis(Vector3.ProjectOnPlane(q * Vector3.up, f)));
    }

    void FixedUpdate()
    {
        if (Held == null) return;
        var b = Held.Body;
        Vector3 to = HandPoint;
        to.y = Mathf.Max(to.y, Held.Box.bounds.extents.y + 0.03f);
        Vector3 d = to - b.position;
        // 속도로 끌고 가므로 벽 · 책상 · 다른 상자를 뚫지 않는다. 무거울수록 굼뜨다
        float pull = Mathf.Lerp(14f, 6f, Held.Case.TrueKg / 25f);
        b.linearVelocity = Vector3.ClampMagnitude(d * pull, 7f);
        (Yaw * heldTurn * Quaternion.Inverse(b.rotation)).ToAngleAxis(out float deg, out Vector3 axis);
        if (deg > 180f) deg -= 360f;
        b.angularVelocity = Mathf.Abs(deg) < 0.05f || float.IsInfinity(axis.x) ? Vector3.zero : axis * (deg * Mathf.Deg2Rad * pull);
        // 어딘가에 걸려 손에서 멀어지면 놓친다
        stuck = d.magnitude > 1f ? stuck + Time.fixedDeltaTime : 0f;
        if (stuck > 0.6f) { Release(); Say("걸려서 놓쳤어요", false); }
    }

    // ───────────── 도구 ─────────────

    public void Press(Stamp s, GameParcel p, Vector3 normal)
    {
        if (Now != Phase.Work || p == null) return;
        p.SetStamp(s, normal, s == Stamp.Approved ? approveMaterial : rejectMaterial);
        Say(s == Stamp.Approved ? $"{p.Case.Id} 승인 → {ParcelCase.ShipName(p.Case.Ship)} 롤테이너로" : $"{p.Case.Id} 거부 → 거부함으로", s == Stamp.Approved);
    }

    /// <summary>줄자: 가리킨 면에서 가장 가까운 모서리 길이 (0.5 cm 눈금)</summary>
    public float Measure(GameParcel p, Vector3 point, Vector3 normal)
    {
        var (a, b, axis) = p.NearestEdge(point, normal);
        p.Measured[axis] = true;
        float cm = TapeCm(p, axis);
        reading = ((a + b) / 2f, cm);
        tape.gameObject.SetActive(true);
        tape.SetPositionAndRotation((a + b) / 2f, Quaternion.LookRotation(b - a, normal));
        tape.localScale = new Vector3(0.012f, 0.012f, (b - a).magnitude);
        return cm;
    }

    public static float TapeCm(GameParcel p, int axis) => Mathf.Round(Units.MToCm(p.Size[axis]) * 2f) / 2f;

    void UpdateScale()
    {
        OnScale = null;
        Bounds pad = scalePad.bounds;
        foreach (var p in parcels)
        {
            if (p == Held) continue;
            var b = p.Box.bounds;
            // 받침 위에 있고 멈춰 있을 때만 읽는다
            if (Mathf.Abs(b.min.y - pad.max.y) > 0.03f || Mathf.Abs(b.center.x - pad.center.x) > pad.extents.x || Mathf.Abs(b.center.z - pad.center.z) > pad.extents.z) continue;
            if (p.Body.linearVelocity.sqrMagnitude > 0.01f) continue;
            OnScale = p; p.Weighed = p.Case.TrueKg;
            return;
        }
    }

    // ───────────── 매 프레임 ─────────────

    void Update()
    {
        if (Now != Phase.Work) return;
        TimeLeft -= Time.deltaTime;
        if (TimeLeft <= 0f) { TimeLeft = 0f; Depart(); return; }
        foreach (var p in parcels)
            if (p.transform.position.y < -1f) { p.Body.linearVelocity = Vector3.zero; p.Body.position = unload + Vector3.up * 0.6f; }
        UpdateScale();
        LookAhead();

        var kb = Keyboard.current; var mouse = Mouse.current;
        if (kb == null || mouse == null) return;
        // 시선을 고정하려는 첫 클릭은 집기로 치지 않는다
        bool ready = wasLocked && Cursor.lockState == CursorLockMode.Locked;
        wasLocked = Cursor.lockState == CursorLockMode.Locked;
        if (ready && mouse.leftButton.wasPressedThisFrame)
        {
            if (Held != null) Release();
            else if (aimButton) { AskDepart(); if (Now != Phase.Work) return; }
            else if (aimed != null) Grab(aimed);
        }
        if (kb.qKey.wasPressedThisFrame) Turn(Vector3.up, -90f);
        if (kb.eKey.wasPressedThisFrame) Turn(Vector3.up, 90f);
        if (kb.rKey.wasPressedThisFrame) Turn(Vector3.right, 90f);
        float wheel = mouse.scroll.ReadValue().y;
        if (ready && Mathf.Abs(wheel) > 0.01f) Push(holdDistance + Mathf.Sign(wheel) * 0.12f);
        if (kb.tabKey.wasPressedThisFrame) showRules = !showRules;

        var target = Held != null ? Held : aimed;
        Vector3 normal = aimed == target && target != null ? aim.normal : Vector3.up;
        if (kb.digit1Key.wasPressedThisFrame) Press(Stamp.Approved, target, normal);
        if (kb.digit2Key.wasPressedThisFrame) Press(Stamp.Rejected, target, normal);

        reading = null;
        if (kb.fKey.isPressed && aimed != null) Measure(aimed, aim.point, aim.normal);
        else tape.gameObject.SetActive(false);
    }

    void LookAhead()
    {
        aimed = null; aimButton = false;
        if (!Physics.Raycast(cam.transform.position, cam.transform.forward, out aim, Reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return;
        aimed = aim.collider.GetComponentInParent<GameParcel>();
        aimButton = aim.collider == departButton;
    }
}
