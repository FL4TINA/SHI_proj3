using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// P7 물리 쌓기 + 붕괴 감지 실행기. 판정 숫자는 StackChecker·Metrics(순수 C#)가 내고, 여기서는 물리만 굴린다.
///
/// 순서:
///   1) 계획 불러오기 → 물리 없이 미리 검사 (Metrics: 지지율 예측, 무거운 것 위, 파손주의 위 짐)
///   2) order 순서로 상자를 계획 위치 조금 위(dropGap)에 놓고 Rigidbody를 켠다 (실제 적재처럼 하나씩)
///   3) 다 놓은 뒤 settleTime 기다리고, 모두 잠들 때까지(최대 maxWait) 더 기다린다
///   4) 계획 자세 vs 실제 자세 → StackChecker로 붕괴 판정. 예측(Metrics)과 결과(물리)를 비교해서 보여 준다
///   5) 멈춘 상자는 isKinematic = true 로 얼린다 → 물리 계산에서 빠져 WebGL 프레임을 아낀다
///
/// 색: 붕괴 = 빨강, 무게 규칙 위반 = 노랑, 파손주의 = 옅은 색
///
/// 씬 구성: Container(롤테이너 내부 원점, P5와 같음)에 연결. 벽·바닥 콜라이더는 내부 치수로 자동 생성 (앞면 −z는 열려 있음)
/// </summary>
public class PhysicsStackRunner : MonoBehaviour
{
    [Header("References")]
    [SerializeField] Transform container;            // 롤테이너 내부 원점 = 왼쪽 앞 바닥 모서리
    [Tooltip("상자 모델 (SM_Parcel 프리팹). 비우면 Cube")]
    [SerializeField] GameObject boxPrefab;
    [Tooltip("boxPrefab이 없을 때 Cube에 입힐 URP 머티리얼 (WebGL 분홍색 방지)")]
    [SerializeField] Material boxMaterial;

    /// <summary>버튼 하나 = 시나리오 하나. id로 StreamingAssets/mock/loading_{id}.json을 읽는다 (RC-01은 loading.json)</summary>
    public struct Scenario
    {
        public string id;
        public string label;     // 버튼 글자
        public string expect;    // 무엇을 보는 시나리오이고 기대 결과가 무엇인지
    }

    // 시나리오 목록은 코드 한 곳에만 둔다. [SerializeField]로 두면 씬에 저장된 옛 설명이 남아 코드 수정이 반영되지 않는다
    static readonly Scenario[] scenarios =
    {
        new() { id = "RC-01", label = "샘플",     expect = "정상 적재 12상자 (2×2, 3층). 기대: 붕괴 0, 무게 위반 0" },
        new() { id = "RC-99", label = "받침 부족", expect = "33 % 걸침(P-103), 공중(P-104), 작은 상자 위 큰 상자(P-106). 기대: 이 3개 붕괴 = 예측과 일치" },
        new() { id = "RC-98", label = "무게 위반", expect = "물리적으로는 안정. 기대: 붕괴 0, 무거운 것 위 P-202→P-201, 파손주의 위 짐 P-204→P-203 (노랑)" },
        new() { id = "RC-97", label = "걸침 한계", expect = "같은 상자를 30 / 45 / 55 % 내밈. 기대: 55 %(P-313)만 붕괴. 45 %는 무게중심이 받침 안이라 버팀" },
        new() { id = "RC-96", label = "다리·연쇄", expect = "틈을 건너는 다리(P-403)는 안정. P-405가 무너지면 그 위 P-406도 같이. 직접 예측은 P-405만, 연쇄 포함 예측이 P-406까지 잡는다" },
        new() { id = "RC-95", label = "90°·앞쪽", expect = "rot_deg 90 상자 4개 정상 확인. P-505는 앞(−z)으로 20 cm 나감 → 롤테이너 밖 + 앞으로 떨어짐" },
        new() { id = "RC-94", label = "겹침",     expect = "P-601·P-602가 10 cm 겹친 잘못된 계획. 기대: 겹침 경고 + 물리가 P-602를 약 10 cm 밀어내 붕괴로 잡힘 (예측은 못 봄)" },
    };

