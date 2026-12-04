using System.Collections;
using UnityEngine;

/// <summary>
/// 선반 운반 AGV (Kiva 방식).
/// 선반 밑으로 들어가 리프트를 올려 선반을 띄우고, 직선 이동 + 제자리 회전으로 옮긴 뒤 내려놓는다.
/// 들고 회전할 때는 리프트가 반대로 돌아서 선반 방향은 그대로 유지된다.
///
/// 순환: 대기(포장대 쪽) → 선반A 밑 → 들기 → 로봇셀 B로 운반 → 내리기 → 빠져나와 대기
///       → 다시 B 밑 → 들기 → A로 되돌려 놓기 → 내리기 → 대기 → 반복
///
/// 경로 좌표는 월드 좌표(m), y는 무시(바닥). 기본값은 CLAUDE.md 장면 레이아웃 기준.
/// </summary>
public class AgvShelfCarrier : MonoBehaviour
{
    [Header("References")]
    [SerializeField] Transform lift;    // SM_AGV_Lift: pivot = 리프트 윗면 중심
    [SerializeField] Transform shelf;   // SM_ShelfPod: pivot = 바닥 중심

    [Header("Route (world m, y ignored)")]
    [SerializeField] Vector3 parkA  = new(12.4f, 0f, -11.5f);  // 포장대 쪽 AGV 대기 자리
    [SerializeField] Vector3 shelfA = new(12.4f, 0f,  -9.2f);  // 포장대 뒤 선반 자리
    [SerializeField] Vector3 shelfB = new(21.0f, 0f,  -9.2f);  // 로봇셀 안 선반 자리
    [SerializeField] Vector3 parkB  = new(18.6f, 0f,  -9.2f);  // 로봇셀 펜스 밖 대기 자리

    [Header("Motion")]
    [SerializeField] float moveSpeed = 1.5f;     // m/s (평균)
    [SerializeField] float turnSpeed = 120f;     // 도/s
    [SerializeField] float liftTravel = 0.10f;   // 리프트 상승 높이 m
    [SerializeField] float liftTime = 1.0f;      // 올리기/내리기 시간 s
    [SerializeField] float dwellTime = 3.0f;     // 내려놓은 뒤 대기 s (로봇팔/작업자 집품 시간)

    [Header("Shelf geometry")]
    // 선반 바닥판 아랫면 높이 (SM_ShelfPod: 다리 0.35 m - 판 두께 절반 0.006)
    // 리프트 윗면이 이 높이를 넘는 만큼 선반이 뜬다
    [SerializeField] float shelfUndersideY = 0.344f;

    public string Status { get; private set; } = "Idle";

    float liftRestLocalY;   // 시작 시 리프트 높이 (보통 0.30)
    bool carrying;          // 선반을 들고 있는 중 (수평 위치를 따라감)
    Quaternion shelfYaw;    // 들고 있는 동안 고정할 선반 방향

    void Start()
    {
        liftRestLocalY = lift.localPosition.y;
        StartCoroutine(Run());
    }

    IEnumerator Run()
    {
        while (true)
        {
            // 1) A의 선반을 들어 B(로봇셀)로
            Status = "To shelf A";       yield return DriveTo(shelfA);
            Status = "Lifting";          yield return Lift(true);
            Status = "Carrying to B";    yield return DriveTo(shelfB);
            Status = "Lowering";         yield return Lift(false);
            Status = "Backing out";      yield return ReverseTo(parkB);
            Status = "Waiting (robot cell)"; yield return new WaitForSeconds(dwellTime);

            // 2) B의 선반을 다시 A로 되돌려 놓기
            Status = "To shelf B";       yield return DriveTo(shelfB);
            Status = "Lifting";          yield return Lift(true);
            Status = "Returning to A";   yield return DriveTo(shelfA);
            Status = "Lowering";         yield return Lift(false);
            Status = "Backing out";      yield return ReverseTo(parkA);
            Status = "Waiting (packing)"; yield return new WaitForSeconds(dwellTime);
        }
    }

    // ───────────── 이동: 회전 → 직진 ─────────────

    /// 목표를 바라보도록 돈 다음 앞으로 직진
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
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            transform.rotation = Quaternion.Slerp(start, goal, EaseInOut(t / duration));
            yield return null;
        }
        transform.rotation = goal;
    }

    IEnumerator Translate(Vector3 target)
    {
        Vector3 start = transform.position;
        target.y = start.y;
        float dist = Vector3.Distance(start, target);
        // ease in-out의 평균 속도가 moveSpeed가 되도록 시간 계산
        float duration = Mathf.Max(0.2f, dist / moveSpeed);
        for (float t = 0f; t < duration; t += Time.deltaTime)
        {
            transform.position = Vector3.Lerp(start, target, EaseInOut(t / duration));
            yield return null;
        }
        transform.position = target;
    }

    // ───────────── 리프트 ─────────────

    IEnumerator Lift(bool up)
    {
        if (up)
        {
            carrying = true;
            shelfYaw = shelf.rotation;   // 지금 선반 방향을 기억 → 회전해도 유지
        }

        float from = lift.localPosition.y;
        float to = liftRestLocalY + (up ? liftTravel : 0f);
        for (float t = 0f; t < liftTime; t += Time.deltaTime)
        {
            SetLiftY(Mathf.Lerp(from, to, EaseInOut(t / liftTime)));
            yield return null;
        }
        SetLiftY(to);

        if (!up) carrying = false;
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
        if (!carrying) return;

        // 높이: 리프트 윗면이 선반 아랫면보다 올라간 만큼만 뜬다 (닿기 전에는 0)
        float raise = Mathf.Max(0f, lift.position.y - shelfUndersideY);
        Vector3 p = transform.position;
        shelf.position = new Vector3(p.x, raise, p.z);

        // 방향: 선반은 그대로, 리프트(턴테이블)가 차체 회전을 상쇄
        shelf.rotation = shelfYaw;
        lift.rotation = shelfYaw;
    }

    // ───────────── 도우미 ─────────────

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

    static float EaseInOut(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * (3f - 2f * x);   // smoothstep
    }

    // Scene 뷰에 경로 표시
    void OnDrawGizmos()
    {
        Gizmos.color = new Color(1f, 0.77f, 0f);   // 안전 노랑
        Gizmos.DrawLine(parkA, shelfA);
        Gizmos.DrawLine(shelfA, shelfB);
        Gizmos.DrawLine(parkB, shelfB);
        foreach (var p in new[] { shelfA, shelfB })
            Gizmos.DrawWireCube(p + Vector3.up * 0.01f, new Vector3(0.9f, 0.02f, 0.9f));
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(parkA, 0.2f);
        Gizmos.DrawWireSphere(parkB, 0.2f);
    }
}
