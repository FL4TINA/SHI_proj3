using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 출고 흐름: 주문 → 피킹 스테이션(작업자가 주문 토트에 담음) → 롤러 컨베이어 → 포장대(주문 상자로 바뀜)
///   → 출고 컨베이어 → 출고 확인 아치(실측) → 로봇팔 픽업 지점 → 로봇팔이 적재 계획 자리에.
///
/// 주문 순서는 적재 계획(LoadingPlayer.Plan, RC-10)의 order 순서를 따른다. 계획의 parcel = 포장 JSON의 order_id
///   → 로봇팔(ArmBoxPlacer)이 다음에 놓을 상자가 벨트 끝에 올 때까지 기다리므로, 같은 순서로 만들어야 막히지 않는다.
///   계획을 다 쌓으면 LoadingPlayer가 처음부터 다시 하고, 이쪽도 첫 주문부터 다시 돈다.
/// 피킹: 주문 물품마다 그 SKU가 든 선반(진열 결과)을 피킹 스테이션으로 부르고 작업자에게 꺼낼 SKU·개수를 알려 준다 (StationWorker.Expect).
///   한 주문이 다 담기면 토트가 떠나고 다음 주문을 바로 시작한다 (포장·출고와 겹쳐 진행).
/// 포장: 정해진 시간 뒤 토트·낱개가 사라지고 포장 JSON box_size_cm 크기 크라프트 상자가 출고 컨베이어 시작에 놓인다 (눕혀서, 긴 변이 진행 방향).
/// 켜져 있는 동안 StorageController.PickingFed = true → 움직임 모드는 피킹 스테이션에 무작위 일을 주지 않는다.
///
/// 냉동 택배 (2026-12-09): 계획의 parcel은 택배 ID (상온 = 주문 ID, 보냉 = 주문 ID + "-F", 포장 JSON zone = "cold").
///   보냉 택배는 냉동 컨트롤러가 F- 선반을 전실 창구로 부르고 → 창구 토트 → 보냉 포장대(흰 보냉 상자) → 냉동 컨베이어
///   → 출고 컨베이어 x 15.5에 옆으로 합류 (출고 확인 아치 x 18보다 위쪽). 상온·보냉 두 줄은 따로 움직이고,
///   출고 컨베이어에 올라가는 순서만 계획 순서(mergeTurn)를 지킨다 → 로봇팔이 계획대로 받는다.
/// </summary>
public class OutboundFlow : MonoBehaviour, IParcelFeed
{
    [SerializeField] StorageController storage;
    [SerializeField] StationWorker worker;          // 피킹 스테이션 작업자
    [SerializeField] LoadingPlayer loading;         // RC-10 계획 (parcel = 주문 id)
    [SerializeField] Material parcelMaterial;       // M_Kraft
    [SerializeField] Material fragileMaterial;      // M_ItemRed (파손주의 주문 상자)
    [Header("냉동 (없으면 보냉 택배를 건너뜀)")]
    [SerializeField] StorageController coldStorage; // zone = cold
    [SerializeField] StationWorker coldWorker;      // 냉동 피킹 창구 작업자
    [SerializeField] Material coldParcelMaterial;   // 보냉 상자 (흰 EPS)

    [Header("흐름")]
    // TODO(팀 확정) 컨베이어 속도·포장 시간 → 출고 처리량 지표
    [SerializeField] float rollerSpeed = 0.6f;      // 피킹 → 포장 m/s
    [SerializeField] float beltSpeed = 0.8f;        // 포장 → 로봇팔 m/s
    [SerializeField] float packSeconds = 4f;        // 토트 하나 포장 시간
    [SerializeField] int callLimit = 4;             // 동시에 부르는 선반 수, 주문 전체 합 (정차 칸 + 대기 칸 + 오는 중)
    [Tooltip("동시에 피킹하는 주문 수. 앞 주문의 마지막 선반이 멀리서 오는 동안 다음 주문 선반을 미리 부른다. 토트는 계획 순서대로만 떠난다")]
    [SerializeField] int ordersAhead = 3;

    public int Picked { get; private set; }         // 주문 토트에 담긴 낱개
    public int Packed { get; private set; }         // 포장된 주문
    public int Checked { get; private set; }        // 출고 확인 아치 통과 상자
    public string Status { get; private set; } = "대기";
    public string CurrentOrder { get; private set; }
    public event Action<PackingDto> PackedOrder;

    /// <summary>피킹 한 줄 (상온 / 냉동): 컨트롤러·작업자·스테이션 토트와 그 줄 안의 순번</summary>
    class Side
    {
        public StorageController Storage;
        public StationWorker Worker;
        public Transform Tote;
        public bool Cold;
        public int InFlight;     // 불러서 아직 작업이 안 끝난 선반 수 (이 줄 주문 합)
        public int Seq;          // 이 줄에 들어온 주문 순번
        public int DepartTurn;   // 다음에 토트가 떠날 차례 (이 줄 순서)
        public int AtStation;    // 스테이션 토트 자리에 놓인 낱개 수 (놓을 자리 계산)
    }

