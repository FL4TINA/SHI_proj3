using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 선반 운반 AGV (Kiva 방식, 지금 모델은 Geek+ P500R 규격).
/// 선반 밑으로 들어가 리프트를 올려 선반을 띄우고, 직선 이동 + 제자리 회전으로 옮긴 뒤 내려놓는다.
/// 들고 회전할 때는 리프트가 반대로 돌아서 선반 방향은 그대로 유지된다.
///
/// 여러 선반을 순서대로 하나씩 처리:
///   선반 i 자리로 → 들기 → 남쪽 통로(laneZ)로 빠져 동쪽으로 → 로봇셀 입구 → 내려놓는 자리
///   → 내리기 → 입구로 후진 → 대기(집품) → 다시 들어 같은 길로 선반 i 자리에 반납 → 통로로 후진 → 다음 선반
///
/// 선반 자리(home)는 Start 때 각 선반의 위치. 좌표는 월드(m), y는 무시(바닥).
/// 기본값은 CLAUDE.md 장면 레이아웃 기준 (포장대 12.4,-7.4 / 로봇셀 펜스 x 19.4~26.2, z -9.8~-3.2).
/// </summary>
public class AgvShelfCarrier : MonoBehaviour
{
    [Header("References")]
    [SerializeField] Transform lift;          // SM_AGV_Lift: pivot = 리프트 윗면 중심
    [SerializeField] Transform[] shelves;     // 운반할 선반들 (순서대로). pivot = 바닥 중심

    [Header("Route (world m)")]
    [SerializeField] float laneZ = -10.8f;                          // 선반 줄 남쪽 이동 통로
    [SerializeField] Vector3 cellEntry = new(18.6f, 0f, -9.2f);     // 로봇셀 펜스 밖 입구 (AGV 대기)
    [SerializeField] Vector3 dropSpot  = new(21.0f, 0f, -9.2f);     // 로봇셀 안 선반 내려놓는 자리

    [Header("Motion")]
    [SerializeField] float moveSpeed = 1.5f;     // m/s (평균)
    [SerializeField] float turnSpeed = 120f;     // 도/s
    [SerializeField] float liftTravel = 0.06f;   // 리프트 상승 높이 m (P500R 60 mm, AgvSpec.LiftTravelCm)
    [SerializeField] float liftTime = 1.0f;      // 올리기/내리기 시간 s
    [SerializeField] float dwellTime = 3.0f;     // 로봇셀에서 대기 s (집품 시간)

    [Header("Fallback")]
    [Tooltip("선반에 CarriableShelf가 없을 때 쓰는 아랫면 높이 (m)")]
    [SerializeField] float defaultUndersideY = 0.30f;

    [Header("Safety")]
    [Tooltip("사람(1인칭 CharacterController)이 AGV·들고 있는 선반 바깥에서 이 거리 안, 가는 쪽에 있으면 멈춘다 (m)")]
    [SerializeField] float stopDistance = 0.8f;

    [Header("Traffic")]
    [Tooltip("다른 AGV(들고 있는 선반 포함)와 띄울 여유 m")]
    [SerializeField] float trafficMargin = 0.08f;
    [Tooltip("앞으로 미리 잡아 두는 거리 m. 이만큼 앞이 비어야 계속 달린다 (긴 직선을 통째로 잡지 않음)")]
    [SerializeField] float lookahead = 2.4f;
    [Tooltip("가속·감속 m/s²")]
    [SerializeField] float accel = 1.2f;
    [Tooltip("이 시간(s) 넘게 한 걸음도 못 가면 교착으로 보고 그냥 지나간다 (마지막 수단, 횟수는 ForcedPasses)")]
    [SerializeField] float deadlockWait = 20f;

    [Header("Mode")]
    [Tooltip("켜면 shelves 목록을 혼자 계속 운반 (P11). 끄면 다른 스크립트가 아래 공개 코루틴으로 시킨다 (P10 StorageController)")]
    [SerializeField] bool autoRun = true;

    public string Status { get; set; } = "Idle";
    public Transform Carried => carried;
    /// <summary>다른 스크립트가 일을 맡겼는지 (StorageController가 켜고 끈다)</summary>
    public bool Busy { get; set; }

    float liftRestLocalY;    // 시작 시 리프트 높이 (보통 0.30)
    Transform carried;       // 지금 들고 있는 선반 (없으면 null)
    float carriedFloorY;     // 들기 시작할 때 선반 바닥 높이
    float carriedUnderside;  // 그 선반의 아랫면 높이 (pivot 기준)
    Quaternion carriedYaw;   // 들고 있는 동안 고정할 선반 방향
    readonly List<Vector3> homes = new();

