using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 물류센터 게임 진행 (장면 WarehouseGame). 걷기 → 검수 → 진열 → 포장 → 적재 → 정산.
/// 문제는 GameRound, 채점은 GameScoring · Metrics, 적재 결과는 PlayerPlacementSolver(적재 JSON)가 맡고
/// 여기서는 단계 전환 · 카메라 · 3D 물체 · 입력만 다룬다. 화면은 WarehouseGame.Hud.cs
/// </summary>
public partial class WarehouseGame : MonoBehaviour
{
    public enum Phase { Loading, Title, Walk, Inspect, Slot, Pack, Load, Result }

    [Serializable]
    public class Spot
    {
        public string title;
        public Vector3 stand, camPos, camLook;   // 걸어갈 자리 · 작업 시점
        public Vector3 work;                     // 물건을 놓는 자리 (받침 윗면)
    }

    [Header("Scene")]
    [SerializeField] Camera cam;
    [SerializeField] FirstPersonController player;
    [SerializeField] Transform cameraPivot;
    [SerializeField] Transform container;            // 롤테이너 안쪽 원점 (왼쪽 앞 바닥)
    [Tooltip("검수, 진열, 포장, 적재 순서")]
    [SerializeField] Spot[] spots = new Spot[4];

    [Header("Assets")]
    [SerializeField] GameObject rackPrefab;
    [SerializeField] GameObject parcelPrefab;
    [SerializeField] Material itemMaterial, fillerMaterial, lineMaterial, ghostOk, ghostBad, beaconMaterial;

    [Header("Round")]
    [Tooltip("0이면 판마다 새 문제")]
    [SerializeField] int seed;

    static readonly Color Fragile = new Color32(0xD9, 0x23, 0x1A, 0xFF);

    public Phase Now { get; private set; } = Phase.Loading;
    public GameRound Round { get; private set; }
    public GameStats Stats { get; private set; }
    public GameScoring.Settlement Result { get; private set; }
    public LoadingPlanDto Plan { get; private set; }
    public PlayerPlacementSolver Loader { get; private set; }
    public int Step { get; private set; }            // 0 ~ 3, 지금(다음) 작업
    public int Index { get; private set; }           // 단계 안에서 몇 번째
    public string Error { get; private set; }

    ItemDto[] items;
    BoxSizeDto[] boxes;
    Transform props, beacon;                          // 이번 단계의 물체 · 갈 곳 표시
    readonly List<Transform> rackViews = new();
    readonly List<Transform> parcelViews = new();     // Loader.Placed와 같은 순서
    Transform ghost;
    Vector3 camFrom; Quaternion rotFrom; float camT = 1f;
    float orbitYaw, zoom = 1f;                        // 작업 시점: 좌우 돌리기 · 휠 확대 (작을수록 가까이)
    int hoverRack = -1, hoverLevel;
    ParcelDto held; PlacementDto preview; int heldRot;

    // ───────────── 판 시작 ─────────────

    async void Start()
    {
        player.enabled = false;
        try
        {
            IDataSource data = new MockDataSource();
            items = await data.GetItems("inbound");
            boxes = await data.GetBoxSizes();
            if (this == null) return;
            NewRound(seed);
        }
        catch (Exception e) { Error = e.Message; Debug.LogException(e); }
    }

    /// <summary>새 판 (s = 0이면 무작위 문제)</summary>
    public void NewRound(int s)
    {
        if (items == null) return;
        Round = GameRound.Generate(items, boxes, s != 0 ? s : new System.Random().Next(1, 100000));
        Stats = new GameStats(); Loader = null; Result = null; Plan = null; Step = 0; Index = 0;
        ClearProps();
        foreach (var v in parcelViews) if (v != null) Destroy(v.gameObject);
        parcelViews.Clear();
        toast = null; packedParcels.Clear();
        Now = Phase.Title;
        SetFree();
        cam.transform.SetParent(null);
        cam.transform.position = new Vector3(0f, 5f, 1f);
        cam.transform.LookAt(new Vector3(0f, 0.5f, 14f));
        camT = 1f;
    }

    public void Begin() { MovePlayer(new Vector3(-13f, 0f, 2.5f), spots[0].stand); GoWalk(); }

