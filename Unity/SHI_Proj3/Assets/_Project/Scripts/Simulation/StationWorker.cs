using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 입고·피킹 스테이션 작업자. AGV가 선반을 정차 칸에 세우면 StorageController가 Work()를 부르고, 끝날 때까지 기다렸다가 반납한다.
///   입고: 컨베이어 끝 토트에서 낱개를 꺼내 불 켜진 선반 칸에 넣는다 (넣기 전까지 그 상자는 안 보임)
///   피킹: 불 켜진 칸에서 낱개를 꺼내 주문 토트에 넣는다 (꺼낸 상자는 선반에서 사라짐, 반납되면 데이터대로 다시 그려짐)
/// 어느 칸인지는 진열 결과(ShelfContents)가 그린 상자 중 작업자 쪽 면(A/B)에서 고른다. 사람이 하는 일이라 AI 처리기와 무관하고,
/// 게임 모드에서는 같은 자리를 플레이어 입력이나 상점 장비(피킹 로봇팔)로 바꿔 끼운다.
///
/// 모델 SK_Worker: Body(발 = 원점), ArmL·ArmR(원점 = 어깨, 쉬는 자세 = 아래로 늘어뜨림). ⋮ → Use Model로 붙인다.
/// 팔은 오른팔 하나만 쓴다: 어깨에서 목표점 쪽으로 돌리고, 낱개는 손끝을 따라간다 (IK 없이 방향만).
/// </summary>
public class StationWorker : MonoBehaviour
{
    [SerializeField] StorageController.Station station;
    [Tooltip("CenterGraybox가 만든 컨베이어 끝 토트 이름 (Tote_Inbound / Tote_Picking)")]
    [SerializeField] string toteName = "Tote_Inbound";
    [SerializeField] Material lightMaterial;    // M_StatusGlow (넣을·꺼낼 칸 불빛, put-to-light)

    [Header("작업 속도")]
    // TODO(팀 확정) 한 번에 옮기는 낱개 수와 동작 시간 → 스테이션 처리량 지표에 쓸 값
    [SerializeField] int itemsPerVisit = 2;
    [SerializeField] float turnSpeed = 300f;    // 도/s
    [SerializeField] float reachTime = 0.35f;   // 팔 뻗기
    [SerializeField] float carryTime = 0.6f;    // 들고 돌기
    [SerializeField] float placeTime = 0.2f;    // 손 → 칸 (또는 토트)
    [SerializeField] float emptyFaceTime = 3f;  // 보여 준 면이 비어 있을 때 확인만 하는 시간

    [Header("Model (Use Model이 채운다)")]
    [SerializeField] GameObject model;          // SK_Worker.fbx
    [SerializeField] Transform armR;
    [SerializeField] float armLength = 0.62f;   // 어깨 → 손 가운데

    public bool Busy { get; private set; }
    public string Status { get; private set; } = "대기";
    public int Moved { get; private set; }      // 지금까지 옮긴 낱개 수

    Transform tote;
    float yaw;
    List<Transform> supply;   // 다음 입고 작업에 쓸, 토트에 실제로 들어 있는 물건 (InboundFeeder가 줌)
    string supplyItem;

    // 피킹 주문 (OutboundFlow가 줌): 선반 id → 꺼낼 SKU·개수, 꺼낸 낱개 넘기기, 끝 알림
    class PickRequest { public string ItemId; public int Count; public System.Action<Transform> HandOff; public System.Action Done; }
    readonly Dictionary<string, PickRequest> picks = new();
    Quaternion armRestLocal;
    Vector3 armDownLocal;   // 쉬는 자세에서 팔이 뻗은 방향 (팔 로컬)

    void Awake()
    {
        yaw = transform.eulerAngles.y;
        // 1인칭이 작업자를 뚫고 지나가지 않게 (모델엔 충돌체가 없다). 몸통 크기 캡슐, 루트 = 발
        if (!TryGetComponent(out CapsuleCollider body))
        {
            body = gameObject.AddComponent<CapsuleCollider>();
            body.radius = 0.25f;
            body.height = 1.8f;
            body.center = new Vector3(0f, 0.9f, 0f);
        }
        if (armR != null)
        {
            armRestLocal = armR.localRotation;
            armDownLocal = armR.InverseTransformDirection(Vector3.down).normalized;
        }
    }

    void Start()
    {
        var t = GameObject.Find(toteName);
        if (t != null) tote = t.transform;
    }

    // ───────────── 작업 ─────────────

    /// <summary>
    /// 피킹: shelfId 선반이 오면 그 SKU를 count개 꺼내 주문 토트에 넣고, 넣은 낱개는 지우지 않고 handOff로 넘긴다.
    /// 작업이 끝나면(못 꺼낸 것이 있어도) done
    /// </summary>
    public void Expect(string shelfId, string itemId, int count, System.Action<Transform> handOff, System.Action done)
    {
        picks[shelfId] = new PickRequest { ItemId = itemId, Count = count, HandOff = handOff, Done = done };
    }