    CharacterController person;   // 1인칭 플레이어 (없으면 안전 정지 안 함)
    Behaviour walker;             // 그 플레이어의 FirstPersonController. 오빗 보기에선 꺼져 있고 몸만 남아 있으므로 그때는 무시

    // ───────────── 교통 (AGV끼리) ─────────────
    // 레인은 일방통행(LaneNetwork)이라 마주 오는 차는 없다. 남은 건 앞차 따라가기와 교차로 끼어들기:
    // 직선을 달리는 동안 "지금 자리 ~ 앞으로 lookahead m"만 예약하고(지나간 뒤쪽은 바로 풀림),
    // 앞쪽 새 구간이 다른 AGV가 차지한 자리와 겹치면 늘리지 못하고 예약 끝에서 감속해 선다 → 앞차가 비키면 다시 간다.
    // 서 있는 동안은 자기 바닥 사각형만 차지한다. 긴 직선을 통째로 잡지 않으니 교차로에서 기다리는 차가 오래 막히지 않는다.

    static readonly List<AgvShelfCarrier> fleet = new();
    /// <summary>교착을 못 풀어 겹쳐 지나간 횟수 (0이어야 정상)</summary>
    public static int ForcedPasses { get; private set; }

    bool reserving;
    Rect corridor;   // 지금 차지한 구간. x = 월드 x, y = 월드 z

    void OnEnable() { if (!fleet.Contains(this)) fleet.Add(this); }
    void OnDisable() { fleet.Remove(this); reserving = false; }

    /// <summary>바닥 사각형 반 크기 (선반을 들었으면 선반 1.02 m, 아니면 차체 긴 변 0.95 m 기준 정사각형)</summary>
    float HalfSize => Units.CmToM(carried != null ? Mathf.Max(RackSpec.Gtp.OuterWidthCm, RackSpec.Gtp.OuterDepthCm) : AgvSpec.LengthCm) / 2f;

    Rect Occupied => reserving ? corridor : Square(transform.position, HalfSize);

    static Rect Square(Vector3 p, float h) => Rect.MinMaxRect(p.x - h, p.z - h, p.x + h, p.z + h);

    /// <summary>a~b를 차체(또는 선반) 반 크기로 감싼 사각형. 차지한 자리 표시용이라 여유는 안 넣는다 (여유는 잡으려는 쪽 Ahead에서 한 번만)</summary>
    Rect Corridor(Vector3 a, Vector3 b)
    {
        float h = HalfSize;
        return Rect.MinMaxRect(Mathf.Min(a.x, b.x) - h, Mathf.Min(a.z, b.z) - h, Mathf.Max(a.x, b.x) + h, Mathf.Max(a.z, b.z) + h);
    }

    /// <summary>
    /// 앞으로 새로 잡을 띠: 차체 앞면이 along = from → to 사이를 지나며 쓸고 가는 자리 (좌우는 반 크기 + 여유).
    /// 뒤쪽은 안 넣는다 → 바로 뒤에 붙은 차 때문에 출발을 못 하는 일이 없다
    /// </summary>
    Rect Ahead(Vector3 start, Vector3 dir, float from, float to)
    {
        float h = HalfSize + trafficMargin;
        Vector3 a = start + dir * (from + h), b = start + dir * (to + h);
        float side = h, ax = Mathf.Abs(dir.z) * side, az = Mathf.Abs(dir.x) * side;
        return Rect.MinMaxRect(Mathf.Min(a.x, b.x) - ax, Mathf.Min(a.z, b.z) - az, Mathf.Max(a.x, b.x) + ax, Mathf.Max(a.z, b.z) + az);
    }

    static bool Overlaps(Rect a, Rect b) =>
        a.xMin < b.xMax - 1e-3f && b.xMin < a.xMax - 1e-3f && a.yMin < b.yMax - 1e-3f && b.yMin < a.yMax - 1e-3f;

    AgvShelfCarrier BlockerOf(Rect r)
    {
        foreach (var o in fleet)
            if (o != this && o != null && o.isActiveAndEnabled
                && Mathf.Abs(o.transform.position.y - transform.position.y) < 2.5f   // 다른 층(냉동 2층) AGV는 안 막는다
                && Overlaps(r, o.Occupied)) return o;
        return null;
    }

