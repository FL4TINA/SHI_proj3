using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// AGV 보관 구역: 선반 360개 그리기 + 선반 선택 + AGV 호출 (P10 2단계).
///
/// 그리기: 제자리에 있는 선반은 GameObject 없이 GPU 인스턴싱으로 한꺼번에 그린다
///   (SM_GtpRack 부품 50여 개 × 선반 360개를 오브젝트로 만들면 렌더러 1만 8천 개 → WebGL이 버거움).
///   AGV가 데려가는 선반만 진짜 GameObject로 만들고, 제자리에 돌아오면 다시 인스턴싱으로 돌린다.
/// 호출: Call(칸, 스테이션) → 쉬는 AGV 중 가장 가까운 것이
///   레인 → 칸 앞 → 칸 밑 → 들기 → 후진 → 앞 레인 → 정차 칸 → (B면이 필요하면 선반만 180° 돌림) → 작업 대기
///   → (다시 돌려 놓음) → 같은 길로 반납 → 내리기 → 후진. 선반 회전은 스테이션에서만 (설정서 규칙 4)
/// 움직임(Ambient): 켜 두면 쉬는 AGV가 무작위 선반을 스테이션으로 나른다 (아티팩트 "움직임" 버튼).
/// 진열 결과(P10 3단계): SetContents로 ShelfContents를 받으면 선반 단 위에 낱개 상자를 등급 색으로 그린다.
///   제자리 선반의 상자는 인스턴싱(등급별 한 번), 들려 다니는 선반은 자식 큐브로. Mark(SKU)는 그 SKU 상자만 노랗게.
/// AGV끼리 충돌 회피는 없다 (레인이 넓고 대수가 적어 겹침은 드묾). TODO 예약 기반 교통 관리
/// </summary>
[ExecuteAlways]
public class StorageController : MonoBehaviour
{
    public enum ShelfState { Parked, Fetching, Carrying, AtStation, Returning }
    public enum Station { Inbound, Picking }

    [SerializeField] GameObject rackPrefab;               // SM_GtpRack (FBX)
    [SerializeField] List<AgvShelfCarrier> agvs = new();
    [SerializeField] float stationDwell = 5f;             // 스테이션 작업 시간 s (작업자가 없을 때)
    [Tooltip("스테이션 작업자: 입고, 피킹 순서. 있으면 정차 시간 대신 작업자가 옮기기를 끝낼 때까지 기다린다")]
    [SerializeField] StationWorker[] workers = new StationWorker[2];
    [SerializeField] bool ambient = true;
    [SerializeField] float ambientInterval = 2.5f;        // 쉬는 AGV에 일을 주는 간격 s
    [SerializeField] int ambientSeed = 7;
    [SerializeField] Material highlightMaterial;          // 선택 선반 테두리 (안전 노랑)
    [Tooltip("진열 상자 색: A, B, C, 등급 없음 순서. 인스턴싱 켠 머티리얼")]
    [SerializeField] Material[] gradeMaterials = new Material[4];
    [SerializeField] Material markMaterial;               // 찾는 SKU 상자 (없으면 highlightMaterial)

    public bool Ambient { get => ambient; set => ambient = value; }
    /// <summary>켜져 있으면 입고 스테이션 일은 InboundFeeder(도크에서 실제로 들어온 물건)만 준다. 움직임 모드는 피킹만</summary>
    public bool InboundFed { get; set; }
    /// <summary>켜져 있으면 피킹 스테이션 일은 OutboundFlow(실제 주문)만 준다</summary>
    public bool PickingFed { get; set; }
    /// <summary>지금 그리는 진열 결과 (없으면 null)</summary>
    public ShelfContents Contents => contents;
    public IReadOnlyList<AgvShelfCarrier> Agvs => agvs;
    public int Selected { get; private set; } = -1;
    public event Action<int> StateChanged;               // 칸 index

    // 인스턴싱용 부품: 메시·머티리얼·랙 pivot 기준 행렬
    struct Part { public Mesh Mesh; public Material Material; public Matrix4x4 Local; }
    readonly List<Part> parts = new();
    Matrix4x4[][] matrices;        // 부품별 행렬 배열 (제자리 선반만)
    int parkedCount;
    bool dirty = true;