    /// <summary>
    /// 다음 입고 작업에서 토트에 든 이 물건들을 그 SKU 칸에 넣게 한다 (InboundFeeder가 AGV를 부르기 전에).
    /// 없으면 예전처럼 선반 상자를 복제해 옮기는 시늉만 한다
    /// </summary>
    public void Supply(List<Transform> items, string itemId)
    {
        supply = items;
        supplyItem = itemId;
    }

    /// <summary>정차 칸의 선반에서 face(0 = A, 1 = B) 면을 상대로 작업한다. StorageController가 끝날 때까지 기다린다</summary>
    public IEnumerator Work(Transform shelf, int face)
    {
        Busy = true;
        bool inbound = station == StorageController.Station.Inbound;
        List<Transform> items = inbound ? supply : null;
        string itemId = inbound ? supplyItem : null;
        PickRequest pick = null;
        if (!inbound && picks.TryGetValue(shelf.name, out pick)) { picks.Remove(shelf.name); itemId = pick.ItemId; }
        supply = null;
        supplyItem = null;
        List<Renderer> boxes = FaceBoxes(shelf, face, itemId);
        if (boxes.Count == 0)
        {
            Status = "빈 면 확인";
            yield return Turn(shelf.position);
            yield return new WaitForSeconds(emptyFaceTime);
            DestroyAll(items);
            pick?.Done?.Invoke();
            Finish();
            yield break;
        }

        List<Renderer> chosen = Choose(boxes, items != null ? items.Count : pick != null ? pick.Count : itemsPerVisit);
        if (inbound) foreach (var b in chosen) b.enabled = false;   // 아직 토트 안에 있는 물건

        for (int i = 0; i < chosen.Count; i++)
        {
            Renderer b = chosen[i];
            // 작업 중에 선반 상자가 다시 그려지면(SKU 표시·진열 갱신) 고른 상자가 사라진다 → 건너뜀
            if (b == null) continue;
            GameObject light = PutLight(shelf, b);
            Vector3 cell = b.bounds.center;
            Vector3 totePoint = TotePoint();
            if (inbound)
            {
                Status = "토트에서 꺼내는 중";
                Transform real = items != null && i < items.Count ? items[i] : null;
                if (real != null) totePoint = real.position;
                yield return Turn(totePoint);
                yield return Reach(totePoint);
                if (b == null) { Destroy(light); continue; }
                GameObject item = real != null ? real.gameObject : Clone(b, Hand());
                Status = "선반 칸에 넣는 중";
                yield return Carry(item, cell);
                Destroy(item);
                if (b != null) b.enabled = true;
            }
            else
            {
                Status = "선반 칸에서 꺼내는 중";
                yield return Turn(cell);
                yield return Reach(cell);
                if (b == null) { Destroy(light); continue; }
                GameObject item = Clone(b, cell);
                b.enabled = false;
                Status = "주문 토트에 넣는 중";
                yield return Carry(item, totePoint);
                if (pick?.HandOff != null) { item.name = $"Picked {pick.ItemId}"; pick.HandOff(item.transform); }
                else Destroy(item);
            }
            Destroy(light);
            Moved++;
            yield return Lower();
        }
        DestroyAll(items);   // 칸이 모자라 못 넣은 것 (진열 결과가 바뀐 경우)
        pick?.Done?.Invoke();
        yield return Turn(shelf.position);   // 다음 선반을 기다리며 정면
        Finish();
    }

    void Finish()
    {
        Status = "대기";
        Busy = false;
    }

    static void DestroyAll(List<Transform> items)
    {
        if (items == null) return;
        foreach (var t in items) if (t != null) Destroy(t.gameObject);
    }

    /// <summary>선반 Contents 밑에서 그 면 상자만 (StorageController가 이름을 "Box_A:SKU" / "Box_B:SKU"로 붙인다). itemId가 있으면 그 SKU만</summary>
    static List<Renderer> FaceBoxes(Transform shelf, int face, string itemId = null)
    {
        var list = new List<Renderer>();
        Transform root = shelf.Find("Contents");
        if (root == null) return list;
        string want = (face == 1 ? "Box_B" : "Box_A") + ":" + (itemId ?? "");
        foreach (Transform c in root)
            if (c.name.StartsWith(want, System.StringComparison.Ordinal) && c.TryGetComponent(out Renderer r) && r.enabled) list.Add(r);
        return list;
    }

    static List<Renderer> Choose(List<Renderer> from, int n)
    {
        var pool = new List<Renderer>(from);
        var pick = new List<Renderer>();
        while (pick.Count < n && pool.Count > 0)
        {
            int i = Random.Range(0, pool.Count);
            pick.Add(pool[i]);
            pool.RemoveAt(i);
        }
        return pick;
    }

