using UnityEngine;

/// <summary>
/// 짐벌 라이다 (2026-12-14): Gimbal_Pitch 위치에서 짐벌이 보는 방향을 가운데로 부채꼴(옆으로 펼침) 광선을 쏜다.
/// 짐벌이 아래(−90°)를 보면 비행 방향과 직각으로 바닥을 훑는 선이 된다.
///  - 광선은 LineRenderer 2개로 그림: 점검 대상("Inspectable")에 맞은 광선은 주황, 나머지는 옅은 청록
///  - 점검 대상에 맞으면 ScanLog에 이름·거리·맞은 점(월드 좌표)을 기록 → DroneHud 왼쪽 위에 표시
///  - 대상 판단: 맞은 콜라이더나 그 부모 중 태그가 맞는 것. IInspectable이 있으면 그 이름·설명을 쓴다
///  - 스테이션에 있을 때(Docked)는 끔. 트리거 콜라이더도 맞힌다 (조선소 블록 점검용 콜라이더는 트리거)
/// </summary>
public class YardLidarScanner : MonoBehaviour
{
    [SerializeField] DroneInspectorController drone;
    [SerializeField] Transform origin;          // Gimbal_Pitch (비우면 이름으로 찾음)
    [SerializeField, Range(3, 41)] int rays = 17;
    [SerializeField, Range(5f, 120f)] float fanAngle = 70f;
    [SerializeField] float range = 80f;
    [SerializeField] float scanRate = 20f;      // 초당 스캔 횟수
    [SerializeField] LayerMask mask = ~0;
    [SerializeField] Material hitMaterial, missMaterial;
    [SerializeField] float beamWidth = 0.03f;

    public ScanLog Log { get; } = new();
    public int HitsLastScan { get; private set; }
    public int RaysPerScan => rays;
    public float Range => range;
    /// <summary>false면 광선을 그리지 않는다 (스캔은 계속). 「화면」 메뉴 「라이다 광선 표시」</summary>
    public bool ShowBeams = true;

    LineRenderer hitLine, missLine;
    Vector3[] hitPts, missPts;
    float nextScan;
    string tagName = "Inspectable";

    /// <summary>광선을 그리는 레이어 (Unity 기본 TransparentFX). 짐벌 카메라 cullingMask에서 뺀다</summary>
    public const int BeamLayer = 1;

    void Awake()
    {
        if (drone == null) drone = GetComponent<DroneInspectorController>();
        if (drone != null && drone.GimbalCamera != null) drone.GimbalCamera.cullingMask &= ~(1 << BeamLayer);
        if (origin == null) foreach (var t in GetComponentsInChildren<Transform>(true)) if (t.name == "Gimbal_Pitch") origin = t;
        if (drone != null) tagName = drone.InspectableTag;
        hitLine = MakeLine("Lidar_Hit", hitMaterial, new Color(1f, 0.45f, 0.1f));
        missLine = MakeLine("Lidar_Miss", missMaterial, new Color(0.3f, 0.9f, 1f, 0.5f));
        hitPts = new Vector3[rays * 2];
        missPts = new Vector3[rays * 2];
    }

    LineRenderer MakeLine(string name, Material m, Color c)
    {
        var go = new GameObject(name) { layer = BeamLayer };   // 짐벌 카메라(PIP)에는 안 보이게: 실제 라이다 빛은 눈에 안 보임
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.widthMultiplier = beamWidth;
        lr.numCapVertices = 0;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.startColor = lr.endColor = c;
        if (m != null) lr.sharedMaterial = m;
        lr.positionCount = 0;
        return lr;
    }

    void Update()
    {
        bool on = origin != null && (drone == null || !drone.Docked);
        hitLine.enabled = missLine.enabled = on && ShowBeams;
        if (!on || Time.time < nextScan) return;
        nextScan = Time.time + 1f / scanRate;
        Scan();
    }

    void Scan()
    {
        Vector3 o = origin.position;
        int nh = 0, nm = 0, hits = 0;
        for (int i = 0; i < rays; i++)
        {
            float a = rays == 1 ? 0f : Mathf.Lerp(-fanAngle / 2f, fanAngle / 2f, i / (rays - 1f));
            Vector3 dir = Quaternion.AngleAxis(a, origin.up) * origin.forward;
            if (Physics.Raycast(o, dir, out var hit, range, mask, QueryTriggerInteraction.Collide) && !hit.transform.IsChildOf(transform))
            {
                var target = FindInspectable(hit.collider.transform);
                if (target != null)
                {
                    hitPts[nh++] = o; hitPts[nh++] = hit.point; hits++;
                    var ins = target.GetComponent<IInspectable>();
                    Log.Record(ins != null ? ins.InspectName : target.name, ins?.InspectDetail, hit.distance, hit.point, Time.time);
                }
                else { missPts[nm++] = o; missPts[nm++] = hit.point; }
            }
            else { missPts[nm++] = o; missPts[nm++] = o + dir * Mathf.Min(range, 25f); }
        }
        HitsLastScan = hits;
        // 광선마다 원점 → 맞은 점 → 원점 … 으로 이어 그린다 (LineRenderer 하나로 여러 선분)
        hitLine.positionCount = nh; for (int i = 0; i < nh; i++) hitLine.SetPosition(i, hitPts[i]);
        missLine.positionCount = nm; for (int i = 0; i < nm; i++) missLine.SetPosition(i, missPts[i]);
    }

    Transform FindInspectable(Transform t)
    {
        for (; t != null; t = t.parent) if (t.CompareTag(tagName)) return t;
        return null;
    }
}
