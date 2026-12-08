using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// 상자 하나를 롤테이너 목표 자리까지 옮기는 방법. LoadingPlayer가 상자를 만들고 지표를 세며, 움직임만 이것에 맡긴다.
/// 없으면 LoadingPlayer가 예전처럼 공중에서 내려놓는다 (P5).
/// </summary>
public interface IBoxPlacer
{
    /// <param name="box">container(롤테이너 내부 원점)의 자식으로 만든 상자. 크기·회전은 이미 맞춰 둠</param>
    /// <param name="targetLocal">놓을 자리 (container 로컬, 상자 중심, m)</param>
    /// <param name="sizeM">상자 크기 (container 축 기준, m)</param>
    /// <param name="travelCenterLocalY">롤테이너 벽을 넘을 때 상자 중심 높이 (container 로컬, m)</param>
    /// <param name="timeScale">0이면 일시정지, 2면 두 배속</param>
    IEnumerator Place(Transform box, Vector3 targetLocal, Vector3 sizeM, float travelCenterLocalY, Func<float> timeScale);
}

/// <summary>
/// 컨베이어를 타고 실제로 온 상자를 넘겨주는 쪽 (P10 출고 흐름 OutboundFlow).
/// 상자가 픽업 지점에 와 있으면 벨트에서 빼서 넘기고 true
/// </summary>
public interface IParcelFeed
{
    bool TryTake(string parcelId, out Transform arrived);
}

/// <summary>
/// P10 4단계: 출고 컨베이어 끝에서 로봇팔이 상자를 집어 롤테이너 적재 계획 자리에 놓는다.
///
/// 상자 하나:
///   1) 컨베이어 위에서 픽업 지점까지 밀려 온다 (그동안 팔은 픽업 지점 위로)
///   2) 툴 끝이 상자 윗면까지 수직 하강 → 흡착 → 벽 넘는 높이까지 수직 상승
///   3) 목표 바로 위까지 수평 이동 → 수직 하강 (옆 상자를 긁지 않게, P5 DropPath와 같은 경로) → 놓기 → 상승
/// 들고 있는 동안 상자는 툴 끝 바로 아래에 매달리고, 방향은 롤테이너 축에 맞춘 채 둔다 (손목 회전축이 돌려 준다고 봄).
/// 놓을 때 상자 위치는 계획 좌표 그대로 맞춘다 → 겹침·적재율 계산은 P5와 같다.
/// </summary>
public class ArmBoxPlacer : MonoBehaviour, IBoxPlacer
{
    [SerializeField] RobotArm arm;
    [Tooltip("컨베이어 끝 픽업 지점 (월드, 바닥 높이 y는 무시하고 beltTopY를 씀). 기본 = CenterLayout.RobotPickup")]
    [SerializeField] Vector3 pickup = CenterLayout.RobotPickup;
    [SerializeField] float beltTopY = CenterLayout.BeltTopY;
    [Tooltip("상자가 컨베이어를 타고 오는 방향 (월드)")]
    [SerializeField] Vector3 feedDirection = Vector3.right;
    [SerializeField] float feedLength = 1.8f;      // 이만큼 앞에서 나타나 밀려 온다 (m)
    [SerializeField] float beltSpeed = 0.9f;       // m/s
    [SerializeField] float hoverAbove = 0.25f;     // 집기·놓기 전 상자 위 대기 높이 (m)
    [SerializeField] float gripDwell = 0.25f;      // 흡착·해제에 걸리는 시간 (s)
    [Tooltip("IParcelFeed (OutboundFlow). 있으면 상자를 지어내지 않고, 출고 컨베이어로 실제로 온 그 주문 상자가 픽업 지점에 닿을 때까지 기다린다")]
    [SerializeField] MonoBehaviour parcelFeed;

    Transform carried;
    float carriedHalfHeight;
    Func<float> scale = () => 1f;

    public bool Busy { get; private set; }

    IEnumerator Wait(Func<bool> until)
    {
        while (!until()) yield return null;
    }

    IEnumerator WaitSeconds(float seconds)
    {
        for (float t = 0f; t < seconds; t += Time.deltaTime * scale()) yield return null;
    }