    [Header("Scenarios")]
    [Tooltip("시작할 때 돌릴 시나리오 번호 (0 = 샘플)")]
    [SerializeField] int startScenario;
    [SerializeField] bool autoRun = true;

    [Header("Random")]
    [Tooltip("랜덤 계획을 만들 롤테이너 내부 치수 (cm). 샘플과 같은 값")]
    [SerializeField] Vector3 randomInnerCm = new(100f, 160f, 80f);
    [SerializeField] int randomSeed = 1;
    [Tooltip("켜면 판정이 끝날 때마다 다음 seed로 자동 반복 (예측 정확도 통계 쌓기)")]
    [SerializeField] bool autoRepeatRandom;

    [Header("Physics")]
    [Tooltip("계획 위치보다 이만큼 위에서 놓는다 (cm). 딱 붙여 만들면 접촉면에서 튀어 오른다")]
    [SerializeField] float dropGapCm = 0.2f;
    [SerializeField] float placeInterval = 0.35f;     // 상자 사이 간격 s
    [SerializeField] float settleTime = 2f;           // 다 놓은 뒤 최소 대기 s
    [SerializeField] float maxWait = 8f;              // 잠들기를 기다리는 최대 시간 s
    [SerializeField] float friction = 0.6f;
    [Tooltip("콜라이더 접촉 여유 (m). 기본 0.01 m면 상자 사이가 1 cm 떠 보이고 쌓은 더미가 떨린다")]
    [SerializeField] float contactOffset = 0.002f;
    [SerializeField] int solverIterations = 12;       // 기본 6. 쌓인 더미는 반복을 늘려야 덜 흔들린다
    [SerializeField] bool freezeWhenSettled = true;
    [SerializeField] float wallThickness = 0.03f;

    [Header("View")]
    [SerializeField] bool showGui = true;
    [SerializeField] Color kraft = new Color32(0xC9, 0x9A, 0x5F, 0xFF);
    [SerializeField] Color collapsedColor = new Color32(0xD9, 0x23, 0x1A, 0xFF);   // 파손 빨강
    [SerializeField] Color weightColor = new Color32(0xFF, 0xC4, 0x00, 0xFF);      // 안전 노랑

    // ---- 결과 (UI·테스트가 읽는다) ----
    public string PlanId { get; private set; }
    public string Status { get; private set; } = "";
    public bool Done { get; private set; }
    public List<StackChecker.BoxResult> Results { get; private set; } = new();
    public List<string> Predicted { get; private set; } = new();                       // 물리 없이 예측한 붕괴 (직접: 받침 부족)
    public List<string> AtRisk { get; private set; } = new();                          // 예측 + 그 위에 얹힌 연쇄 위험
    public List<(string upper, string lower)> HeavyOnLight { get; private set; } = new();
    public List<(string fragile, string upper)> LoadedFragile { get; private set; } = new();
    public List<(string a, string b)> Overlaps { get; private set; } = new();
    public List<string> OutOfBounds { get; private set; } = new();
    public int Collapsed => StackChecker.CountCollapsed(Results);
    public int Frozen { get; private set; }
    public string Expect { get; private set; } = "";

    // 예측(Metrics) vs 물리(StackChecker) 비교. Hit = 둘 다 붕괴, Miss = 물리만 붕괴(예측이 놓침), FalseAlarm = 예측만 붕괴
    public List<string> Hits { get; private set; } = new();
    public List<string> Misses { get; private set; } = new();
    public List<string> FalseAlarms { get; private set; } = new();

    /// <summary>지금까지 돌린 모든 판정의 누적 (계획을 바꿔도 유지, 통계 초기화 버튼으로 0)</summary>
    public struct Tally { public int Runs, Boxes, Hits, Misses, FalseAlarms; }
    public Tally Total { get; private set; }

