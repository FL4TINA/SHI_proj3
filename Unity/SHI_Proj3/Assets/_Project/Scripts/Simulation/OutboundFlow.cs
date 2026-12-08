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
/// </summary>
public class OutboundFlow : MonoBehaviour, IParcelFeed
{
    [SerializeField] StorageController storage;
    [SerializeField] StationWorker worker;          // 피킹 스테이션 작업자
    [SerializeField] LoadingPlayer loading;         // RC-10 계획 (parcel = 주문 id)
    [SerializeField] Material parcelMaterial;       // M_Kraft
    [SerializeField] Material fragileMaterial;      // M_ItemRed (파손주의 주문 상자)

    [Header("흐름")]
    // TODO(팀 확정) 컨베이어 속도·포장 시간 → 출고 처리량 지표
    [SerializeField] float rollerSpeed = 0.6f;      // 피킹 → 포장 m/s
    [SerializeField] float beltSpeed = 0.8f;        // 포장 → 로봇팔 m/s
    [SerializeField] float packSeconds = 4f;        // 토트 하나 포장 시간
    [SerializeField] int maxCalls = 2;              // 한 주문에서 동시에 부르는 선반 수 (스테이션 앞 줄)

    public int Picked { get; private set; }         // 주문 토트에 담긴 낱개
    public int Packed { get; private set; }         // 포장된 주문
    public int Checked { get; private set; }        // 출고 확인 아치 통과 상자
    public string Status { get; private set; } = "대기";
    public string CurrentOrder { get; private set; }
    public event Action<PackingDto> PackedOrder;

    readonly Dictionary<string, PackingDto> orders = new();
    ConveyorLine roller, belt;
    float checkS;
    Transform stationTote;
    Mesh cube;
    bool packing;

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
        if (t != null) stationTote = t.transform;
        if (storage != null) storage.PickingFed = true;

