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

    IEnumerator Translate(Vector3 target)
    {
        Vector3 start = transform.position;
        target.y = start.y;
        Vector3 dir = Flat(target - start).normalized;
        float duration = Mathf.Max(0.2f, Vector3.Distance(start, target) / moveSpeed);
        for (float t = 0f; t < duration; )
        {
            if (!SafetyHold(dir)) t += Time.deltaTime;   // 사람이 앞에 있으면 시간을 멈춰 그 자리에 선다
            transform.position = Vector3.Lerp(start, target, EaseInOut(t / duration));
            yield return null;
        }
        transform.position = target;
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