    /// <summary>컨베이어 위 택배 표: 포장 줄 + 계획 전체 순번 (출고 컨베이어 합류 순서)</summary>
    class Parcel
    {
        public PackingDto Order;
        public int Seq;
    }

    readonly Dictionary<string, PackingDto> orders = new();   // 택배 ID → 포장 줄
    ConveyorLine roller, belt, coldBelt;
    CargoLift liftOut;
    float checkS, mergeS;
    Mesh cube;
    bool packing, coldPacking;
    int picking;           // 피킹 중인 택배 수 (두 줄 합)
    int mergeTurn;         // 다음에 출고 컨베이어에 올라갈 계획 순번
    Side ambientSide, coldSide;

    async void Start()
    {
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube = tmp.GetComponent<MeshFilter>().sharedMesh;
        Destroy(tmp);

        roller = new ConveyorLine(CenterLayout.PickingConveyor, rollerSpeed, 0.1f);
        roller.StopAt = roller.Length;
        // 피킹 토트는 롤러 시작에 놓여 있다 (CenterGraybox.ToteAt atEnd: false) → 그 자리에서 출발
        belt = new ConveyorLine(CenterLayout.OutboundConveyor, beltSpeed, 0.2f);
        belt.StopAt = belt.Length;
        checkS = belt.Project(CenterLayout.Stages[4].Position);   // 5 출고 확인 부스
        var t = GameObject.Find("Tote_Picking");
        ambientSide = new Side { Storage = storage, Worker = worker, Tote = t != null ? t.transform : null };
        if (storage != null) storage.PickingFed = true;
        if (coldStorage != null)
        {
            var ct = GameObject.Find("Tote_FreezerPicking");
            coldSide = new Side { Storage = coldStorage, Worker = coldWorker, Tote = ct != null ? ct.transform : null, Cold = true };
            coldStorage.PickingFed = true;
            coldBelt = new ConveyorLine(CenterLayout.ColdConveyor, beltSpeed, 0.2f);
            coldBelt.StopAt = coldBelt.Length;
            coldBelt.BeltY = CenterLayout.FloorY + CenterLayout.BeltTopY;   // 2층
            liftOut = new CargoLift("Lift_ColdOut", CenterLayout.ColdLiftOut, startAtTop: true);
            mergeS = belt.Project(CenterLayout.ColdConveyor[CenterLayout.ColdConveyor.Length - 1]);
        }

        try
        {
            PackingDto[] list = await new MockDataSource().GetPacking();
            if (this == null) return;
            foreach (var p in list) if (p?.order_id != null) orders[p.ParcelId] = p;
        }
        catch (Exception e) { Debug.LogException(e); }
        StartCoroutine(Run());
    }

    void OnDisable()
    {
        if (storage != null) storage.PickingFed = false;
        if (coldStorage != null) coldStorage.PickingFed = false;
    }

    void Update()
    {
        roller.Prune();
        belt.Prune();
        roller.Step(Time.deltaTime);
        belt.Step(Time.deltaTime, OnBeltMove);
        if (!packing && roller.FrontArrived && roller.FrontTag is Parcel order)
            StartCoroutine(Pack(roller.TakeFront(), order));
        if (coldBelt != null)
        {
            coldBelt.Prune();
            coldBelt.Step(Time.deltaTime);
            // 2층 냉동 컨베이어 끝 → 출고 리프트로 1층 → 출고 컨베이어 시작으로 합류: 계획 순서 차례이고 그 자리 뒤가 비었을 때
            if (coldBelt.FrontArrived && !liftOut.Busy && coldBelt.FrontTag is Parcel cp)
            {
                Vector3 size = ParcelSize(cp.Order);
                float at = Mathf.Max(mergeS, size.z / 2f);
                StartCoroutine(liftOut.Carry(coldBelt.TakeFront(), false,
                    () => cp.Seq == mergeTurn && belt.CanInsert(at, size.z / 2f),
                    it => { belt.Insert(it, size, at, cp); mergeTurn++; }));
            }
        }
    }

    // ───────────── 주문 → 피킹 ─────────────

