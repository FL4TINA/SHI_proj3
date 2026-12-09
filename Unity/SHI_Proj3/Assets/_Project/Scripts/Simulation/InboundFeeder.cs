using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 입고 흐름: 도크 트럭 → 입고 컨베이어 → 검수 아치 → 입고 스테이션 토트 → AGV가 그 SKU 선반을 불러옴 → 작업자가 칸에 넣음.
///
/// 입고 한 건(Delivery) = 한 SKU 낱개 몇 개 + 넣을 선반·면. 진열 결과(ShelfContents)에서 고른다
///   (진열 엔진이 정한 자리로 들어가는 것. 선반에는 이미 그려져 있고, 작업자가 넣기 전까지 그 상자는 숨겨진다).
/// 낱개는 물품 JSON 치수(cm) 그대로 크라프트 상자로 벨트를 탄다 (눕혀서, 긴 변이 진행 방향).
/// 검수 아치를 지날 때 물품 JSON을 읽은 것으로 보고 Inspected 이벤트를 낸다. 확신도 0.6 미만이면 빨간 상자로 바뀐다 (예외 처리 대상).
/// 토트에는 한 번에 한 건만: 앞 건이 선반에 다 들어갈 때까지 다음 건은 벨트 끝에서 줄을 선다.
/// 켜져 있는 동안 StorageController.InboundFed = true → 움직임 모드는 입고 스테이션에 무작위 일을 주지 않는다.
///
/// 층마다 하나 (2026-12-09 냉동 전용 2층): 1층 = 상온 컨트롤러 + 1층 입고 컨베이어, 2층 = 냉동 컨트롤러 + 2층 입고 컨베이어
///   (경로는 1층과 같은 x, z에 높이만 floorY). 냉동품은 2층 도크로 들어오므로 1층을 지나지 않는다.
/// </summary>
public class InboundFeeder : MonoBehaviour
{
    [SerializeField] StorageController storage;
    [SerializeField] StationWorker worker;          // 입고 스테이션 작업자
    [SerializeField] Material itemMaterial;         // M_Kraft
    [SerializeField] Material flaggedMaterial;      // M_ItemRed (확신도 낮음)
    [Header("층")]
    [Tooltip("이 입고 줄의 바닥 높이 m (1층 0, 냉동 층 CenterLayout.FloorY). 컨베이어 경로는 1층 것을 이만큼 올려 쓴다")]
    [SerializeField] float floorY;
    [SerializeField] string toteName = "Tote_Inbound";   // 컨베이어 끝 토트 (그레이박스 이름)

    [Header("흐름")]
    // TODO(팀 확정) 벨트 속도·투입 간격·한 건 낱개 수 → 입고 처리량 지표
    [SerializeField] float beltSpeed = 0.8f;        // m/s
    [SerializeField] float gap = 0.25f;             // 낱개 사이 간격 m
    [SerializeField] float spawnInterval = 1.2f;    // 같은 건 낱개 투입 간격 s
    [SerializeField] int perDelivery = 2;
    [SerializeField] int onBelt = 2;                // 벨트·토트에 동시에 있을 수 있는 건 수
    [SerializeField] int seed = 11;

    class Delivery
    {
        public int Slot, Face;
        public string ItemId;
        public ItemDto Item;
        public int Count;
        public readonly List<Transform> Items = new();
        public int InTote;
        public bool Called;
        public StorageController Storage;
    }

    public int Inspected { get; private set; }       // 검수 아치 통과 낱개
    public int Flagged { get; private set; }         // 그중 확신도 0.6 미만
    public int Stored { get; private set; }          // 선반 칸에 들어간 낱개
    public string Status { get; private set; } = "대기";
    public event Action<ItemDto> InspectedItem;

    ConveyorLine line;
    float archS;
    Transform tote;
    readonly List<Delivery> active = new();          // 벨트 위 또는 토트 안
    Delivery inTote;
    readonly Dictionary<Transform, Delivery> owner = new();
    System.Random rng;
    Mesh cube;

    void Start()
    {
        rng = new System.Random(seed);
        var path = new Vector3[CenterLayout.InboundConveyor.Length];
        for (int k = 0; k < path.Length; k++) path[k] = CenterLayout.InboundConveyor[k] + Vector3.up * floorY;
        line = new ConveyorLine(path, beltSpeed, gap) { BeltY = floorY + CenterLayout.BeltTopY };
        line.StopAt = line.Length - 0.65f;                         // 컨베이어 끝 토트 뒤 벽 (CenterGraybox.ToteAt: 끝에서 0.35 m + 토트 반 길이 0.3)
        archS = line.Project(CenterLayout.Stages[0].Position);
        var t = GameObject.Find(toteName);
        if (t != null) tote = t.transform;
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube = tmp.GetComponent<MeshFilter>().sharedMesh;
        Destroy(tmp);
        if (storage != null) storage.InboundFed = true;
        StartCoroutine(Spawner());
    }

    void OnDisable()
    {
        if (storage != null) storage.InboundFed = false;
    }

    void Update()
    {
        line.Prune();
        line.Step(Time.deltaTime, OnMove);

        // 맨 앞 낱개가 벨트 끝에 닿았고 토트가 그 건 차지면 토트로
        if (line.FrontArrived && line.FrontTag is Delivery d && (inTote == null || inTote == d))
        {
            inTote = d;
            Transform item = line.TakeFront();
            StartCoroutine(DropIntoTote(item, d.InTote++));
        }

        if (inTote != null)
        {
            Delivery d2 = inTote;
            if (!d2.Called && d2.InTote == d2.Count) CallShelf(d2);
            else if (d2.Called && d2.Items.TrueForAll(i => i == null)) Done(d2);
        }
    }

