using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// P5 적재 계획 재생: placements를 order 순서대로 하나씩 롤테이너에 내려놓는다.
/// (P4 LoadingPlanView는 한 번에 생성만 했다. 이것은 로봇팔이 실행할 순서를 보여 주는 재생기)
///
/// 상자 하나의 움직임:  등장(앞쪽 위) → 같은 높이로 목표 바로 위까지 수평 이동 → 수직 하강 → 놓기
///   수직으로 내리는 이유: 비스듬히 내려오면 이미 놓인 상자를 옆으로 스치고 지나간다 (실제 로봇팔도 위에서 내림)
///
/// P10 4단계: placer(IBoxPlacer, 예: ArmBoxPlacer)를 연결하면 움직임은 그쪽이 맡는다 (컨베이어 → 로봇팔 → 롤테이너).
///   상자 만들기·지표·Placed 이벤트는 그대로라 대시보드는 바뀌지 않는다.
///
/// 씬 구성:
///   Container (빈 오브젝트) ← 롤테이너 내부 원점 = 왼쪽 앞 바닥 모서리. +x 오른쪽, +y 위, +z 안쪽
///   이 스크립트를 아무 오브젝트에 붙이고 Container 칸 연결
///
/// 비동기 방식: 데이터 읽기는 데이터 계층과 같은 async/await, 재생은 코루틴.
///   재생은 "프레임마다 조금씩 움직이기 + 일시정지·처음부터"가 핵심이라 코루틴이 다루기 쉽다 (StopCoroutine 한 줄로 취소)
/// </summary>
public class LoadingPlayer : MonoBehaviour
{
    [Header("References")]
    [SerializeField] Transform container;                 // 상자들의 부모 = 롤테이너 내부 원점
    [Tooltip("기본 상자 프리팹 (SM_Parcel). 비우면 Cube로 만든다")]
    [SerializeField] GameObject boxPrefab;
    [Tooltip("추가 상자 모양 (예: WarehousePack 상자). 크기·pivot이 제각각이어도 dims_cm에 맞춰 늘린다. 상자 id로 골라서 매번 같은 모양")]
    [SerializeField] GameObject[] boxVariants;
    [Tooltip("boxPrefab이 없을 때 Cube에 입힐 URP 머티리얼. 비우면 WebGL에서 분홍색으로 나온다")]
    [SerializeField] Material boxMaterial;
    [SerializeField] Color kraft = new Color32(0xC9, 0x9A, 0x5F, 0xFF);          // #C99A5F
    [SerializeField] Color fragileColor = new Color32(0xD9, 0x23, 0x1A, 0xFF);   // #D9231A 파손주의

    [Header("Motion (container local, m)")]
    [Tooltip("상자가 나타나는 곳. 기본: 롤테이너 앞(-z) 가운데. 나중에 로봇팔 픽업 지점으로 바꾼다")]
    [SerializeField] Vector3 spawnLocal = new(0.5f, 0f, -0.7f);
    [Tooltip("수평 이동 높이 = 내부 높이 + 이 값")]
    [SerializeField] float travelClearance = 0.3f;
    [SerializeField] float moveSpeed = 1.2f;        // m/s 수평
    [SerializeField] float descendSpeed = 0.6f;     // m/s 하강
    [SerializeField] float pauseBetween = 0.25f;    // 상자 사이 쉬는 시간 s
    [Tooltip("움직임을 맡길 IBoxPlacer (예: ArmBoxPlacer). 비우면 공중에서 내려놓는다")]
    [SerializeField] MonoBehaviour placer;

    [Header("Playback")]
    [Tooltip("불러올 적재 계획 (RC-01 = loading.json, 다른 id = loading_{id}.json). P10 출고 흐름은 RC-10 (parcel = 주문 id)")]
    [SerializeField] string containerId = "RC-01";
    [SerializeField] bool autoPlay = true;
    [SerializeField] bool loop = true;              // 다 쌓으면 잠깐 뒤 처음부터
    [SerializeField] float loopDelay = 3f;
    [SerializeField] bool showGui = true;

    /// <summary>상자 하나를 놓을 때마다 (배치, 놓은 개수). P8 UI가 받아서 적재율 카드를 갱신한다</summary>
    public event Action<PlacementDto, int> Placed;