    IEnumerator Run()
    {
        while (loading == null || loading.Plan == null || storage == null || storage.Contents == null
               || (coldStorage != null && coldStorage.Contents == null)) yield return null;
        var plan = new List<PlacementDto>(loading.Plan.placements);
        plan.Sort((a, b) => a.order.CompareTo(b.order));
        int seq = 0;
        while (true)
        {
            foreach (var p in plan)
            {
                if (!orders.TryGetValue(p.parcel, out PackingDto order))
                {
                    Debug.LogWarning($"[Outbound] 포장 JSON에 택배 {p.parcel}이 없음 (적재 계획 parcel = 포장 JSON parcel)");
                    continue;
                }
                Side side = order.IsCold ? coldSide : ambientSide;
                if (side == null || side.Storage == null || side.Storage.Contents == null)
                {
                    Debug.LogWarning($"[Outbound] {p.parcel}: {(order.IsCold ? "냉동" : "상온")} 컨트롤러가 없어 건너뜀");
                    continue;
                }
                while (picking >= ordersAhead) yield return null;
                StartCoroutine(PickOrder(side, new Parcel { Order = order, Seq = seq++ }, side.Seq++));
            }
        }
    }

    IEnumerator PickOrder(Side side, Parcel parcel, int sideSeq)
    {
        picking++;
        PackingDto order = parcel.Order;
        string pid = order.ParcelId;
        CurrentOrder = pid;
        ShelfContents c = side.Storage.Contents;

        // 물품 줄 → (SKU, 개수). 같은 SKU는 한 선반에서 한 번에. 선반은 부를 때 고른다 (그 SKU가 든 선반 중 지금 제자리에 있고 가까운 것)
        var lines = new List<(string item, int count)>();
        var counts = new Dictionary<string, int>();
        foreach (var id in order.items) counts[id] = counts.TryGetValue(id, out int n) ? n + 1 : 1;
        foreach (var kv in counts)
        {
            if (c.SlotsOf(kv.Key).Count == 0) { Debug.LogWarning($"[Outbound] {pid}: {kv.Key}가 든 선반이 없음"); continue; }
            lines.Add((kv.Key, kv.Value));
        }

        var tote = new List<Transform>();
        var called = new bool[lines.Count];
        int pending = lines.Count;
        while (pending > 0)
        {
            // 아직 안 부른 줄 중 선반이 지금 비어 있는 것부터 (한 줄 선반이 다른 일 중이어도 나머지는 먼저 부른다). 프레임마다 하나
            if (side.InFlight < callLimit)
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    if (called[i]) continue;
                    var (item, count) = lines[i];
                    int slot = BestSlot(side.Storage, c, item);
                    if (slot < 0) continue;
                    side.Worker.Expect(side.Storage.Grid.SlotId(slot), item, count,
                        picked => { Picked++; PutInTote(side, picked, side.AtStation++); tote.Add(picked); },
                        () => { pending--; side.InFlight--; });
                    if (side.Storage.Call(slot, StorageController.Station.Picking, c.FaceOf(slot, item)))
                    {
                        called[i] = true;
                        side.InFlight++;
                    }
                    break;
                }
            }
            int done = lines.Count - pending;
            Status = $"{pid} 피킹 중 ({done}/{lines.Count})";
            yield return null;
        }

        // 토트 출발은 계획 순서대로 (로봇팔이 그 순서로 기다림). 뒤 주문이 먼저 다 담겨도 앞 주문이 떠날 때까지 기다린다
        Status = $"{pid} 출발 순서 대기";
        while (side.DepartTurn != sideSeq) yield return null;
        picking--;
        // 스테이션 토트를 복제해 이 주문 낱개만 담아 롤러에 올린다 (스테이션 토트는 다음 주문용으로 남음)
        Transform moving = MakeMovingTote(side, pid);
        side.AtStation = Mathf.Max(0, side.AtStation - tote.Count);
        foreach (var item in tote) if (item != null) item.SetParent(moving, true);
        if (side.Cold)
        {
            // 전실: 롤러 없이 창구 토트 → 보냉 포장대로 들어 옮긴다 (보냉 포장은 한 번에 하나)
            side.DepartTurn++;
            Status = $"{pid} 보냉 포장대로";
            while (coldPacking) yield return null;
            coldPacking = true;
            Vector3 from = moving.position, to = CenterLayout.ColdPackDesk + Vector3.up * (CenterLayout.FloorY + 0.9f);
            for (float t = 0f; t < 1f; t += Time.deltaTime)
            {
                if (moving != null) moving.position = Vector3.Lerp(from, to, t) + Vector3.up * Mathf.Sin(t * Mathf.PI) * 0.2f;
                yield return null;
            }
            StartCoroutine(PackCold(moving, parcel));
            yield break;
        }
        while (!roller.CanAdd(0.3f)) yield return null;
        roller.Add(moving, new Vector3(0.4f, 0f, 0.6f), parcel);   // 토트 pivot = 바닥 → 높이 0
        side.DepartTurn++;
        Status = $"{pid} 포장대로";
    }

    /// <summary>SKU가 든 선반 중 지금 제자리에 있고 스테이션에 가장 가까운 것. 다 다른 일 중이면 -1 (다음 프레임에 다시)</summary>
    static int BestSlot(StorageController st, ShelfContents c, string itemId)
    {
        int best = -1;
        float bestD = float.MaxValue;
        foreach (int slot in c.SlotsOf(itemId))
        {
            if (st.StateOf(slot) != StorageController.ShelfState.Parked) continue;
            float d = st.Grid.DistanceToStop(slot, st.Grid.StopOf(false));
            if (d < bestD) { bestD = d; best = slot; }
        }
        return best;
    }

    static void PutInTote(Side side, Transform item, int index)
    {
        Transform stationTote = side.Tote;
        if (item == null || stationTote == null) return;
        Vector3 dir = stationTote.forward;
        item.position = stationTote.position + dir * ((index % 3) - 1) * 0.15f + Vector3.up * (0.05f + item.lossyScale.y / 2f + (index / 3) * 0.12f);
    }

    Transform MakeMovingTote(Side side, string pid)
    {
        Transform stationTote = side.Tote;
        GameObject go = stationTote != null
            ? Instantiate(stationTote.gameObject, stationTote.position, stationTote.rotation, transform)
            : new GameObject();
        go.name = $"OrderTote {pid}";
        foreach (var col in go.GetComponentsInChildren<Collider>()) Destroy(col);
        return go.transform;
    }

    // ───────────── 포장 → 출고 컨베이어 ─────────────

    IEnumerator Pack(Transform tote, Parcel parcel)
    {
        packing = true;
        PackingDto order = parcel.Order;
        Status = $"{order.ParcelId} 포장 중 ({order.box})";
        yield return new WaitForSeconds(packSeconds);
        if (tote != null) Destroy(tote.gameObject);

        Vector3 size = ParcelSize(order);
        // 출고 컨베이어 시작에 올리는 것도 계획 순서대로 (앞 순번 보냉 택배가 합류하기 전에 끼어들지 않게)
        while (mergeTurn != parcel.Seq || !belt.CanAdd(size.z / 2f)) yield return null;
        var mat = IsFragile(order) && fragileMaterial != null ? fragileMaterial : parcelMaterial;
        belt.Add(MakeParcel(order, size, mat), size, parcel);
        mergeTurn++;
        Packed++;
        PackedOrder?.Invoke(order);
        packing = false;
    }

    /// <summary>보냉 포장: 포장대에서 토트 → 흰 보냉 상자, 냉동 컨베이어 시작에 올린다 (합류는 Update에서 계획 순서대로)</summary>
    IEnumerator PackCold(Transform tote, Parcel parcel)
    {
        PackingDto order = parcel.Order;
        Status = $"{order.ParcelId} 보냉 포장 중 ({order.box})";
        yield return new WaitForSeconds(packSeconds);
        if (tote != null) Destroy(tote.gameObject);
        Vector3 size = ParcelSize(order);
        while (!coldBelt.CanAdd(size.z / 2f)) yield return null;
        coldBelt.Add(MakeParcel(order, size, coldParcelMaterial != null ? coldParcelMaterial : parcelMaterial), size, parcel);
        Packed++;
        PackedOrder?.Invoke(order);
        coldPacking = false;
    }

    Transform MakeParcel(PackingDto order, Vector3 size, Material mat)
    {
        var go = new GameObject(order.ParcelId);
        go.transform.SetParent(transform, false);
        go.transform.localScale = size;
        go.AddComponent<MeshFilter>().sharedMesh = cube;
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        return go.transform;
    }

    /// <summary>벨트 위 크기 (폭, 높이, 진행 방향 길이) m: box_size_cm를 [긴, 중간, 짧은] 순으로 보고 눕혀서 긴 변이 진행 방향</summary>
    static Vector3 ParcelSize(PackingDto order)
    {
        var d = new List<float>(order.box_size_cm ?? new float[] { 30, 20, 15 });
        d.Sort((a, b) => b.CompareTo(a));
        return Units.CmToM(new Vector3(d[1], d[2], d[0]));
    }

    bool IsFragile(PackingDto order)
    {
        if (order.IsCold) return false;   // 보냉 상자는 파손주의로 보지 않는다 (MockOrderGenerator와 같음)
        ShelfContents c = storage != null ? storage.Contents : null;
        if (c == null) return false;
        foreach (var id in order.items) { var it = c.Item(id); if (it != null && it.fragile) return true; }
        return false;
    }

    void OnBeltMove(Transform parcel, float from, float to)
    {
        if (from < checkS && to >= checkS) Checked++;   // 출고 확인 부스: 실측 (dims_cm = 이 값)
    }

    // ───────────── 로봇팔에 넘기기 ─────────────

    public bool TryTake(string parcelId, out Transform arrived)
    {
        arrived = null;
        if (!belt.FrontArrived || !(belt.FrontTag is Parcel o) || o.Order.ParcelId != parcelId) return false;
        arrived = belt.TakeFront();
        return arrived != null;
    }
}
