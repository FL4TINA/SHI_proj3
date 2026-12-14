using UnityEngine;

/// <summary>
/// 서쪽 야적장 골리앗 크레인 (2026-12-14 팀 요청): 야적장 양옆 레일을 따라 z로 천천히 오간다.
/// 보여 주기용이라 블록을 실제로 들지는 않는다 (블록은 트랜스포터가 나름). 시뮬레이션 속도(ShipyardSim.Speed)를 따른다
/// </summary>
public class GoliathTravel : MonoBehaviour
{
    [Tooltip("레일 위 이동 범위 (월드 z, 크레인 가운데 기준)")]
    public float zMin, zMax;
    [Tooltip("주행 속도 m/s (시뮬레이션 시간). 실제 골리앗은 분당 20 ~ 30 m 안팎")]
    public float speed = 0.4f;
    [Tooltip("끝에서 멈춰 있는 시간 s (시뮬레이션 시간)")]
    public float dwell = 600f;

    ShipyardSim sim;
    int dir = 1;
    float wait;

    void Start() => sim = FindAnyObjectByType<ShipyardSim>();

    void Update()
    {
        float dt = Time.deltaTime * (sim != null ? sim.Speed : 1f);
        if (wait > 0f) { wait -= dt; return; }
        var p = transform.position;
        float target = dir > 0 ? zMax : zMin;
        p.z = Mathf.MoveTowards(p.z, target, speed * dt);
        transform.position = p;
        if (Mathf.Approximately(p.z, target)) { dir = -dir; wait = dwell; }
    }
}