    void GoWalk()
    {
        ClearProps();
        Now = Phase.Walk;
        cam.transform.SetParent(cameraPivot, false);
        cam.transform.localPosition = Vector3.zero;
        cam.transform.localRotation = Quaternion.identity;
        camT = 1f;
        player.enabled = true;
        Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
        beacon = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
        Destroy(beacon.GetComponent<Collider>());
        beacon.SetParent(props, false);
        beacon.position = spots[Step].stand + Vector3.up * 0.02f;
        beacon.localScale = new Vector3(1.4f, 0.02f, 1.4f);
        beacon.GetComponent<Renderer>().sharedMaterial = beaconMaterial;
    }

    void MovePlayer(Vector3 at, Vector3 look)
    {
        // CharacterController가 켜져 있으면 transform을 직접 옮겨도 되돌린다
        var cc = player.GetComponent<CharacterController>();
        cc.enabled = false;
        player.transform.position = at + Vector3.up * 0.05f;
        Vector3 d = look - at; d.y = 0f;
        if (d.sqrMagnitude > 0.01f) player.transform.rotation = Quaternion.LookRotation(d);
        cc.enabled = true;
    }

    public float DistanceToSpot => Vector3.ProjectOnPlane(player.transform.position - spots[Step].stand, Vector3.up).magnitude;

    /// <summary>작업장에 들어감 (E). N은 걷지 않고 바로</summary>
    public void EnterStation()
    {
        if (Now != Phase.Walk) return;
        MovePlayer(spots[Step].stand, spots[Step].work);
        SetFree();
        camFrom = cam.transform.position; rotFrom = cam.transform.rotation; camT = 0f;
        cam.transform.SetParent(null);
        ClearProps();
        Index = 0; orbitYaw = 0f;
        Now = Phase.Inspect + Step;
        zoom = Now == Phase.Load ? 0.75f : Now == Phase.Inspect ? 0.85f : 1f;
        switch (Now)
        {
            case Phase.Inspect: ShowLot(); break;
            case Phase.Slot: ShowRacks(); break;
            case Phase.Pack: ShowOrder(); break;
            case Phase.Load: BeginLoad(); break;
        }
    }

    void FinishStation()
    {
        Step++;
        MovePlayer(spots[Step - 1].stand, spots[Step].stand);   // 다음 작업장 쪽을 보고 시작
        GoWalk(); Say($"{spots[Step - 1].title} 끝. 다음: {spots[Step].title}", true);
    }

    void SetFree() { player.enabled = false; Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }

    void ClearProps()
    {
        if (props != null) Destroy(props.gameObject);
        props = new GameObject("GameProps").transform;
        rackViews.Clear(); ghost = null; beacon = null; held = null; preview = null; hoverRack = -1;
    }

    // ───────────── 1 검수 ─────────────

    public GameRound.Lot CurrentLot => Round.Lots[Mathf.Min(Index, Round.Lots.Length - 1)];

    void ShowLot()
    {
        ClearProps();
        Vector3 at = spots[0].work;
        // 10 cm 눈금판 (60 × 60 cm)
        for (int k = 0; k <= 6; k++)
        {
            float o = Units.CmToM(-30f + k * 10f);
            Cube(at + new Vector3(o, 0.004f, 0f), new Vector3(0.004f, 0.002f, 0.6f), lineMaterial);
            Cube(at + new Vector3(0f, 0.004f, o), new Vector3(0.6f, 0.002f, 0.004f), lineMaterial);
        }
        var l = CurrentLot;
        Vector3 size = Units.CmToM(BoxGeometry.SizeCm(l.True, 0));
        // 눈금에 왼쪽 앞 모서리를 맞춰 놓는다 (칸을 세기 쉽게)
        Box(at + new Vector3(-0.3f, 0.006f, -0.3f) + size / 2f, size, l.Item.fragile);
    }

    /// <summary>remeasure = 다시 측정 (시간이 들고 장부가 실제 치수로 바뀜), 아니면 예측을 그대로 통과</summary>
    public void Inspect(bool remeasure)
    {
        if (Now != Phase.Inspect) return;
        var l = CurrentLot;
        bool wrong = l.IsWrong;
        l.Inspected = true;
        if (remeasure) { l.Remeasured = true; l.Recorded = l.True; Stats.Remeasured++; Stats.Seconds += GameScoring.RemeasureSeconds; }
        if (remeasure == wrong) Stats.InspectRight++;
        else if (wrong) Stats.InspectMissed++;
        // 통과시킨 오류는 바로 알려 주지 않는다 (진열 · 포장에서 드러남)
        if (remeasure) Say(wrong ? $"잡아냈어요! 실제 {Dims(l.True)} cm" : $"예측이 맞았어요. 시간 {GameScoring.RemeasureSeconds:0}초를 썼습니다", wrong);
        else Say("통과. 예측 치수를 장부에 적었습니다", true);
        if (++Index >= Round.Lots.Length) FinishStation(); else ShowLot();
    }