    /// <summary>판정이 끝날 때마다 (계획 id, 붕괴 수). P8 대시보드·게임 정산이 받는다</summary>
    public event Action<string, int> Evaluated;

    readonly List<Rigidbody> bodies = new();
    readonly List<StackChecker.Pose> planned = new();
    readonly List<string> ids = new();
    Transform boxesRoot, wallsRoot;
    PhysicsMaterial physicsMat;
    Coroutine running;
    int runToken;   // 계획을 바꾸면 이전 로딩 결과를 버리기 위한 번호

    void Start()
    {
        physicsMat = new PhysicsMaterial("Box")
        {
            dynamicFriction = friction,
            staticFriction = friction,
            bounciness = 0f,
            frictionCombine = PhysicsMaterialCombine.Average,
            bounceCombine = PhysicsMaterialCombine.Minimum,
        };
        if (autoRun && scenarios.Length > 0) RunPlan(scenarios[Mathf.Clamp(startScenario, 0, scenarios.Length - 1)].id);
    }

    /// <summary>시나리오(JSON) 하나를 불러와 처음부터 쌓는다</summary>
    public void RunPlan(string id)
    {
        autoRepeatRandom = false;
        string expect = "";
        foreach (var s in scenarios) if (s.id == id) expect = s.expect;
        Begin(id, expect, () => new MockDataSource().GetLoadingPlan(id));
    }

    /// <summary>seed로 무작위 계획을 만들어 쌓는다. 같은 seed = 같은 계획</summary>
    public void RunRandom(int seed)
    {
        randomSeed = seed;
        Begin($"랜덤 #{seed}", "무작위 10~14상자를 위에서 떨어뜨리듯 배치 (걸침·작은 상자 위가 섞임). 예측과 물리가 얼마나 맞는지 본다",
              () => Task.FromResult(RandomPlanGenerator.Create(seed, randomInnerCm)));
    }

    public void ResetTally() => Total = default;

    async void Begin(string planId, string expect, Func<Task<LoadingPlanDto>> load)
    {
        int token = ++runToken;
        if (running != null) StopCoroutine(running);
        Clear();
        PlanId = planId;
        Expect = expect;
        Done = false;
        Status = "불러오는 중…";

        LoadingPlanDto plan;
        try
        {
            plan = await load();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Status = "불러오기 실패: " + planId;
            return;
        }
        if (this == null || token != runToken) return;   // 기다리는 동안 파괴됐거나 다른 계획을 눌렀으면 버린다

        running = StartCoroutine(Run(plan));
    }