    void Awake()
    {
        // 1인칭이 AGV를 뚫고 지나가지 않게: 차체 크기 충돌 상자 + 움직이는 충돌체용 kinematic Rigidbody
        if (GetComponent<Collider>() == null)
        {
            var box = gameObject.AddComponent<BoxCollider>();
            box.size = Units.CmToM(new Vector3(AgvSpec.WidthCm, AgvSpec.LiftTopCm, AgvSpec.LengthCm));
            box.center = Vector3.up * box.size.y / 2f;
        }
        if (GetComponent<Rigidbody>() == null) gameObject.AddComponent<Rigidbody>().isKinematic = true;
    }

    void Start()
    {
        person = FindFirstObjectByType<CharacterController>();
        if (person != null) walker = person.GetComponent("FirstPersonController") as Behaviour;   // _Practice 스크립트라 이름으로 찾음
        liftRestLocalY = lift.localPosition.y;
        if (shelves != null) foreach (var s in shelves) homes.Add(s != null ? s.position : Vector3.zero);
        if (autoRun) StartCoroutine(Run());
    }

    IEnumerator Run()
    {
        while (true)
        {
            for (int i = 0; i < shelves.Length; i++)
            {
                Transform s = shelves[i];
                if (s == null) continue;
                Vector3 home = homes[i];

                // 1) 선반 자리로: 통로 → 선반 밑
                Status = $"To {s.name}";
                yield return DrivePath(Lane(transform.position.x), Lane(home.x), home);
                Status = "Lifting";        yield return Lift(s, true);

                // 2) 로봇셀로 운반
                Status = $"Carrying {s.name}";
                yield return DrivePath(Lane(home.x), Lane(cellEntry.x), cellEntry, dropSpot);
                Status = "Lowering";       yield return Lift(s, false);
                Status = "Backing out";    yield return ReverseTo(cellEntry);
                Status = "Waiting (robot cell)"; yield return new WaitForSeconds(dwellTime);

                // 3) 다시 들어 제자리에 반납
                Status = $"Picking up {s.name}";
                yield return DriveTo(dropSpot);
                Status = "Lifting";        yield return Lift(s, true);
                Status = $"Returning {s.name}";
                yield return DrivePath(cellEntry, Lane(cellEntry.x), Lane(home.x), home);
                Status = "Lowering";       yield return Lift(s, false);
                Status = "Backing out";    yield return ReverseTo(Lane(home.x));
            }
            if (shelves.Length == 0) yield return null;   // 선반이 없을 때 무한 루프 방지
        }
    }

    Vector3 Lane(float x) => new(x, 0f, laneZ);

    // ───────────── 외부에서 시키는 동작 (autoRun 끔) ─────────────

    /// <summary>점들을 차례로: 바라보도록 돌고 직진</summary>
    public IEnumerator DriveRoute(IEnumerable<Vector3> points)
    {
        foreach (var p in points) yield return DriveTo(p);
    }

    /// <summary>한 점으로 (돌고 직진)</summary>
    public IEnumerator Drive(Vector3 target) => DriveTo(target);

    /// <summary>등을 돌려 후진 (선반 밑에서 빠져나올 때, 들고 나올 때)</summary>
    public IEnumerator Back(Vector3 target) => ReverseTo(target);

    /// <summary>바로 위 선반을 들어 올림 (선반에 CarriableShelf가 있으면 그 밑면 높이 사용)</summary>
    public IEnumerator Pick(Transform shelf) => Lift(shelf, true);

    /// <summary>들고 있는 선반을 내려놓음</summary>
    public IEnumerator Drop() => Lift(carried, false);