    // ───────────── 2 진열 ─────────────

    void ShowRacks()
    {
        ClearProps();
        for (int k = 0; k < Round.Racks.Length; k++)
        {
            var t = Instantiate(rackPrefab, props).transform;
            t.position = spots[1].work + new Vector3((k - 1) * 1.35f, 0f, 0f);
            rackViews.Add(t);
            for (int lv = 1; lv <= GameRound.Spec.Levels; lv++)
            {
                // 이미 차 있는 물건: 찬 폭만큼 상자로
                float used = Round.Racks[k].UsedWidth[lv - 1], h = GameRound.Spec.LevelHeightCm(lv) * 0.55f;
                int n = Mathf.Max(1, Mathf.RoundToInt(used / 22f));
                for (int c = 0; c < n; c++)
                    RackBox(k, lv, new Vector3((c + 0.5f) * used / n, h / 2f, 20f), new Vector3(used / n - 1.5f, h, 36f), fillerMaterial);
            }
        }
        ghost = Cube(Vector3.zero, Vector3.one, ghostOk);
        ghost.gameObject.SetActive(false);
    }

    Transform RackBox(int rack, int level, Vector3 faceCm, Vector3 sizeCm, Material m) =>
        Cube(rackViews[rack].position + Units.CmToM(GameRound.Spec.FaceToRackCm(level, 0, faceCm)), Units.CmToM(sizeCm), m);

    Bounds LevelBounds(int rack, int level)
    {
        Vector3 s = GameRound.Spec.LevelInnerCm(level);
        return new Bounds(rackViews[rack].position + Units.CmToM(GameRound.Spec.FaceToRackCm(level, 0, s / 2f)), Units.CmToM(s));
    }

    void HoverRack(Ray ray, bool onUi)
    {
        hoverRack = -1;
        float best = float.MaxValue;
        if (!onUi)
            for (int k = 0; k < rackViews.Count; k++)
                for (int lv = 1; lv <= GameRound.Spec.Levels; lv++)
                    if (LevelBounds(k, lv).IntersectRay(ray, out float d) && d < best) { best = d; hoverRack = k; hoverLevel = lv; }
        ghost.gameObject.SetActive(hoverRack >= 0);
        if (hoverRack < 0) return;
        var b = LevelBounds(hoverRack, hoverLevel);
        ghost.position = b.center; ghost.localScale = b.size;
    }

    public bool SlotAt(int rack, int level)
    {
        if (Now != Phase.Slot) return false;
        var l = CurrentLot;
        if (!GameRound.CanSlot(l, Round.Racks[rack], level, out string why))
        {
            Stats.SlotFails++; Stats.Seconds += GameScoring.FailSeconds;
            // 실물이 안 들어가면 그 자리에서 다시 잰다 (같은 이유로 계속 막히지 않게)
            if (why.StartsWith("장부")) l.Recorded = l.True;
            Say("적치 실패: " + why, false);
            return false;
        }
        // 실제 치수로 놓는다
        var need = GameRound.Need(l, level);
        Vector3 s = GameRound.TrueSize(l);
        float x0 = Round.Racks[rack].UsedWidth[level - 1];
        float px = Mathf.Max(need.WidthCm / need.Cols, s.x), pz = Mathf.Min(SlottingRules.PitchZ(l.AsRecorded()), GameRound.Spec.InnerDepthCm / need.Rows);
        for (int k = 0; k < l.Qty; k++)
        {
            int per = need.Cols * need.Rows, w = k % per;
            RackBox(rack, level, new Vector3(x0 + (w % need.Cols + 0.5f) * px, (k / per + 0.5f) * s.y, (w / need.Cols + 0.5f) * pz), s, itemMaterial);
        }
        GameRound.Occupy(l, Round.Racks[rack], level);
        l.Slotted = true;
        bool good = GameScoring.GoodRack(l.Item.grade, rack);
        if (good) Stats.SlotGood++;
        Say(good ? $"좋아요. {l.Item.grade}등급에 맞는 자리입니다" : $"놓았습니다. {l.Item.grade}등급에는 다른 선반이 더 알맞아요", good);
        if (++Index >= Round.Lots.Length) FinishStation();
        return true;
    }