    IEnumerator Run(LoadingPlanDto plan)
    {
        List<PlacementDto> ordered = plan.placements.OrderBy(p => p.order).ToList();
        Vector3 innerCm = Units.ToVector3(plan.container_inner_cm);
        BuildWalls(Units.CmToM(innerCm));

        // 1) 물리 없이 미리 검사 (Metrics 한 곳에서만 계산)
        Overlaps = Metrics.FindOverlaps(ordered);
        OutOfBounds = Metrics.FindOutOfBounds(ordered, innerCm);
        Predicted = Metrics.FindUnsupported(ordered);
        AtRisk = Metrics.FindAtRisk(ordered);
        HeavyOnLight = Metrics.FindHeavyOnLight(ordered);
        LoadedFragile = Metrics.FindLoadedFragile(ordered);
        if (Overlaps.Count > 0)
            Debug.LogWarning($"[P7] {plan.container}: 겹친 상자 {Overlaps.Count}쌍 → 물리 엔진이 서로 밀어내며 튕길 수 있음");

        // 2) 하나씩 놓기
        for (int i = 0; i < ordered.Count; i++)
        {
            Status = $"놓는 중 {i + 1} / {ordered.Count}";
            CreateBox(ordered[i]);
            yield return new WaitForSeconds(placeInterval);
        }

        // 3) 안정될 때까지 기다리기
        Status = "안정 대기…";
        yield return new WaitForSeconds(settleTime);
        float waited = settleTime;
        while (waited < maxWait && bodies.Any(b => !b.IsSleeping()))
        {
            waited += Time.deltaTime;
            yield return null;
        }

        // 4) 판정
        var actual = new List<StackChecker.Pose>(bodies.Count);
        foreach (var rb in bodies)
            actual.Add(new StackChecker.Pose(container.InverseTransformPoint(rb.position),
                                             Quaternion.Inverse(container.rotation) * rb.rotation));
        Results = StackChecker.Evaluate(ids, planned, actual);

        // 5) 멈춘 상자 얼리기 (계속 움직이는 상자는 그대로 둔다)
        Frozen = 0;
        if (freezeWhenSettled)
            foreach (var rb in bodies)
                if (rb.IsSleeping() || rb.linearVelocity.sqrMagnitude < 1e-4f)
                {
                    rb.isKinematic = true;
                    Frozen++;
                }

        Recolor(ordered);
        Done = true;
        Status = $"완료 ({waited:F1} s)";
        running = null;

        // 6) 예측 vs 물리 비교 + 누적
        var actualIds = Results.Where(r => r.Collapsed).Select(r => r.Id).ToList();
        // 비교 기준은 연쇄 포함 예측 (AtRisk)
        Hits = actualIds.Where(AtRisk.Contains).ToList();
        Misses = actualIds.Where(id => !AtRisk.Contains(id)).ToList();
        FalseAlarms = AtRisk.Where(id => !actualIds.Contains(id)).ToList();
        Tally t = Total;
        t.Runs++;
        t.Boxes += ids.Count;
        t.Hits += Hits.Count;
        t.Misses += Misses.Count;
        t.FalseAlarms += FalseAlarms.Count;
        Total = t;

        bool match = Misses.Count == 0 && FalseAlarms.Count == 0;
        Debug.Log($"[P7] {plan.container}: 붕괴 {actualIds.Count}/{ids.Count} [{string.Join(", ", actualIds)}], " +
                  $"예측 [{string.Join(", ", Predicted)}] 연쇄 포함 [{string.Join(", ", AtRisk)}] {(match ? "일치" : $"불일치 (놓침 {Misses.Count}, 헛경보 {FalseAlarms.Count})")}, " +
                  $"무거운 것 위 {HeavyOnLight.Count}, 파손주의 위 짐 {LoadedFragile.Count}, 얼림 {Frozen}/{bodies.Count}");
        Evaluated?.Invoke(plan.container, actualIds.Count);

        // 랜덤 자동 반복: 잠깐 결과를 보여 주고 다음 seed
        if (autoRepeatRandom && PlanId.StartsWith("랜덤"))
        {
            yield return new WaitForSeconds(1.5f);
            if (autoRepeatRandom) RunRandom(randomSeed + 1);
        }
    }

    // ───────────── 상자·벽 ─────────────

    void CreateBox(PlacementDto p)
    {
        Vector3 sizeCm = BoxGeometry.SizeCm(p.dims_cm, p.rot_deg);
        Vector3 centerCm = BoxGeometry.CenterCm(Units.ToVector3(p.pos_cm), sizeCm);
        Vector3 centerM = Units.CmToM(centerCm);

        var go = new GameObject(p.parcel);
        go.transform.SetParent(boxesRoot, false);
        go.transform.localPosition = centerM + Vector3.up * Units.CmToM(dropGapCm);
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Units.CmToM(sizeCm);     // 1 m 단위 상자 → 치수(m)를 그대로 scale에

        // 모양: 1×1×1 모델을 자식으로. 모델에 달린 콜라이더는 끈다 (루트 BoxCollider 하나만 쓴다)
        GameObject visual;
        if (boxPrefab != null)
        {
            visual = LoadingPlayer.FitToUnitBox(Instantiate(boxPrefab)).gameObject;
            visual.transform.SetParent(go.transform, false);
        }
        else
        {
            visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.transform.SetParent(go.transform, false);
            if (boxMaterial != null) visual.GetComponent<Renderer>().sharedMaterial = boxMaterial;
        }
        foreach (var c in visual.GetComponentsInChildren<Collider>())
        {
            c.enabled = false;
            Destroy(c);
        }

        // 물리: 크기는 transform scale이 늘려 주므로 BoxCollider는 기본 1×1×1 그대로
        var col = go.AddComponent<BoxCollider>();
        col.sharedMaterial = physicsMat;
        col.contactOffset = contactOffset;

        var rb = go.AddComponent<Rigidbody>();
        rb.mass = Mathf.Max(0.1f, p.weight_kg);             // 무게가 없으면 0.1 kg (질량 0은 불가)
        rb.solverIterations = solverIterations;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        Tint(go, p.fragile ? Color.Lerp(kraft, Color.white, 0.45f) : kraft);

        bodies.Add(rb);
        ids.Add(p.parcel);
        planned.Add(new StackChecker.Pose(centerM, Quaternion.identity));   // 판정 기준은 dropGap 없는 계획 위치
    }