    // ───────────── 건 만들기 · 벨트에 올리기 ─────────────

    IEnumerator Spawner()
    {
        while (true)
        {
            if (storage == null || storage.Contents == null || active.Count >= onBelt) { yield return null; continue; }
            Delivery d = PickDelivery(storage, storage.Contents);
            if (d == null) { Status = "넣을 자리 없음"; yield return new WaitForSeconds(2f); continue; }
            active.Add(d);
            Status = $"{d.Item.name} {d.Count}개 하차 중";
            for (int k = 0; k < d.Count; k++)
            {
                Vector3 size = ItemSize(d.Item);
                while (!line.CanAdd(size.z / 2f)) yield return null;
                Transform item = MakeItem(d, size);
                d.Items.Add(item);
                owner[item] = d;
                line.Add(item, size, d);
                yield return new WaitForSeconds(spawnInterval);
            }
        }
    }

    /// <summary>진열 결과에서 무작위 한 건: 선반이 제자리에 있고 이미 오는 중인 건이 없는 (선반, 면, SKU)</summary>
    Delivery PickDelivery(StorageController storage, ShelfContents c)
    {
        var slots = new List<int>(c.Slots);
        for (int tries = 0; tries < 30 && slots.Count > 0; tries++)
        {
            int slot = slots[rng.Next(slots.Count)];
            if (storage.StateOf(slot) != StorageController.ShelfState.Parked || active.Exists(a => a.Slot == slot)) continue;
            var boxes = c.BoxesOf(slot);
            if (boxes.Count == 0) continue;
            var b = boxes[rng.Next(boxes.Count)];
            ItemDto item = c.Item(b.ItemId);
            if (item == null || !SlottingRules.HasDims(item)) continue;
            int same = 0;
            foreach (var x in boxes) if (x.ItemId == b.ItemId && x.Face == b.Face) same++;
            return new Delivery { Slot = slot, Face = b.Face, ItemId = b.ItemId, Item = item, Count = Mathf.Min(perDelivery, same), Storage = storage };
        }
        return null;
    }

    /// <summary>벨트 위 크기 (폭, 높이, 진행 방향 길이) m: 눕혀서 긴 변이 진행 방향</summary>
    static Vector3 ItemSize(ItemDto item)
    {
        Vector3 placed = Units.CmToM(SlottingRules.PlacedSize(item));   // (긴 변, 높이, 중간 변)
        return new Vector3(placed.z, placed.y, placed.x);
    }

    Transform MakeItem(Delivery d, Vector3 size)
    {
        var go = new GameObject($"InboundItem {d.ItemId}");
        go.transform.SetParent(transform, false);
        go.layer = gameObject.layer;   // 2층 줄이면 Floor2 레이어 (FloorView가 층째 숨김)
        go.transform.localScale = size;
        go.AddComponent<MeshFilter>().sharedMesh = cube;
        go.AddComponent<MeshRenderer>().sharedMaterial = itemMaterial;
        return go.transform;
    }

    // ───────────── 검수 아치 ─────────────

    void OnMove(Transform item, float from, float to)
    {
        if (owner.TryGetValue(item, out Delivery d) && from < archS && to >= archS) Inspect(item, d);
    }

    void Inspect(Transform item, Delivery d)
    {
        Inspected++;
        if (d.Item.IsLowConfidence)
        {
            Flagged++;
            if (flaggedMaterial != null) item.GetComponent<Renderer>().sharedMaterial = flaggedMaterial;
        }
        InspectedItem?.Invoke(d.Item);
    }

    // ───────────── 토트 · AGV 호출 ─────────────

    IEnumerator DropIntoTote(Transform item, int index)
    {
        if (item == null) yield break;
        Vector3 from = item.position;
        Vector3 dir = tote != null ? tote.forward : Vector3.right;
        Vector3 basePos = tote != null ? tote.position : from;
        // 토트 바닥(벨트 윗면 + 3 cm)에 앞뒤로 나란히
        Vector3 to = basePos + dir * (index % 2 == 0 ? -0.13f : 0.13f) + Vector3.up * (0.03f + item.localScale.y / 2f + (index / 2) * item.localScale.y);
        for (float t = 0f; t < 0.3f; t += Time.deltaTime)
        {
            if (item == null) yield break;
            item.position = Vector3.Lerp(from, to, t / 0.3f) + Vector3.up * Mathf.Sin(t / 0.3f * Mathf.PI) * 0.1f;
            yield return null;
        }
        if (item != null) item.position = to;
    }

    void CallShelf(Delivery d) => CallShelf(d, worker);

    void CallShelf(Delivery d, StationWorker w)
    {
        var st = d.Storage;
        string id = st.Grid.SlotId(d.Slot);
        Status = $"{id} 선반 호출 대기";
        if (st.StateOf(d.Slot) != StorageController.ShelfState.Parked) return;   // 피킹에 불려 가 있으면 돌아올 때까지
        if (w != null) w.Supply(new List<Transform>(d.Items), d.ItemId);
        if (st.Call(d.Slot, StorageController.Station.Inbound, d.Face))
        {
            d.Called = true;
            Status = $"{d.Item.name} → {id} {(d.Face == 1 ? "B" : "A")}면";
        }
    }

    void Done(Delivery d)
    {
        Stored += d.Count;
        active.Remove(d);
        foreach (var t in d.Items) owner.Remove(t);
        inTote = null;
        Status = "대기";
    }
}