    /// <summary>
    /// 차체는 그대로 두고 리프트(턴테이블)만 돌려 들고 있는 선반을 degrees만큼 돌린다.
    /// 양면 선반의 반대 면을 작업자에게 보여 줄 때. 회전은 스테이션에서만 (설정서 규칙 4: 1.2 m 그리드에선 이웃 선반과 부딪힘)
    /// </summary>
    public IEnumerator TurnShelf(float degrees)
    {
        if (carried == null) yield break;
        Quaternion start = carriedYaw, goal = Quaternion.Euler(0f, degrees, 0f) * carriedYaw;
        float duration = Mathf.Abs(degrees) / turnSpeed;
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            carriedYaw = Quaternion.Euler(0f, degrees * EaseInOut(t / duration), 0f) * start;   // 180°도 방향이 정해지게 각도로 보간
            yield return null;
        }
        carriedYaw = goal;
    }

    // ───────────── 이동: 회전 → 직진 ─────────────

    IEnumerator DrivePath(params Vector3[] points)
    {
        foreach (var p in points) yield return DriveTo(p);
    }

    /// 목표를 바라보도록 돈 다음 앞으로 직진 (이미 그 자리면 아무것도 안 함)
    IEnumerator DriveTo(Vector3 target)
    {
        Vector3 dir = Flat(target - transform.position);
        if (dir.sqrMagnitude < 1e-6f) yield break;
        yield return TurnTo(Quaternion.LookRotation(dir));
        yield return Translate(target);
    }

    /// 목표에 등을 돌리도록 돈 다음 후진 (선반 밑에서 빠져나올 때)
    IEnumerator ReverseTo(Vector3 target)
    {
        Vector3 dir = Flat(target - transform.position);
        if (dir.sqrMagnitude < 1e-6f) yield break;
        yield return TurnTo(Quaternion.LookRotation(-dir));
        yield return Translate(target);
    }

    IEnumerator TurnTo(Quaternion goal)
    {
        Quaternion start = transform.rotation;
        float angle = Quaternion.Angle(start, goal);
        if (angle < 0.5f) { transform.rotation = goal; yield break; }

        float duration = angle / turnSpeed;
        for (float t = 0f; t < duration; )
        {
            if (!SafetyHold(Vector3.zero)) t += Time.deltaTime;
            transform.rotation = Quaternion.Slerp(start, goal, EaseInOut(t / duration));
            yield return null;
        }
        transform.rotation = goal;
    }

    /// <summary>
    /// 직진. 앞쪽을 조금씩 예약하며(claim) 그 끝까지만 달린다: 속도 = min(최고 속도, 예약 끝까지 멈출 수 있는 속도).
    /// 새로 늘릴 구간만 검사하므로 이미 붙어 서 있던 차끼리 서로 못 떠나는 일은 없다
    /// </summary>
    IEnumerator Translate(Vector3 target)
    {
        Vector3 start = transform.position;
        target.y = start.y;
        float total = Vector3.Distance(start, target);
        Vector3 dir = total > 1e-5f ? (target - start) / total : Vector3.zero;
        float travelled = 0f, claimed = 0f, speed = 0f, stuck = 0f;
        string before = null;

        reserving = true;
        corridor = Corridor(start, start);
        while (travelled < total - 1e-4f)
        {
            // 1) 예약 늘리기
            float want = Mathf.Min(total, travelled + lookahead);
            if (want > claimed + 1e-4f)
            {
                Rect extension = Ahead(start, dir, claimed, want);
                AgvShelfCarrier blocker = BlockerOf(extension);
                if (blocker == null) claimed = want;
                else if (claimed - travelled < 0.01f)
                {
                    // 한 걸음도 못 가는 중
                    before ??= Status;
                    if (heldStatus == null) Status = $"{blocker.name} 지나가길 대기";
                    stuck += Time.deltaTime;
                    if (stuck > deadlockWait)
                    {
                        ForcedPasses++;
                        Debug.LogWarning($"[AGV] {name}: {blocker.name}에 {deadlockWait:0} s 넘게 막혀 그대로 지나감 (교착) " +
                                         $"me {transform.position}->{target} / {blocker.name} at {blocker.transform.position} ({blocker.Status})");
                        claimed = want;
                        stuck = 0f;
                    }
                }
            }
            if (claimed - travelled > 0.01f)
            {
                stuck = 0f;
                if (before != null) { Status = before; before = null; }
            }

            // 2) 예약 끝에서 설 수 있게 속도 정하기
            float room = claimed - travelled;
            float cap = Mathf.Min(moveSpeed, Mathf.Sqrt(2f * accel * room));
            speed = SafetyHold(dir) ? 0f : Mathf.Min(cap, speed + accel * Time.deltaTime);
            travelled = Mathf.Min(claimed, travelled + Mathf.Max(speed, room < 0.02f ? room : 0f) * Time.deltaTime);
            if (room < 0.02f && claimed >= total - 1e-4f) travelled = total;

            transform.position = start + dir * travelled;
            corridor = Corridor(transform.position, start + dir * claimed);   // 지나간 뒤쪽은 풀어 준다
            yield return null;
        }
        if (before != null) Status = before;
        transform.position = target;
        reserving = false;
    }

    // ───────────── 안전 정지 ─────────────

    string heldStatus;   // 정지 전 상태 문구 (풀리면 되돌림)

    /// <summary>
    /// 사람이 가까우면 true (멈춤). 거리는 AGV(선반을 들었으면 선반) 바닥 사각형 바깥에서 잰다.
    /// moveDir가 있으면 가는 쪽(앞 반쪽)에 있을 때만, 없으면(제자리 회전) 어느 쪽이든.
    /// </summary>
    bool SafetyHold(Vector3 moveDir)
    {
        bool walking = person != null && person.enabled && person.gameObject.activeInHierarchy && (walker == null || walker.enabled);
        bool hold = walking && PersonNear(moveDir);
        if (hold && heldStatus == null) { heldStatus = Status; Status = "사람 감지 · 정지"; }
        else if (!hold && heldStatus != null) { Status = heldStatus; heldStatus = null; }
        return hold;
    }

    bool PersonNear(Vector3 moveDir)
    {
        if (Mathf.Abs(person.transform.position.y - transform.position.y) > 2.5f) return false;   // 다른 층 (냉동 2층 밑을 걷는 사람)
        Vector3 rel = Flat(person.transform.position - transform.position);
        if (moveDir != Vector3.zero && Vector3.Dot(rel, moveDir) <= 0f) return false;   // 뒤쪽은 무시
        // 바닥 사각형(반 크기)과 사람 사이 거리
        Vector3 half = carried != null
            ? Units.CmToM(new Vector3(RackSpec.Gtp.OuterWidthCm, 0f, RackSpec.Gtp.OuterDepthCm)) / 2f
            : Units.CmToM(new Vector3(AgvSpec.WidthCm, 0f, AgvSpec.LengthCm)) / 2f;
        Quaternion yaw = carried != null ? carriedYaw : transform.rotation;
        Vector3 local = Quaternion.Inverse(yaw) * rel;
        float dx = Mathf.Max(0f, Mathf.Abs(local.x) - half.x), dz = Mathf.Max(0f, Mathf.Abs(local.z) - half.z);
        return Mathf.Sqrt(dx * dx + dz * dz) < stopDistance + person.radius;
    }

    // ───────────── 리프트 ─────────────

    IEnumerator Lift(Transform shelf, bool up)
    {
        if (up)
        {
            carried = shelf;
            carriedFloorY = shelf.position.y;
            carriedYaw = shelf.rotation;   // 지금 선반 방향을 기억 → 회전해도 유지
            carriedUnderside = shelf.TryGetComponent(out CarriableShelf info) ? info.UndersideY : defaultUndersideY;
        }

        float from = lift.localPosition.y;
        float to = liftRestLocalY + (up ? liftTravel : 0f);
        for (float t = 0f; t < liftTime; t += Time.deltaTime)
        {
            SetLiftY(Mathf.Lerp(from, to, EaseInOut(t / liftTime)));
            yield return null;
        }
        SetLiftY(to);

        if (!up) carried = null;
    }

    void SetLiftY(float localY)
    {
        Vector3 p = lift.localPosition;
        p.y = localY;
        lift.localPosition = p;
    }

    // 모든 이동이 끝난 뒤 선반을 리프트에 맞춘다 (같은 프레임 안에서 떨림 없음)
    void LateUpdate()
    {
        if (carried == null) return;

        // 높이: 리프트 윗면이 선반 아랫면보다 올라간 만큼만 뜬다 (닿기 전에는 0)
        float contactY = carriedFloorY + carriedUnderside;
        float raise = Mathf.Max(0f, lift.position.y - contactY);
        Vector3 p = transform.position;
        carried.position = new Vector3(p.x, carriedFloorY + raise, p.z);

        // 방향: 선반은 그대로, 리프트(턴테이블)가 차체 회전을 상쇄
        carried.rotation = carriedYaw;
        lift.rotation = carriedYaw;
    }

    // ───────────── 도우미 ─────────────

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    static float EaseInOut(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * (3f - 2f * x);   // smoothstep
    }

    // Scene 뷰에 경로 표시 (선반 자리는 플레이 전엔 현재 위치)
    void OnDrawGizmos()
    {
        Gizmos.color = new Color(1f, 0.77f, 0f);   // 안전 노랑
        Gizmos.DrawLine(cellEntry, dropSpot);
        Gizmos.DrawLine(cellEntry, Lane(cellEntry.x));
        Gizmos.DrawWireCube(dropSpot + Vector3.up * 0.01f, new Vector3(0.9f, 0.02f, 0.9f));
        if (shelves == null) return;
        float minX = cellEntry.x;
        foreach (var s in shelves)
        {
            if (s == null) continue;
            Vector3 h = Application.isPlaying && homes.Count == shelves.Length ? homes[System.Array.IndexOf(shelves, s)] : s.position;
            h.y = 0f;
            Gizmos.DrawLine(h, Lane(h.x));
            Gizmos.DrawWireCube(h + Vector3.up * 0.01f, new Vector3(0.9f, 0.02f, 0.9f));
            minX = Mathf.Min(minX, h.x);
        }
        Gizmos.DrawLine(Lane(minX), Lane(cellEntry.x));
    }
}