    /// <summary>롤테이너 바닥 + 좌·우·뒤 벽 (앞면 −z는 열림). Container 로컬, 내부 치수 m</summary>
    void BuildWalls(Vector3 innerM)
    {
        float t = wallThickness;
        Wall("Floor", new Vector3(innerM.x * 0.5f, -t * 0.5f, innerM.z * 0.5f), new Vector3(innerM.x + 2 * t, t, innerM.z + 2 * t));
        Wall("Left", new Vector3(-t * 0.5f, innerM.y * 0.5f, innerM.z * 0.5f), new Vector3(t, innerM.y, innerM.z));
        Wall("Right", new Vector3(innerM.x + t * 0.5f, innerM.y * 0.5f, innerM.z * 0.5f), new Vector3(t, innerM.y, innerM.z));
        Wall("Back", new Vector3(innerM.x * 0.5f, innerM.y * 0.5f, innerM.z + t * 0.5f), new Vector3(innerM.x + 2 * t, innerM.y, t));
    }

    void Wall(string wallName, Vector3 center, Vector3 size)
    {
        var go = new GameObject(wallName);
        go.transform.SetParent(wallsRoot, false);
        var col = go.AddComponent<BoxCollider>();
        col.center = center;
        col.size = size;
        col.sharedMaterial = physicsMat;
        col.contactOffset = contactOffset;
    }

    void Clear()
    {
        bodies.Clear();
        planned.Clear();
        ids.Clear();
        Results = new List<StackChecker.BoxResult>();
        // Destroy는 프레임 끝에 지워진다. 그 전에 새 상자가 생기면 같은 자리의 옛 상자(얼린 kinematic)에 밀려 튕긴다
        // → 먼저 SetActive(false)로 콜라이더를 즉시 끄고 지운다
        foreach (var root in new[] { boxesRoot, wallsRoot })
        {
            if (!root) continue;
            root.gameObject.SetActive(false);
            Destroy(root.gameObject);
        }
        boxesRoot = NewChild("_Boxes");
        wallsRoot = NewChild("_Walls");
    }

    Transform NewChild(string childName)
    {
        var t = new GameObject(childName).transform;
        t.SetParent(container, false);
        return t;
    }

    void Recolor(List<PlacementDto> ordered)
    {
        var weightIds = new HashSet<string>();
        foreach (var (u, l) in HeavyOnLight) { weightIds.Add(u); weightIds.Add(l); }
        foreach (var (f, u) in LoadedFragile) { weightIds.Add(f); weightIds.Add(u); }

        for (int i = 0; i < bodies.Count; i++)
        {
            if (Results[i].Collapsed) Tint(bodies[i].gameObject, collapsedColor);
            else if (weightIds.Contains(ids[i])) Tint(bodies[i].gameObject, weightColor);
        }
    }

    static void Tint(GameObject go, Color c)
    {
        foreach (var r in go.GetComponentsInChildren<Renderer>()) r.material.color = c;   // .material = 상자별 복사본
    }

    // ───────────── 화면 ─────────────