    public IEnumerator Place(Transform box, Vector3 targetLocal, Vector3 sizeM, float travelCenterLocalY, Func<float> timeScale)
    {
        Busy = true;
        scale = timeScale ?? (() => 1f);
        carried = null;
        Transform container = box.parent;
        float half = sizeM.y * 0.5f;

        // 월드 좌표의 주요 점 (상자 중심 기준)
        Vector3 feed = feedDirection.normalized;
        Vector3 pickCenter = new(pickup.x - feed.x * sizeM.x * 0.5f, beltTopY + half, pickup.z - feed.z * sizeM.x * 0.5f);   // 상자 앞면이 컨베이어 끝에 닿게
        Vector3 startCenter = pickCenter - feed * feedLength;
        Vector3 targetCenter = container.TransformPoint(targetLocal);
        float travelY = container.TransformPoint(new Vector3(0f, travelCenterLocalY, 0f)).y;
        Vector3 up = Vector3.up;

        // 1) 컨베이어 → 픽업. 팔은 동시에 픽업 지점 위로
        arm.MoveThrough(
            new Vector3(arm.TipWorld.x, Mathf.Max(arm.TipWorld.y, travelY + half), arm.TipWorld.z),
            pickCenter + up * (half + hoverAbove));
        if (parcelFeed is IParcelFeed f)
        {
            // 출고 흐름: 계획의 그 주문 상자가 벨트 끝에 올 때까지 숨겨 두고, 오면 벨트 상자를 이 상자로 바꿔 끼운다 (크기 같음)
            box.gameObject.SetActive(false);
            Transform arrived = null;
            yield return Wait(() => f.TryTake(box.name, out arrived));
            if (arrived != null)
            {
                pickCenter = arrived.position;
                Destroy(arrived.gameObject);
            }
            box.position = pickCenter;
            box.gameObject.SetActive(true);
        }
        else
        {
            box.position = startCenter;
            yield return MoveWorld(box, pickCenter, beltSpeed);
        }
        yield return Wait(() => arm.Settled);
        arm.MoveThrough(pickCenter + up * (half + hoverAbove));   // 실제 상자 자리 위로 (벨트 상자 위치가 조금 다를 수 있음)
        yield return Wait(() => arm.Settled);

        // 2) 내려가 집고 올라간다
        arm.MoveThrough(pickCenter + up * half);
        yield return Wait(() => arm.Settled);
        yield return WaitSeconds(gripDwell);
        carried = box;
        carriedHalfHeight = half;
        Vector3 liftTop = new(pickCenter.x, travelY + half, pickCenter.z);
        Vector3 overTarget = new(targetCenter.x, travelY + half, targetCenter.z);

        // 3) 벽 넘는 높이 → 목표 위 → 수직 하강
        arm.MoveThrough(liftTop, overTarget, targetCenter + up * half);
        yield return Wait(() => arm.Settled);

        // 4) 놓기: 계획 좌표에 정확히 맞추고 툴을 뺀다
        carried = null;
        box.localPosition = targetLocal;
        yield return WaitSeconds(gripDwell);
        arm.MoveThrough(new Vector3(targetCenter.x, travelY + half, targetCenter.z));
        yield return Wait(() => !arm.IsMoving);
        Busy = false;
    }

    /// <summary>상자가 컨베이어 위를 미끄러져 간다 (팔과 동시에 움직이므로 팔은 Update에서 따로 감)</summary>
    IEnumerator MoveWorld(Transform t, Vector3 target, float speed)
    {
        while (t != null && (t.position - target).sqrMagnitude > 1e-8f)
        {
            t.position = Vector3.MoveTowards(t.position, target, speed * Time.deltaTime * scale());
            yield return null;
        }
    }

    void Update()
    {
        if (arm != null) arm.SpeedScale = scale();
    }

    // 팔이 Update에서 움직인 뒤에 상자를 툴 끝에 붙인다
    void LateUpdate()
    {
        if (carried == null || arm == null) return;
        carried.position = arm.TipWorld - Vector3.up * carriedHalfHeight;
    }
}