    /// <summary>자리를 못 찾을 때: 동료에게 맡김 (적치 실패 1건). 플레이어 배치 때문에 자리가 없어져도 판이 막히지 않는다</summary>
    public void SkipLot()
    {
        if (Now != Phase.Slot) return;
        Stats.SlotFails++; CurrentLot.Slotted = true;
        Say("동료에게 맡겼습니다 (적치 실패 1건)", false);
        if (++Index >= Round.Lots.Length) FinishStation();
    }

    // ───────────── 3 포장 ─────────────

    public GameRound.Order CurrentOrder => Round.Orders[Mathf.Min(Index, Round.Orders.Length - 1)];

    void ShowOrder()
    {
        ClearProps();
        float x = -0.32f;
        foreach (var l in CurrentOrder.Lots)
        {
            Vector3 s = Units.CmToM(BoxGeometry.SizeCm(l.True, 0));
            Box(spots[2].work + new Vector3(x, s.y / 2f, 0f), s, l.Item.fragile);
            x += 0.64f;
        }
    }

    public bool PackIn(int option)
    {
        if (Now != Phase.Pack) return false;
        var o = CurrentOrder;
        var b = o.Options[option];
        var dims = o.TrueDims;
        if (!PackingRules.Fits(dims, b.box_size_cm))
        {
            Stats.PackFails++; Stats.Seconds += GameScoring.FailSeconds;
            Say($"{b.box} 상자에는 안 들어갑니다. 다른 상자를 고르세요", false);
            return false;
        }
        var dto = new PackingDto { order_id = o.Id, parcel = o.Id, items = o.Lots.Select(l => l.Item.item_id).ToArray(), box = b.box,
            box_size_cm = b.box_size_cm, fill_ratio = Metrics.PackFillRatio(dims, b.box_size_cm) };
        Stats.Packed.Add(dto);
        bool over = Metrics.IsOverPacked(dto);
        Say(over ? $"과대포장: 채움률 {dto.fill_ratio:P0} (50 % 미만)" : $"잘 맞아요. 채움률 {dto.fill_ratio:P0}", !over);
        packedParcels.Add(o.Pack(b));
        if (++Index >= Round.Orders.Length) FinishStation(); else ShowOrder();
        return true;
    }
    readonly List<ParcelDto> packedParcels = new();

    // ───────────── 4 적재 ─────────────

    public int ParcelTotal => Round.Orders.Length + Round.Coworker.Length;

    async void BeginLoad()
    {
        Loader = new PlayerPlacementSolver();
        // 도착 순서는 섞어서 (무엇부터 실을지는 플레이어가 고른다)
        var rng = new System.Random(Round.Seed);
        var all = packedParcels.Concat(Round.Coworker).OrderBy(_ => rng.Next()).ToArray();
        packedParcels.Clear();
        var task = Loader.Solve(all, Round.Container);
        Hold(Loader.Waiting[0]);
        var plan = await task;
        if (this == null) return;
        Plan = plan;
        Result = GameScoring.Settle(Stats, plan, ParcelTotal);
        ClearProps();
        for (int k = 0; k < parcelViews.Count; k++)
            if (Result.AtRisk.Contains(plan.placements[k].parcel)) Paint(parcelViews[k], ghostBad);
        Now = Phase.Result;
    }

    public void Hold(ParcelDto p)
    {
        held = p; heldRot = 0; preview = null;
        if (ghost != null) Destroy(ghost.gameObject);
        ghost = null;
        if (p == null) return;
        ghost = Cube(Vector3.zero, Vector3.one, ghostOk);
        ghost.SetParent(container, false);
        ghost.gameObject.SetActive(false);
    }