    readonly ShelfState[] states = new ShelfState[StorageGrid.SlotCount];
    readonly bool[] away = new bool[StorageGrid.SlotCount];          // 인스턴싱에서 빼고 GameObject로 그리는 칸
    readonly Dictionary<int, Transform> spawned = new();
    readonly bool[] stationBusy = new bool[2];
    readonly int[] stationClaims = new int[2];    // 이 스테이션으로 가는 중이거나 작업 중인 일 수 (대기 줄 포함)
    readonly Dictionary<AgvShelfCarrier, int> jobs = new();
    System.Random rng;
    float nextAmbient;
    Transform highlight;

    // 진열 상자
    ShelfContents contents;
    string marked;
    Mesh cubeMesh;
    readonly List<Matrix4x4>[] boxMatrices = { new(), new(), new(), new(), new() };   // A, B, C, 없음, 표시
    const int MarkIndex = 4;

    // ───────────── 상태 조회 (대시보드용) ─────────────

    public ShelfState StateOf(int slot) => slot >= 0 ? states[slot] : ShelfState.Parked;

    /// <summary>지금 선반 위치 (들려 다니는 중이면 그 위치)</summary>
    public Vector3 ShelfPosition(int slot) =>
        spawned.TryGetValue(slot, out Transform t) && t != null ? t.position : StorageGrid.SlotCenter(slot);

    public static Vector3 StopOf(Station s) => s == Station.Inbound ? CenterLayout.InboundStop : CenterLayout.PickingStop;

    public static string StationName(Station s) => s == Station.Inbound ? "입고 스테이션" : "피킹 스테이션";

    /// <summary>이 칸 선반을 맡은 AGV가 지금 하는 일</summary>
    public string StatusText(int slot)
    {
        foreach (var kv in jobs) if (kv.Value == slot) return kv.Key.Status;
        return states[slot] == ShelfState.Parked ? "보관 위치에 있음" : states[slot].ToString();
    }

    // ───────────── 시작 · 그리기 ─────────────

    void OnEnable()
    {
        BuildParts();
        dirty = true;
        rng = new System.Random(ambientSeed);
    }

    void Start()
    {
        if (!Application.isPlaying) return;
        // 시작 위치(뒤 레인)에 서 있으면 뒷줄 선반 길을 막는다 → 모두 주차 자리로
        foreach (var a in agvs) if (a != null && !a.Busy) StartCoroutine(ParkJob(a));
    }

    Vector3 ParkingOf(AgvShelfCarrier agv)
    {
        int i = agvs.IndexOf(agv);
        return StorageGrid.ParkingSpots[Mathf.Clamp(i, 0, StorageGrid.ParkingSpots.Length - 1)];
    }

    IEnumerator ParkJob(AgvShelfCarrier agv)
    {
        agv.Busy = true;
        yield return Park(agv);
        agv.Busy = false;
    }

    /// <summary>레인 위 지금 자리에서 주차 자리로 (주차 자리는 보관 구역 옆 가로 레인 끝)</summary>
    IEnumerator Park(AgvShelfCarrier agv)
    {
        agv.Status = "주차 자리로";
        yield return agv.DriveRoute(StorageGrid.Route(OnLane(agv.transform.position), ParkingOf(agv)));
        agv.Status = "대기";
    }

    void BuildParts()
    {
        parts.Clear();
        if (rackPrefab == null) return;
        Matrix4x4 rootInv = rackPrefab.transform.worldToLocalMatrix;
        foreach (var mf in rackPrefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mr = mf.GetComponent<MeshRenderer>();
            if (mf.sharedMesh == null || mr == null || mr.sharedMaterial == null) continue;
            parts.Add(new Part { Mesh = mf.sharedMesh, Material = mr.sharedMaterial, Local = rootInv * mf.transform.localToWorldMatrix });
        }
    }