    void OnGUI()
    {
        UiFont.Apply();   // WebGL에서 한글이 보이도록 (UiFont 참고)
        if (!showGui) return;
        float w = Mathf.Min(400f, Screen.width - 20f);
        GUILayout.BeginArea(new Rect(Screen.width - w - 10f, 10f, w, Screen.height - 20f));
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label($"P7 물리 쌓기 · {PlanId}   {Status}");

        // 시나리오 버튼 (한 줄에 4개)
        const int perRow = 4;
        for (int i = 0; i < scenarios.Length; i += perRow)
        {
            GUILayout.BeginHorizontal();
            for (int j = i; j < Mathf.Min(i + perRow, scenarios.Length); j++)
                if (GUILayout.Button(scenarios[j].label)) RunPlan(scenarios[j].id);
            GUILayout.EndHorizontal();
        }

        // 랜덤
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("새 랜덤")) { autoRepeatRandom = false; RunRandom(randomSeed + 1); }
        if (GUILayout.Button($"다시 #{randomSeed}")) { autoRepeatRandom = false; RunRandom(randomSeed); }
        if (GUILayout.Button(autoRepeatRandom ? "자동 반복 끄기" : "랜덤 자동 반복"))
        {
            autoRepeatRandom = !autoRepeatRandom;
            if (autoRepeatRandom) RunRandom(randomSeed + 1);
        }
        GUILayout.EndHorizontal();

        // 속도 (Time.timeScale. 물리·대기 시간이 같이 빨라진다)
        GUILayout.BeginHorizontal();
        GUILayout.Label($"속도 x{Time.timeScale:0.##}", GUILayout.Width(70f));
        foreach (float s in new[] { 0.25f, 1f, 3f })
            if (GUILayout.Button($"x{s:0.##}")) Time.timeScale = s;
        if (GUILayout.Button("통계 초기화")) ResetTally();
        GUILayout.EndHorizontal();

        if (!string.IsNullOrEmpty(Expect)) GUILayout.Label("▶ " + Expect);

        GUILayout.Label($"[예측] 받침 부족: {List(Predicted)}");
        GUILayout.Label($"[예측] 연쇄 포함: {List(AtRisk)}");
        GUILayout.Label($"[무게] 무거운 것 위: {List(HeavyOnLight.Select(x => $"{x.upper}→{x.lower}"))}");
        GUILayout.Label($"[무게] 파손주의 위 짐: {List(LoadedFragile.Select(x => $"{x.upper}→{x.fragile}"))}");
        if (Overlaps.Count > 0) GUILayout.Label($"[경고] 겹침: {List(Overlaps.Select(x => $"{x.a}↔{x.b}"))}");
        if (OutOfBounds.Count > 0) GUILayout.Label($"[경고] 롤테이너 밖: {List(OutOfBounds)}");

        if (Done)
        {
            GUILayout.Label($"[물리] 붕괴 {Collapsed} / {Results.Count}   얼림 {Frozen}");
            foreach (var r in Results.Where(r => r.Collapsed))
                GUILayout.Label($"   {r.Id}: 밀림 {r.ShiftCm:F1} cm, 기울기 {r.TiltDeg:F0}°");
            GUILayout.Label($"[비교] 맞춤 {List(Hits)} · 놓침 {List(Misses)} · 헛경보 {List(FalseAlarms)}");
        }

        Tally t = Total;
        if (t.Runs > 0)
        {
            int judged = t.Hits + t.Misses + t.FalseAlarms;
            string acc = judged == 0 ? "-" : $"{(float)t.Hits / judged:P0}";
            GUILayout.Label($"[누적] {t.Runs}회 {t.Boxes}상자: 맞춤 {t.Hits}, 놓침 {t.Misses}, 헛경보 {t.FalseAlarms} → 붕괴 예측 적중 {acc}");
        }
        GUILayout.EndVertical();
        GUILayout.EndArea();
    }

    static string List(IEnumerable<string> items)
    {
        string s = string.Join(", ", items);
        return s.Length == 0 ? "없음" : s;
    }
}