    public LoadingPlanDto Plan => plan;
    public int PlacedCount { get; private set; }
    public int Total => ordered?.Count ?? 0;
    /// <summary>지금까지 놓은 상자 기준 적재율 (0~1)</summary>
    public float CurrentFill { get; private set; }
    public bool IsPlaying => playRoutine != null && !paused;

    // 계획 전체 검사 결과 (불러올 때 한 번 계산)
    public List<(string a, string b)> Overlaps { get; private set; } = new();
    public List<string> OutOfBounds { get; private set; } = new();
    public float PlannedFill { get; private set; }

    [NonSerialized] LoadingPlanDto plan;   // NonSerialized: 도메인 리로드 때 빈 DTO로 복원되는 것 방지 (P4와 같은 이유)
    List<PlacementDto> ordered;
    Vector3 innerCm;
    Coroutine playRoutine;
    bool paused;
    float speedScale = 1f;

    void Start()
    {
        if (!requested && !string.IsNullOrEmpty(containerId)) LoadPlan(autoPlay);   // 비워 두면 Load(id)를 부를 때까지 기다림 (예시 롤테이너)
    }

    bool requested;   // Start 전에 Load가 불렸으면 Start는 다시 불러오지 않는다

    /// <summary>다른 적재 계획으로 바꿔 처음부터 재생 (대시보드 "예시" 버튼)</summary>
    public void Load(string id)
    {
        containerId = id;
        requested = true;
        LoadPlan(true);
    }