    void RebuildMatrices()
    {
        dirty = false;
        parkedCount = 0;
        var slotMatrices = new List<Matrix4x4>(StorageGrid.SlotCount);
        for (int s = 0; s < StorageGrid.SlotCount; s++)
            if (!away[s]) slotMatrices.Add(Matrix4x4.TRS(StorageGrid.SlotCenter(s), StorageGrid.RackRotation, Vector3.one));
        parkedCount = slotMatrices.Count;

        RebuildBoxMatrices();

        matrices = new Matrix4x4[parts.Count][];
        for (int p = 0; p < parts.Count; p++)
        {
            var arr = new Matrix4x4[parkedCount];
            for (int k = 0; k < parkedCount; k++) arr[k] = slotMatrices[k] * parts[p].Local;
            matrices[p] = arr;
        }
    }

    void Update()
    {
        if (parts.Count == 0) BuildParts();
        if (dirty || matrices == null) RebuildMatrices();

        // 부품마다 한 번씩 (최대 1023개/호출, 420개라 한 번이면 됨)
        for (int p = 0; p < parts.Count; p++)
        {
            if (parkedCount == 0) break;
            var rp = new RenderParams(parts[p].Material) { shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On, receiveShadows = true };
            Graphics.RenderMeshInstanced(rp, parts[p].Mesh, 0, matrices[p], parkedCount);
        }

        RenderBoxes();

        if (!Application.isPlaying) return;
        UpdateHighlight();

        if (ambient && Time.time >= nextAmbient)
        {
            nextAmbient = Time.time + ambientInterval;
            GiveAmbientJob();
        }
    }

    // ───────────── 진열 상자 ─────────────

    /// <summary>진열 결과를 받아 상자를 다시 그린다 (null이면 지움)</summary>
    public void SetContents(ShelfContents c)
    {
        contents = c;
        stocked = null;
        dirty = true;
        foreach (var kv in spawned) if (kv.Value != null) BuildBoxChildren(kv.Key, kv.Value);
    }

    /// <summary>이 SKU 상자만 표시 색으로 (null이면 해제)</summary>
    public void Mark(string itemId)
    {
        if (marked == itemId) return;
        marked = itemId;
        dirty = true;
        foreach (var kv in spawned) if (kv.Value != null) BuildBoxChildren(kv.Key, kv.Value);
    }

    public string Marked => marked;

    int MaterialIndex(in ShelfContents.Box b) =>
        marked != null && b.ItemId == marked ? MarkIndex : b.Grade == "A" ? 0 : b.Grade == "B" ? 1 : b.Grade == "C" ? 2 : 3;

    Material BoxMaterial(int index) =>
        index == MarkIndex ? (markMaterial != null ? markMaterial : highlightMaterial)
        : gradeMaterials != null && index < gradeMaterials.Length ? gradeMaterials[index] : null;

    void RebuildBoxMatrices()
    {
        foreach (var l in boxMatrices) l.Clear();
        if (contents == null) return;
        foreach (int slot in contents.Slots)
        {
            if (away[slot]) continue;
            Matrix4x4 rack = Matrix4x4.TRS(StorageGrid.SlotCenter(slot), StorageGrid.RackRotation, Vector3.one);
            foreach (var b in contents.BoxesOf(slot))
                boxMatrices[MaterialIndex(b)].Add(rack * Matrix4x4.TRS(b.Center, Quaternion.identity, b.Size));
        }
    }

    void RenderBoxes()
    {
        if (contents == null) return;
        if (cubeMesh == null) cubeMesh = CubeMesh();
        for (int m = 0; m < boxMatrices.Length; m++)
        {
            var list = boxMatrices[m];
            Material mat = BoxMaterial(m);
            if (list.Count == 0 || mat == null) continue;
            var rp = new RenderParams(mat) { shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On, receiveShadows = true };
            // 한 번에 최대 1023개
            for (int start = 0; start < list.Count; start += 1023)
                Graphics.RenderMeshInstanced(rp, cubeMesh, 0, list, Mathf.Min(1023, list.Count - start), start);
        }
    }

    static Mesh CubeMesh()
    {
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Mesh mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
        if (Application.isPlaying) Destroy(tmp); else DestroyImmediate(tmp);
        return mesh;
    }