        try
        {
            PackingDto[] list = await new MockDataSource().GetPacking();
            if (this == null) return;
            foreach (var p in list) if (p?.order_id != null) orders[p.order_id] = p;
        }
        catch (Exception e) { Debug.LogException(e); }
        StartCoroutine(Run());
    }

    void OnDisable()
    {
        if (storage != null) storage.PickingFed = false;
    }

    void Update()
    {
        roller.Prune();
        belt.Prune();
        roller.Step(Time.deltaTime);
        belt.Step(Time.deltaTime, OnBeltMove);
        if (!packing && roller.FrontArrived && roller.FrontTag is PackingDto order)
            StartCoroutine(Pack(roller.TakeFront(), order));
    }

    // ───────────── 주문 → 피킹 ─────────────

    IEnumerator Run()
    {
        while (loading == null || loading.Plan == null || storage == null || storage.Contents == null) yield return null;
        var plan = new List<PlacementDto>(loading.Plan.placements);
        plan.Sort((a, b) => a.order.CompareTo(b.order));
        while (true)
        {
            foreach (var p in plan)
            {
                if (!orders.TryGetValue(p.parcel, out PackingDto order))
                {
                    Debug.LogWarning($"[Outbound] 포장 JSON에 주문 {p.parcel}이 없음 (적재 계획 parcel = order_id여야 함)");
                    continue;
                }
                yield return PickOrder(order);
            }
        }
    }

    IEnumerator PickOrder(PackingDto order)
    {
        CurrentOrder = order.order_id;
        ShelfContents c = storage.Contents;

        // 물품 줄 → (선반, SKU, 개수). 같은 SKU는 한 선반에서 한 번에
        var lines = new List<(int slot, string item, int count)>();
        var counts = new Dictionary<string, int>();
        foreach (var id in order.items) counts[id] = counts.TryGetValue(id, out int n) ? n + 1 : 1;
        foreach (var kv in counts)
        {
            int slot = BestSlot(c, kv.Key);
            if (slot < 0) { Debug.LogWarning($"[Outbound] {order.order_id}: {kv.Key}가 든 선반이 없음"); continue; }
            lines.Add((slot, kv.Key, kv.Value));
        }

        var tote = new List<Transform>();
        int pending = lines.Count, next = 0, inFlight = 0;
        while (pending > 0)
        {
            // 줄 앞에서부터 선반을 부른다 (동시에 maxCalls개까지)
            if (next < lines.Count && inFlight < maxCalls)
            {
                var (slot, item, count) = lines[next];
                Status = $"{order.order_id}: {StorageGrid.SlotId(slot)} 호출 대기";
                if (storage.StateOf(slot) == StorageController.ShelfState.Parked)
                {
                    worker.Expect(StorageGrid.SlotId(slot), item, count,
                        picked => { Picked++; PutInTote(picked, tote.Count); tote.Add(picked); },
                        () => { pending--; inFlight--; });
                    if (storage.Call(slot, StorageController.Station.Picking, c.FaceOf(slot, item)))
                    {
                        next++;
                        inFlight++;
                        Status = $"{order.order_id} 피킹 중 ({lines.Count - pending}/{lines.Count})";
                    }
                }
            }
            yield return null;
        }

        // 토트 출발: 스테이션 토트를 복제해 낱개를 담아 롤러에 올린다 (스테이션 토트는 다음 주문용으로 남음)
        Transform moving = MakeMovingTote(order);
        foreach (var item in tote) if (item != null) item.SetParent(moving, true);
        while (!roller.CanAdd(0.3f)) yield return null;
        roller.Add(moving, new Vector3(0.4f, 0f, 0.6f), order);   // 토트 pivot = 바닥 → 높이 0
        Status = $"{order.order_id} 포장대로";
    }

    /// <summary>SKU가 든 선반 중 제자리에 있고 스테이션에 가까운 것</summary>
    int BestSlot(ShelfContents c, string itemId)
    {
        int best = -1;
        float bestD = float.MaxValue;
        foreach (int slot in c.SlotsOf(itemId))
        {
            float d = StorageGrid.DistanceToStop(slot, CenterLayout.PickingStop);
            if (storage.StateOf(slot) != StorageController.ShelfState.Parked) d += 1000f;   // 다른 일 중이면 뒤로
            if (d < bestD) { bestD = d; best = slot; }
        }
        return best;
    }

    void PutInTote(Transform item, int index)
    {
        if (item == null || stationTote == null) return;
        Vector3 dir = stationTote.forward;
        item.position = stationTote.position + dir * ((index % 3) - 1) * 0.15f + Vector3.up * (0.05f + item.lossyScale.y / 2f + (index / 3) * 0.12f);
    }

    Transform MakeMovingTote(PackingDto order)
    {
        GameObject go = stationTote != null
            ? Instantiate(stationTote.gameObject, stationTote.position, stationTote.rotation, transform)
            : new GameObject();
        go.name = $"OrderTote {order.order_id}";
        foreach (var col in go.GetComponentsInChildren<Collider>()) Destroy(col);
        return go.transform;
    }

    // ───────────── 포장 → 출고 컨베이어 ─────────────

    IEnumerator Pack(Transform tote, PackingDto order)
    {
        packing = true;
        Status = $"{order.order_id} 포장 중 ({order.box})";
        yield return new WaitForSeconds(packSeconds);
        if (tote != null) Destroy(tote.gameObject);

        Vector3 size = ParcelSize(order);
        while (!belt.CanAdd(size.z / 2f)) yield return null;
        var go = new GameObject(order.order_id);
        go.transform.SetParent(transform, false);
        go.transform.localScale = size;
        go.AddComponent<MeshFilter>().sharedMesh = cube;
        go.AddComponent<MeshRenderer>().sharedMaterial = IsFragile(order) && fragileMaterial != null ? fragileMaterial : parcelMaterial;
        belt.Add(go.transform, size, order);
        Packed++;
        PackedOrder?.Invoke(order);
        packing = false;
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
        if (!belt.FrontArrived || !(belt.FrontTag is PackingDto o) || o.order_id != parcelId) return false;
        arrived = belt.TakeFront();
        return arrived != null;
    }
}