    /// <summary>
    /// 칸 불빛: 상자 바로 앞 선반 끝에 초록 막대. 정차 칸에서는 작업자 쪽 면이 항상 작업자를 본다 (B면이면 이미 180° 돌려 놓음).
    /// 선반 자식으로 붙여 같이 움직인다
    /// </summary>
    GameObject PutLight(Transform shelf, Renderer box)
    {
        Bounds b = box.bounds;
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "PutLight";
        go.layer = shelf.gameObject.layer;
        Destroy(go.GetComponent<Collider>());
        if (lightMaterial != null) go.GetComponent<Renderer>().sharedMaterial = lightMaterial;
        float side = transform.position.z < shelf.position.z ? -1f : 1f;   // 작업자 쪽 (상온 −z, 냉동 창구 +z)
        float frontZ = shelf.position.z + side * StorageGrid.RackSize.z / 2f;
        go.transform.position = new Vector3(b.center.x, b.min.y + 0.0125f, frontZ + side * 0.015f);
        go.transform.localScale = new Vector3(b.size.x + 0.04f, 0.025f, 0.02f);
        go.transform.SetParent(shelf, true);
        return go;
    }

    static GameObject Clone(Renderer box, Vector3 at)
    {
        var go = Instantiate(box.gameObject, at, box.transform.rotation);
        go.name = "CarriedItem";
        go.transform.localScale = box.transform.lossyScale;
        go.GetComponent<Renderer>().enabled = true;
        return go;
    }

    Vector3 TotePoint() => tote != null
        ? tote.position + Vector3.up * 0.22f
        : transform.position + transform.right * (station == StorageController.Station.Inbound ? -0.9f : 0.9f) + Vector3.up * 1.0f;

    // ───────────── 몸·팔 움직임 ─────────────

    float YawTo(Vector3 target)
    {
        Vector3 d = target - transform.position;
        return d.x * d.x + d.z * d.z < 1e-6f ? yaw : Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
    }

    void TurnStep(float goal)
    {
        yaw = Mathf.MoveTowardsAngle(yaw, goal, turnSpeed * Time.deltaTime);
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
    }

    IEnumerator Turn(Vector3 target)
    {
        float goal = YawTo(target);
        while (Mathf.Abs(Mathf.DeltaAngle(yaw, goal)) > 0.5f)
        {
            TurnStep(goal);
            yield return null;
        }
    }

    Quaternion ArmRestWorld => armR.parent.rotation * armRestLocal;

    /// <summary>오른팔을 쉬는 자세(k = 0)에서 target을 가리키는 자세(k = 1) 사이로</summary>
    void Aim(Vector3 target, float k)
    {
        if (armR == null) return;
        Quaternion rest = ArmRestWorld;
        Vector3 dir = (target - armR.position).normalized;
        Quaternion aim = Quaternion.FromToRotation(rest * armDownLocal, dir) * rest;
        armR.rotation = Quaternion.Slerp(rest, aim, Mathf.SmoothStep(0f, 1f, k));
    }

    Vector3 Hand() => armR != null
        ? armR.position + armR.TransformDirection(armDownLocal) * armLength
        : transform.position + Vector3.up * 1.0f + transform.forward * 0.4f;

    IEnumerator Reach(Vector3 target)
    {
        for (float t = 0f; t < reachTime; t += Time.deltaTime)
        {
            Aim(target, t / reachTime);
            yield return null;
        }
        Aim(target, 1f);
    }

    /// <summary>들고 dest 쪽으로 돌며 팔을 dest로 뻗고, 마지막에 손에서 dest로 내려놓는다</summary>
    IEnumerator Carry(GameObject item, Vector3 dest)
    {
        float goal = YawTo(dest);
        for (float t = 0f; t < carryTime; t += Time.deltaTime)
        {
            TurnStep(goal);
            Aim(dest, 1f);
            item.transform.position = Hand();
            yield return null;
        }
        Vector3 from = item.transform.position;
        for (float t = 0f; t < placeTime; t += Time.deltaTime)
        {
            item.transform.position = Vector3.Lerp(from, dest, t / placeTime);
            yield return null;
        }
        item.transform.position = dest;
    }

    IEnumerator Lower()
    {
        if (armR == null) yield break;
        Quaternion from = armR.rotation;
        for (float t = 0f; t < reachTime; t += Time.deltaTime)
        {
            armR.rotation = Quaternion.Slerp(from, ArmRestWorld, Mathf.SmoothStep(0f, 1f, t / reachTime));
            yield return null;
        }
        armR.localRotation = armRestLocal;
    }

    // ───────────── 모델 붙이기 (컴포넌트 ⋮ → Use Model) ─────────────

    [ContextMenu("Use Model")]
    public void UseModel()
    {
        if (model == null) { Debug.LogWarning("[StationWorker] model(SK_Worker)을 넣어 주세요"); return; }
        Transform old = transform.Find("Model");
        if (old != null) DestroyImmediate(old.gameObject);
        var inst = Instantiate(model, transform, false);
        inst.name = "Model";
        armR = FindDeep(inst.transform, "ArmR");
        if (armR == null) Debug.LogWarning("[StationWorker] 모델에 ArmR이 없음");
    }

    static Transform FindDeep(Transform t, string n)
    {
        if (t.name == n) return t;
        foreach (Transform c in t)
        {
            Transform f = FindDeep(c, n);
            if (f != null) return f;
        }
        return null;
    }
}