    /// <summary>들려 다니는 선반: 상자를 자식 오브젝트로 (선반과 같이 움직임)</summary>
    void BuildBoxChildren(int slot, Transform rack)
    {
        Transform old = rack.Find("Contents");
        if (old != null) Destroy(old.gameObject);
        if (contents == null) return;
        if (cubeMesh == null) cubeMesh = CubeMesh();

        var root = new GameObject("Contents").transform;
        root.SetParent(rack, false);
        // 프리팹 루트의 스케일·회전과 무관하게 랙 pivot 기준 로컬(m)로 놓는다
        root.localPosition = Vector3.zero;
        root.localRotation = Quaternion.identity;
        root.localScale = new Vector3(1f / rack.lossyScale.x, 1f / rack.lossyScale.y, 1f / rack.lossyScale.z);
        foreach (var b in contents.BoxesOf(slot))
        {
            var go = new GameObject($"{(b.Face == 1 ? "Box_B" : "Box_A")}:{b.ItemId}");   // StationWorker가 면·SKU별로 찾는다
            go.transform.SetParent(root, false);
            go.transform.localPosition = b.Center;
            go.transform.localScale = b.Size;
            go.AddComponent<MeshFilter>().sharedMesh = cubeMesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = BoxMaterial(MaterialIndex(b));
        }
    }

    // ───────────── 선택 ─────────────

    /// <summary>화면 클릭 광선 → 선반 칸. 들려 다니는 선반도 맞힌다</summary>
    public int Pick(Ray ray)
    {
        StorageGrid.Raycast(ray, away, out int best, out float bestDist);
        foreach (var kv in spawned)
        {
            if (kv.Value == null) continue;
            if (StorageGrid.RackBounds(kv.Value.position).IntersectRay(ray, out float d) && d < bestDist) { bestDist = d; best = kv.Key; }
        }
        return best;
    }

    public void Select(int slot) => Selected = slot;

    /// <summary>선택 선반을 노란 테두리 상자(모서리 12개)로 감싼다</summary>
    void UpdateHighlight()
    {
        if (highlight == null) highlight = BuildHighlight();
        highlight.gameObject.SetActive(Selected >= 0);
        if (Selected < 0) return;
        Vector3 p = ShelfPosition(Selected);
        highlight.position = p;
    }