    async void LoadPlan(bool play)
    {
        IDataSource dataSource = new MockDataSource();
        try
        {
            plan = await dataSource.GetLoadingPlan(containerId);
            if (this == null) return;   // 기다리는 동안 파괴됐으면 중단

            ordered = plan.placements.OrderBy(p => p.order).ToList();
            innerCm = Units.ToVector3(plan.container_inner_cm);

            // 재생 전에 계획 자체를 검사 (Metrics 한 곳에서만 계산)
            Overlaps = Metrics.FindOverlaps(ordered);
            OutOfBounds = Metrics.FindOutOfBounds(ordered, innerCm);
            PlannedFill = Metrics.FillRatio(ordered, innerCm);
            Debug.Log($"[P5] {plan.container}: {ordered.Count}개, 적재율 {PlannedFill:P1}, 겹침 {Overlaps.Count}쌍, 삐져나옴 {OutOfBounds.Count}개");
            foreach (var (a, b) in Overlaps) Debug.LogWarning($"[P5] 겹침: {a} ↔ {b}");
            foreach (var id in OutOfBounds) Debug.LogWarning($"[P5] 롤테이너 밖: {id}");

            if (play) Restart();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    // ───────────── 재생 제어 ─────────────

    public void Restart()
    {
        if (ordered == null) return;
        if (playRoutine != null) StopCoroutine(playRoutine);
        for (int i = container.childCount - 1; i >= 0; i--) Destroy(container.GetChild(i).gameObject);
        PlacedCount = 0;
        CurrentFill = 0f;
        paused = false;
        playRoutine = StartCoroutine(PlayAll());
    }

    public void TogglePause() => paused = !paused;

    /// <summary>계획 검사에서 걸린 상자 (겹침·롤테이너 밖) → 빨갛게 그려 어느 상자가 문제인지 보이게</summary>
    bool IsFailed(string parcel)
    {
        if (OutOfBounds.Contains(parcel)) return true;
        foreach (var (a, b) in Overlaps) if (a == parcel || b == parcel) return true;
        return false;
    }

    IEnumerator PlayAll()
    {
        do
        {
            var placed = new List<PlacementDto>();
            foreach (var p in ordered)
            {
                yield return PlaceOne(p);
                placed.Add(p);
                PlacedCount = placed.Count;
                CurrentFill = Metrics.FillRatio(placed, innerCm);
                Placed?.Invoke(p, PlacedCount);
                yield return Wait(pauseBetween);
            }

            if (!loop) break;
            yield return Wait(loopDelay);
            for (int i = container.childCount - 1; i >= 0; i--) Destroy(container.GetChild(i).gameObject);
            PlacedCount = 0;
            CurrentFill = 0f;
        } while (true);

        playRoutine = null;
    }

    IEnumerator PlaceOne(PlacementDto p)
    {
        // 1) 목표 위치·크기 (cm 계산은 P4와 같은 BoxGeometry)
        Vector3 sizeCm = BoxGeometry.SizeCm(p.dims_cm, p.rot_deg);
        Vector3 targetLocal = Units.CmToM(BoxGeometry.CenterCm(Units.ToVector3(p.pos_cm), sizeCm));
        Vector3 sizeM = Units.CmToM(sizeCm);

        // 2) 상자 만들기
        Transform box = CreateBox(p, sizeM);

        // 3) 경로: 등장 → 목표 위 → 목표 (상자 중심 기준 웨이포인트. P6에서 로봇팔 끝이 이 점들을 따라간다)
        float travelY = Units.CmToM(innerCm.y) + travelClearance + sizeM.y * 0.5f;
        if (placer is IBoxPlacer arm)
        {
            yield return arm.Place(box, targetLocal, sizeM, travelY, () => paused ? 0f : speedScale);
            box.localPosition = targetLocal;
            yield break;
        }
        Vector3[] path = DropPath(spawnLocal, targetLocal, travelY);

        box.localPosition = path[0];
        yield return MoveTo(box, path[1], moveSpeed);     // 수평
        yield return MoveTo(box, path[2], descendSpeed);  // 수직 하강
    }

    /// <summary>
    /// 내려놓기 경로 (롤테이너 로컬, 상자 중심). 순수 계산이라 로봇팔(P6)도 그대로 쓸 수 있다.
    /// [0] 등장 지점(travelY 높이)  [1] 목표 바로 위(travelY)  [2] 목표
    /// </summary>
    public static Vector3[] DropPath(Vector3 spawn, Vector3 target, float travelY)
    {
        return new[]
        {
            new Vector3(spawn.x, travelY, spawn.z),
            new Vector3(target.x, travelY, target.z),
            target,
        };
    }

    Transform CreateBox(PlacementDto p, Vector3 sizeM)
    {
        GameObject go;
        GameObject prefab = PickPrefab(p.parcel);
        if (prefab != null)
        {
            // 빈 루트 = "1 m 단위 상자" 역할. 모델은 그 안에서 1×1×1, 중심 원점이 되도록 맞춘다
            go = new GameObject();
            go.transform.SetParent(container, false);
            Transform visual = FitToUnitBox(Instantiate(prefab));
            visual.SetParent(go.transform, false);
        }
        else
        {
            go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.transform.SetParent(container, false);
            var r = go.GetComponent<Renderer>();
            if (boxMaterial != null) r.sharedMaterial = boxMaterial;
            r.material.color = p.fragile || IsFailed(p.parcel) ? fragileColor : kraft;   // .material = 상자별 복사본
        }

        go.name = p.parcel;
        StorageController.SetLayer(go.transform, container.gameObject.layer);   // 2층 롤테이너면 Floor2
        go.transform.localRotation = Quaternion.identity;   // rot_deg는 SizeCm에서 축 교환으로 반영됨
        go.transform.localScale = sizeM;                    // 1 m 단위 상자 → m 크기를 그대로 scale에

        // 프리팹이면 파손주의 표시를 머티리얼 색으로 (프리팹 쪽 라벨·테이프 텍스처는 그대로 둔다)
        if (prefab != null && (p.fragile || IsFailed(p.parcel)))
            foreach (var r in go.GetComponentsInChildren<Renderer>())
                r.material.color = Color.Lerp(r.material.color, fragileColor, 0.6f);

        return go.transform;
    }

    /// <summary>상자 id로 모양 고르기. 같은 상자는 매번(다시 재생해도, WebGL에서도) 같은 모양</summary>
    GameObject PickPrefab(string parcelId)
    {
        int count = (boxPrefab != null ? 1 : 0) + (boxVariants?.Length ?? 0);
        if (count == 0) return null;

        // string.GetHashCode는 실행 환경마다 달라질 수 있어 직접 계산
        int h = 17;
        foreach (char ch in parcelId) h = unchecked(h * 31 + ch);
        int i = (h & 0x7fffffff) % count;

        if (boxPrefab != null) { if (i == 0) return boxPrefab; i--; }
        return boxVariants[i] != null ? boxVariants[i] : boxPrefab;   // 비어 있는 칸(에셋 없는 PC)은 기본 상자로
    }

    /// <summary>
    /// 아무 상자 모델이나 "1×1×1 m, 중심 원점"으로 맞춘다.
    /// 원점(바닥/모서리)·크기(40 cm, 31×20×25 cm …)가 모델마다 달라도, 이후엔 Cube처럼 localScale = 치수(m)만 넣으면 된다.
    /// 월드 원점·회전 없음 상태에서 렌더러 경계 상자를 재서 축별로 나누고, 중심을 0으로 옮긴다.
    /// </summary>
    public static Transform FitToUnitBox(GameObject model)
    {
        Transform t = model.transform;
        t.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

        var renderers = model.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return t;
        Bounds b = renderers[0].bounds;
        for (int k = 1; k < renderers.Length; k++) b.Encapsulate(renderers[k].bounds);

        Vector3 s = b.size;
        if (s.x < 1e-4f || s.y < 1e-4f || s.z < 1e-4f) return t;

        Vector3 inv = new(1f / s.x, 1f / s.y, 1f / s.z);
        t.localScale = Vector3.Scale(t.localScale, inv);
        t.localPosition = -Vector3.Scale(b.center, inv);   // 줄인 뒤 경계 중심이 0에 오도록
        return t;
    }

    IEnumerator MoveTo(Transform t, Vector3 target, float speed)
    {
        Vector3 start = t.localPosition;
        float duration = Mathf.Max(0.05f, Vector3.Distance(start, target) / speed);
        for (float time = 0f; time < duration;)
        {
            if (!paused) time += Time.deltaTime * speedScale;
            float x = Mathf.Clamp01(time / duration);
            t.localPosition = Vector3.Lerp(start, target, x * x * (3f - 2f * x));   // ease in-out
            yield return null;
        }
        t.localPosition = target;
    }

    IEnumerator Wait(float seconds)
    {
        for (float time = 0f; time < seconds;)
        {
            if (!paused) time += Time.deltaTime * speedScale;
            yield return null;
        }
    }

    // ───────────── 연습용 화면 (정식 UI는 P8) ─────────────

    void OnGUI()
    {
        UiFont.Apply();   // WebGL에서 한글이 보이도록 (UiFont 참고)
        if (!showGui || ordered == null) return;

        // 오른쪽 위 (왼쪽 위는 ViewpointMenu). 라벨은 영어: WebGL IMGUI 기본 폰트에 한글 없음
        GUILayout.BeginArea(new Rect(Screen.width - 230, 10, 220, 200), GUI.skin.box);
        GUILayout.Label($"Loading plan {plan.container}");
        GUILayout.Label($"Placed {PlacedCount} / {Total}   Fill {CurrentFill:P1}");
        GUILayout.Label($"Plan fill {PlannedFill:P1}");
        GUILayout.Label($"Overlaps {Overlaps.Count}   Out of bounds {OutOfBounds.Count}");

        GUILayout.BeginHorizontal();
        if (GUILayout.Button(paused ? "Play" : "Pause")) TogglePause();
        if (GUILayout.Button("Restart")) Restart();
        if (GUILayout.Button($"x{speedScale:0}")) speedScale = speedScale >= 4f ? 1f : speedScale * 2f;
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    // Scene 뷰: 롤테이너 내부 크기(노란 선) + 등장 지점(하늘색)
    void OnDrawGizmos()
    {
        if (container == null) return;
        Vector3 inner = plan?.container_inner_cm?.Length == 3 ? Units.ToVector3(plan.container_inner_cm) : new Vector3(100f, 160f, 80f);
        Vector3 innerM = Units.CmToM(inner);

        Gizmos.matrix = container.localToWorldMatrix;
        Gizmos.color = new Color(1f, 0.77f, 0f);
        Gizmos.DrawWireCube(innerM * 0.5f, innerM);
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(new Vector3(spawnLocal.x, innerM.y + travelClearance, spawnLocal.z), 0.08f);
    }
}