    /// <summary>마우스 광선이 처음 닿는 롤테이너 바닥 · 상자 위의 점 (롤테이너 좌표 cm)</summary>
    bool AimPoint(Ray world, out Vector3 cm)
    {
        var ray = new Ray(Units.MToCm(container.InverseTransformPoint(world.origin)), container.InverseTransformDirection(world.direction));
        float best = float.MaxValue;
        Vector3 inner = Round.Container.InnerCm;
        if (new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float d)) best = d;
        foreach (var p in Loader.Placed)
        {
            var b = Metrics.ToBox(p);
            if (new Bounds((b.Min + b.Max) / 2f, b.Max - b.Min).IntersectRay(ray, out d) && d < best) best = d;
        }
        cm = best < float.MaxValue ? ray.GetPoint(best) : Vector3.zero;
        return best < float.MaxValue && cm.x > -40f && cm.x < inner.x + 40f && cm.z > -40f && cm.z < inner.z + 40f;
    }

    void AimParcel(Ray ray, bool onUi)
    {
        preview = null;
        if (held == null || ghost == null) return;
        bool on = !onUi && AimPoint(ray, out Vector3 at);
        ghost.gameObject.SetActive(on);
        if (!on) return;
        AimPoint(ray, out at);
        Vector3 s = BoxGeometry.SizeCm(held.dims_cm, heldRot), inner = Round.Container.InnerCm;
        float x = Snap(at.x - s.x / 2f, s.x, inner.x, true), z = Snap(at.z - s.z / 2f, s.z, inner.z, false);
        preview = Loader.Preview(held, x, z, heldRot);
        float y = DropRules.RestHeight(Loader.Placed, x, z, s);
        ghost.localPosition = Units.CmToM(new Vector3(x, y, z) + s / 2f);
        ghost.localScale = Units.CmToM(s) * 1.002f;
        ghost.GetComponent<Renderer>().sharedMaterial = preview != null ? ghostOk : ghostBad;
    }

    /// <summary>1 cm 단위로 맞추고, 벽 · 옆 상자 모서리 5 cm 안이면 딱 붙인다</summary>
    float Snap(float v, float size, float inner, bool xAxis)
    {
        v = Mathf.Clamp(v, 0f, Mathf.Max(0f, inner - size));
        float best = Mathf.Round(v), gap = 5f;
        void Try(float t) { if (t >= 0f && t + size <= inner + Metrics.EpsilonCm && Mathf.Abs(t - v) < gap) { gap = Mathf.Abs(t - v); best = t; } }
        Try(0f); Try(inner - size);
        foreach (var p in Loader.Placed)
        {
            var b = Metrics.ToBox(p);
            float lo = xAxis ? b.Min.x : b.Min.z, hi = xAxis ? b.Max.x : b.Max.z;
            Try(hi); Try(lo - size); Try(lo); Try(hi - size);
        }
        return best;
    }

    public void Rotate() { heldRot = heldRot == 0 ? 90 : 0; }

    public bool PlaceHeld(PlacementDto at)
    {
        if (Now != Phase.Load || held == null) return false;
        if (at == null) { Say("여기에는 못 놓아요 (높이 160 cm를 넘거나 자리가 없음)", false); return false; }
        int risk = Metrics.FindAtRisk(Loader.Placed).Count, crushed = Metrics.FindLoadedFragile(Loader.Placed).Count, heavy = Metrics.FindHeavyOnLight(Loader.Placed).Count;
        var p = held;
        if (!Loader.Place(p, at)) return false;
        Vector3 s = Units.CmToM(BoxGeometry.SizeCm(p.dims_cm, at.rot_deg));
        var v = Parcel(p);
        v.SetParent(container, false);
        v.localScale = s;
        Vector3 to = Units.CmToM(Units.ToVector3(at.pos_cm)) + s / 2f;
        StartCoroutine(DropDown(v, to));
        parcelViews.Add(v);
        if (Metrics.FindLoadedFragile(Loader.Placed).Count > crushed) Say("파손주의 상자가 눌렸어요! 되돌리기(Z)로 고칠 수 있습니다", false);
        else if (Metrics.FindAtRisk(Loader.Placed).Count > risk) Say("받침이 부족해 무너질 것 같아요", false);
        else if (Metrics.FindHeavyOnLight(Loader.Placed).Count > heavy) Say("가벼운 상자 위에 무거운 상자를 올렸어요", false);
        else Say($"{p.parcel} 적재", true);
        Hold(Loader.Waiting.Count > 0 ? Loader.Waiting[0] : null);
        return true;
    }

    IEnumerator DropDown(Transform v, Vector3 to)
    {
        for (float t = 0f; t < 1f; t += Time.deltaTime / 0.35f)
        {
            if (v == null) yield break;
            v.localPosition = Vector3.Lerp(to + Vector3.up * 0.6f, to, t * t);
            yield return null;
        }
        if (v != null) v.localPosition = to;
    }

    public void UndoParcel()
    {
        var p = Loader?.Undo();
        if (p == null) return;
        Destroy(parcelViews[^1].gameObject);
        parcelViews.RemoveAt(parcelViews.Count - 1);
        Hold(p);
    }

    // ───────────── 입력 · 카메라 ─────────────

    void Update()
    {
        if (Now >= Phase.Walk && Now <= Phase.Load) Stats.Seconds += Time.deltaTime;
        var kb = Keyboard.current; var mouse = Mouse.current;
        if (kb == null || mouse == null) return;

        if (Now == Phase.Walk)
        {
            if (kb.eKey.wasPressedThisFrame && DistanceToSpot < 3f || kb.nKey.wasPressedThisFrame) EnterStation();
            return;
        }
        Vector2 m = mouse.position.ReadValue();
        bool ui = OverUi(m), click = mouse.leftButton.wasPressedThisFrame && !ui;
        Ray ray = cam.ScreenPointToRay(m);
        if (!ui && Now != Phase.Slot && Mathf.Abs(mouse.scroll.ReadValue().y) > 0.01f)
            zoom = Mathf.Clamp(zoom * (mouse.scroll.ReadValue().y > 0f ? 0.9f : 1.1f), 0.4f, 1.3f);
        switch (Now)
        {
            case Phase.Inspect:
                if (mouse.leftButton.isPressed && !ui) orbitYaw = Mathf.Clamp(orbitYaw + mouse.delta.ReadValue().x * 0.3f, -75f, 75f);
                break;
            case Phase.Slot:
                HoverRack(ray, ui);
                if (click && hoverRack >= 0) SlotAt(hoverRack, hoverLevel);
                break;
            case Phase.Load:
                if (kb.rKey.wasPressedThisFrame) Rotate();
                if (kb.zKey.wasPressedThisFrame) UndoParcel();
                if (mouse.rightButton.isPressed) orbitYaw = Mathf.Clamp(orbitYaw + mouse.delta.ReadValue().x * 0.3f, -40f, 40f);
                AimParcel(ray, ui);
                if (click && ghost != null && ghost.gameObject.activeSelf) PlaceHeld(preview);
                break;
        }
    }

    void LateUpdate()
    {
        if (Now < Phase.Inspect || spots.Length < 4) return;
        var s = spots[Mathf.Min(Step, 3)];
        // 왼쪽 패널에 가리지 않게: 남은 화면의 가운데로 옮기고, 진열은 선반 세 대가 남은 폭에 들도록 물러난다
        float panel = PanelRight / W;
        float dist = Now == Phase.Slot ? 1.12f * Mathf.Max(1f, 1.7f / ((W - PanelRight) / ViewH)) : zoom;
        Vector3 to = s.camLook + Quaternion.Euler(0f, orbitYaw, 0f) * (s.camPos - s.camLook) * dist;
        Quaternion rot = Quaternion.LookRotation(s.camLook - to);
        float halfWidth = (s.camLook - to).magnitude * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * cam.aspect;
        to -= rot * Vector3.right * (panel * halfWidth);
        camT = Mathf.Min(1f, camT + Time.deltaTime / 0.8f);
        float e = camT * camT * (3f - 2f * camT);
        cam.transform.SetPositionAndRotation(Vector3.Lerp(camFrom, to, e), Quaternion.Slerp(rotFrom, rot, e));
    }

    // ───────────── 물체 만들기 ─────────────

    Transform Cube(Vector3 at, Vector3 size, Material m)
    {
        var t = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
        Destroy(t.GetComponent<Collider>());
        t.SetParent(props, false);
        t.position = at; t.localScale = size;
        t.GetComponent<Renderer>().sharedMaterial = m;
        return t;
    }

    /// <summary>1 m 단위 택배 상자 (중심 원점). 파손주의는 붉게</summary>
    Transform Parcel(ParcelDto p)
    {
        var t = UnitBox(p.fragile);
        t.name = p.parcel;
        return t;
    }

    Transform UnitBox(bool fragile)
    {
        var root = new GameObject("Box").transform;
        var visual = LoadingPlayer.FitToUnitBox(Instantiate(parcelPrefab));
        visual.SetParent(root, false);
        if (fragile) foreach (var r in root.GetComponentsInChildren<Renderer>()) r.material.color = Color.Lerp(r.material.color, Fragile, 0.6f);
        return root;
    }

    void Box(Vector3 at, Vector3 size, bool fragile)
    {
        var t = UnitBox(fragile);
        t.SetParent(props, false);
        t.position = at; t.localScale = size;
    }

    static void Paint(Transform t, Material m) { foreach (var r in t.GetComponentsInChildren<Renderer>()) r.sharedMaterial = m; }

    public static string Dims(float[] d) => $"{d[0]:0.#} × {d[1]:0.#} × {d[2]:0.#}";
}