    Transform BuildHighlight()
    {
        var root = new GameObject("ShelfHighlight").transform;
        root.SetParent(transform, false);
        Vector3 size = StorageGrid.RackSize + new Vector3(0.08f, 0.08f, 0.08f);
        const float t = 0.04f;
        // x 방향 4개, y 방향 4개, z 방향 4개
        for (int a = 0; a < 3; a++)
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    var edge = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Destroy(edge.GetComponent<Collider>());
                    edge.name = "Edge";
                    edge.transform.SetParent(root, false);
                    Vector3 half = size / 2f, pos = Vector3.zero, scale = Vector3.one * t;
                    if (a == 0) { pos = new Vector3(0f, sx * half.y, sy * half.z); scale.x = size.x; }
                    if (a == 1) { pos = new Vector3(sx * half.x, 0f, sy * half.z); scale.y = size.y; }
                    if (a == 2) { pos = new Vector3(sx * half.x, sy * half.y, 0f); scale.z = size.z; }
                    edge.transform.localPosition = pos + Vector3.up * half.y;
                    edge.transform.localScale = scale;
                    if (highlightMaterial != null) edge.GetComponent<Renderer>().sharedMaterial = highlightMaterial;
                }
        return root;
    }

    // ───────────── AGV 호출 ─────────────

    /// <summary>
    /// 선반을 스테이션으로 부른다. face: 작업자에게 보여 줄 면 (0 = A, 1 = B, -1 = 자동: 찾는 SKU가 든 면 → B면에만 물품이 있으면 B → A).
    /// 이미 움직이는 선반이거나 쉬는 AGV가 없으면 false
    /// </summary>
    public bool Call(int slot, Station station, int face = -1)
    {
        if (!Application.isPlaying || slot < 0 || states[slot] != ShelfState.Parked) return false;
        AgvShelfCarrier agv = NearestIdle(StorageGrid.AccessPoint(slot));
        if (agv == null) return false;
        if (face < 0) face = AutoFace(slot);
        stationClaims[(int)station]++;
        StartCoroutine(Job(agv, slot, station, face));
        return true;
    }

    int AutoFace(int slot)
    {
        if (contents == null) return 0;
        int f = contents.FaceOf(slot, marked);
        if (f >= 0) return f;
        return contents.OnlyFaceB(slot) ? 1 : 0;
    }

    public int IdleCount()
    {
        int n = 0;
        foreach (var a in agvs) if (a != null && !a.Busy) n++;
        return n;
    }

    AgvShelfCarrier NearestIdle(Vector3 near)
    {
        AgvShelfCarrier best = null;
        float bestSq = float.MaxValue;
        foreach (var a in agvs)
        {
            if (a == null || a.Busy) continue;
            float sq = (a.transform.position - near).sqrMagnitude;
            if (sq < bestSq) { bestSq = sq; best = a; }
        }
        return best;
    }

    /// <summary>
    /// 움직임 모드: 비어 있는 스테이션에만 일을 준다. 스테이션은 한 번에 선반 하나라, 바쁜 스테이션에 또 보내면
    /// AGV가 선반을 든 채 레인에서 줄을 서서 멈춰 있게 된다 (병목). 사용자가 부른 선반(Call)은 그대로 줄을 선다.
    /// 진열 결과가 있으면 물품이 든 선반을 골라 작업자가 실제로 옮기는 장면이 나오게 한다.
    /// </summary>
    void GiveAmbientJob()
    {
        if (IdleCount() == 0) return;
        var free = new List<Station>(2);
        if (stationClaims[(int)Station.Inbound] == 0 && !InboundFed) free.Add(Station.Inbound);
        if (stationClaims[(int)Station.Picking] == 0 && !PickingFed) free.Add(Station.Picking);
        if (free.Count == 0) return;
        Station station = free[rng.Next(free.Count)];

        if (stocked == null && contents != null) stocked = new List<int>(contents.Slots);
        bool useStocked = stocked != null && stocked.Count > 0;
        // 선택한 선반은 사용자가 부를 수 있게 남겨 둔다
        for (int tries = 0; tries < 20; tries++)
        {
            int slot = useStocked ? stocked[rng.Next(stocked.Count)] : rng.Next(StorageGrid.SlotCount);
            if (slot == Selected || states[slot] != ShelfState.Parked) continue;
            Call(slot, station, contents != null && contents.BoxesOf(slot).Count > 0 ? -1 : rng.Next(2));
            return;
        }
    }

    List<int> stocked;   // 물품이 든 선반 (움직임 모드용, SetContents 때 비움)

    void SetState(int slot, ShelfState s)
    {
        states[slot] = s;
        StateChanged?.Invoke(slot);
    }

    IEnumerator Job(AgvShelfCarrier agv, int slot, Station station, int face)
    {
        agv.Busy = true;
        jobs[agv] = slot;
        string id = StorageGrid.SlotId(slot);
        Vector3 access = StorageGrid.AccessPoint(slot);
        Vector3 center = StorageGrid.SlotCenter(slot);
        Vector3 stop = StopOf(station);
        SetState(slot, ShelfState.Fetching);

        // 0) 스테이션이 빌 때까지 주차 자리에서 기다린다 (선반을 든 채 레인에서 줄 서면 다른 AGV 길을 막음)
        while (stationBusy[(int)station]) { agv.Status = $"{StationName(station)} 순서 대기"; yield return null; }
        stationBusy[(int)station] = true;

        // 1) 선반 앞 레인까지 → 선반 밑으로 (AGV는 레인 위 어딘가에 있다)
        agv.Status = $"{id} 가지러 가는 중";
        yield return agv.DriveRoute(StorageGrid.Route(OnLane(agv.transform.position), access));
        yield return agv.Drive(center);

        // 2) 인스턴싱에서 빼고 진짜 선반으로 바꿔 들어 올림
        Transform shelf = Spawn(slot);
        agv.Status = "선반 들어 올리는 중";
        yield return agv.Pick(shelf);
        SetState(slot, ShelfState.Carrying);

        // 3) 후진해서 레인으로 → 앞 레인 → 스테이션 (정차 칸이 비기를 기다림)
        agv.Status = $"{StationName(station)}으로 운반 중";
        yield return agv.Back(access);
        agv.Status = $"{StationName(station)}으로 운반 중";
        var toStop = StorageGrid.RouteToStop(slot, stop);
        yield return agv.DriveRoute(toStop);

        // 작업자는 정차 칸 앞(−z)에 있다. 보관 방향 그대로면 A면이 작업자 쪽 → B면이 필요하면 선반만 돌린다
        if (face == 1) { agv.Status = "B면으로 돌리는 중"; yield return agv.TurnShelf(180f); }
        SetState(slot, ShelfState.AtStation);
        agv.Status = $"{StationName(station)} 작업 중 ({(face == 1 ? "B" : "A")}면)";
        StationWorker worker = workers != null && (int)station < workers.Length ? workers[(int)station] : null;
        if (worker != null && shelf != null) yield return worker.Work(shelf, face);
        else yield return new WaitForSeconds(stationDwell);
        if (face == 1) { agv.Status = "선반 방향 되돌리는 중"; yield return agv.TurnShelf(-180f); }

        // 4) 반납: 정차 칸에서 앞 레인으로 후진 → 칸 앞 레인 → 칸 밑 → 내리기 → 후진
        SetState(slot, ShelfState.Returning);
        agv.Status = $"{id} 제자리로 반납 중";
        Vector3 frontLane = new(stop.x, 0f, StorageGrid.FrontLaneZ);
        yield return agv.Back(frontLane);
        stationBusy[(int)station] = false;
        stationClaims[(int)station]--;
        yield return agv.DriveRoute(StorageGrid.Route(frontLane, access));
        yield return agv.Drive(center);
        agv.Status = "선반 내리는 중";
        yield return agv.Drop();
        Despawn(slot);
        SetState(slot, ShelfState.Parked);
        agv.Status = "레인으로 빠지는 중";
        yield return agv.Back(access);
        yield return Park(agv);

        jobs.Remove(agv);
        agv.Busy = false;
    }

    /// <summary>AGV 위치를 가장 가까운 가로 레인 위로 (시작 위치가 레인에서 조금 벗어나 있어도 경로가 맞게)</summary>
    static Vector3 OnLane(Vector3 p)
    {
        float best = float.MaxValue, z = p.z;
        foreach (float lz in StorageGrid.HorizontalLaneZs())
            if (Mathf.Abs(lz - p.z) < best) { best = Mathf.Abs(lz - p.z); z = lz; }
        return new Vector3(p.x, 0f, z);
    }

    Transform Spawn(int slot)
    {
        if (spawned.TryGetValue(slot, out Transform t) && t != null) return t;
        var go = Instantiate(rackPrefab, StorageGrid.SlotCenter(slot), StorageGrid.RackRotation, transform);
        go.name = StorageGrid.SlotId(slot);
        var spec = RackSpec.Gtp;
        go.AddComponent<CarriableShelf>().Init(Units.CmToM(spec.UndersideCm), new Vector2(Units.CmToM(spec.OuterWidthCm), Units.CmToM(spec.OuterDepthCm)));
        // 들려 다니는 선반도 1인칭이 뚫고 지나가지 않게 (제자리 선반은 CenterGraybox의 블록 벽이 막음)
        var col = go.AddComponent<BoxCollider>();
        col.size = StorageGrid.RackSize;
        col.center = Vector3.up * StorageGrid.RackSize.y / 2f;
        BuildBoxChildren(slot, go.transform);
        spawned[slot] = go.transform;
        away[slot] = true;
        dirty = true;
        return go.transform;
    }

    void Despawn(int slot)
    {
        if (spawned.TryGetValue(slot, out Transform t) && t != null) Destroy(t.gameObject);
        spawned.Remove(slot);
        away[slot] = false;
        dirty = true;
    }
}
