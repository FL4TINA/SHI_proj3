using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 조선소 작업장(bay) 블록 배치 재생 (OGC 2026 문제). 문제 JSON을 읽어 GreedyBaySolver로 풀고, 날짜를 넘기며
/// 블록이 크레인으로 내려와 작업하고 들려 나가는 것을 보여 준다.
///
/// 배치: 작업장 j는 월드 x 0 ~ width, z = 앞 작업장들 깊이 합 + 사이 간격부터 height만큼 (작업장 (x, y) → 월드 (x, z)).
/// 색: 작업 중 = 블록 색, 작업은 끝났는데 아직 안 나감 = 노랑, 목표일 넘김 = 빨강.
/// 조작: Space 재생/멈춤, ← → 하루, +/- 속도, R 처음부터, 숫자 1 ~ 9 문제 바꾸기.
/// </summary>
public class ShipyardPlayer : MonoBehaviour
{
    // StreamingAssets/shipyard/{이름}.json. 숫자 키 1 ~ 9로 고른다
    // pre_test_* = 대회 예선 시험 문제 1 ~ 3 (블록 100 / 150 / 200개, 1 ~ 4층)
    [SerializeField] string[] problems = { "example_B2_b10", "pre_test_1", "pre_test_2", "pre_test_3" };
    [SerializeField] int startProblem = 0;
    [SerializeField] Material bayMaterial;
    [SerializeField] Material blockMaterial;
    [SerializeField] Material lineMaterial;                    // 작업장 테두리 (노랑)
    [SerializeField] OrbitCamera orbit;
    [SerializeField] float bayGap = 8f;                         // 작업장 사이 통로 m
    [SerializeField] float secondsPerDay = 0.6f;
    [SerializeField] float craneHeight = 18f;                   // 블록이 이 높이에서 내려온다

    static readonly Color Working = new(0.62f, 0.33f, 0.24f);   // 방청 도장(적갈색) 블록
    static readonly Color Waiting = new(1.0f, 0.77f, 0.0f);      // 안전 노랑: 작업 끝, 반출 대기
    static readonly Color Late = new(0.85f, 0.14f, 0.10f);       // 파손 빨강: 목표일 넘김

    public BaySchedule Schedule { get; private set; }
    public float Day { get; private set; }
    public bool Playing { get; private set; } = true;
    public string Error { get; private set; }
    public int Current { get; private set; } = -1;
    public bool Loading { get; private set; }

    readonly List<Transform> blocks = new();
    readonly List<Renderer> renderers = new();
    float[] bayZ;
    MaterialPropertyBlock mpb;
    GUIStyle box;

    string shapeInfo = "";
    int loadVersion;   // 불러오는 중에 다른 문제를 고르면 앞 것은 버린다

    void Start()
    {
        mpb = new MaterialPropertyBlock();
        Load(Mathf.Clamp(startProblem, 0, problems.Length - 1));
    }

    /// <summary>문제 하나를 읽어 풀고 장면을 새로 만든다</summary>
    public async void Load(int index)
    {
        if (index < 0 || index >= problems.Length) return;
        int version = ++loadVersion;
        Current = index;
        Loading = true;
        Error = null;
        Clear();
        try
        {
            var problem = await ShipyardData.LoadProblem(problems[index]);
            if (this == null || version != loadVersion) return;
            Schedule = GreedyBaySolver.Solve(problem);
            var bad = Schedule.Violations();
            Debug.Log($"[Shipyard] {problem.name}: 블록 {problem.blocks.Length} · 작업장 {problem.bays.Length} · 미배정 {Schedule.Unplaced} · " +
                      $"마지막 날 {Schedule.LastDay} · 지연 {Schedule.TotalTardiness}일 · 불균형 {Schedule.WorkloadImbalance:0.#} · 선호 손실 {Schedule.PreferenceLoss} · " +
                      $"목적값 {Schedule.Objective:0} · 위반 {bad.Count}");
            foreach (var v in bad) Debug.LogWarning("[Shipyard] " + v);
            Build();
            shapeInfo = ShapeInfo(problem);
            Day = 0f;
            Playing = true;
        }
        catch (Exception e)
        {
            if (version != loadVersion) return;
            Error = e.Message;
            Debug.LogException(e);
        }
        finally
        {
            if (version == loadVersion) Loading = false;
        }
    }

    /// <summary>층 수 분포 ("1층 19 · 2층 81")와 방향 수 범위</summary>
    static string ShapeInfo(ShipyardProblemDto p)
    {
        var byLayers = new SortedDictionary<int, int>();
        int minO = int.MaxValue, maxO = 0;
        foreach (var b in p.blocks)
        {
            int l = b.shape[0].layers.Length;
            byLayers[l] = byLayers.TryGetValue(l, out int n) ? n + 1 : 1;
            minO = Mathf.Min(minO, b.shape.Length);
            maxO = Mathf.Max(maxO, b.shape.Length);
        }
        var parts = new List<string>();
        foreach (var kv in byLayers) parts.Add($"{kv.Key}층 {kv.Value}");
        return string.Join(" · ", parts) + $" · 방향 {minO}~{maxO}가지";
    }

    /// <summary>앞 문제의 작업장·블록·메시를 모두 지운다</summary>
    void Clear()
    {
        Schedule = null;
        foreach (var t in blocks)
            if (t != null) Destroy(t.GetComponent<MeshFilter>().sharedMesh);
        blocks.Clear();
        renderers.Clear();
        for (int i = transform.childCount - 1; i >= 0; i--) Destroy(transform.GetChild(i).gameObject);
    }

    // ───────────── 장면 ─────────────

    void Build()
    {
        var p = Schedule.Problem;
        bayZ = new float[p.bays.Length];
        float z = 0f, maxW = 0f;
        for (int j = 0; j < p.bays.Length; j++)
        {
            bayZ[j] = z;
            BuildBay(j, p.bays[j], z);
            z += p.bays[j].height + bayGap;
            maxW = Mathf.Max(maxW, p.bays[j].width);
        }

        for (int i = 0; i < p.blocks.Length; i++)
        {
            var pl = Schedule.Placements[i];
            var go = new GameObject($"Block_{i:000}");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = BlockGeometry.BuildMesh(BlockGeometry.LocalLayers(p.blocks[i], pl.Placed ? pl.Orient : 0));
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = blockMaterial;
            if (pl.Placed) go.transform.position = BayOrigin(pl.Bay) + new Vector3(pl.X, 0f, pl.Y);
            go.SetActive(false);
            blocks.Add(go.transform);
            renderers.Add(r);
        }

        if (orbit != null)
        {
            float depth = z - bayGap;
            float size = Mathf.Max(maxW, depth * 1.6f);   // 작업장이 많아 깊어지면 더 멀리서
            Vector3 center = new(maxW / 2f, 0f, depth / 2f);
            orbit.FlyTo(center + new Vector3(0f, size * 0.5f, -size * 0.6f), center, 0.8f);   // 앞(−z) 가운데 위에서 내려다봄
        }
    }

    Vector3 BayOrigin(int bay) => new(0f, 0f, bayZ[bay]);

    void BuildBay(int j, BayDto bay, float z)
    {
        var g = new GameObject($"Bay_{j}").transform;
        g.SetParent(transform, false);
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Floor";
        floor.transform.SetParent(g, false);
        floor.transform.position = new Vector3(bay.width / 2f, -0.1f, z + bay.height / 2f);
        floor.transform.localScale = new Vector3(bay.width, 0.2f, bay.height);
        if (bayMaterial != null) floor.GetComponent<Renderer>().sharedMaterial = bayMaterial;

        // 테두리 (노란 선)
        const float w = 0.25f;
        Line(g, new Vector3(bay.width / 2f, 0.01f, z), new Vector3(bay.width + w, 0.02f, w));
        Line(g, new Vector3(bay.width / 2f, 0.01f, z + bay.height), new Vector3(bay.width + w, 0.02f, w));
        Line(g, new Vector3(0f, 0.01f, z + bay.height / 2f), new Vector3(w, 0.02f, bay.height));
        Line(g, new Vector3(bay.width, 0.01f, z + bay.height / 2f), new Vector3(w, 0.02f, bay.height));
    }

    void Line(Transform g, Vector3 pos, Vector3 size)
    {
        var l = GameObject.CreatePrimitive(PrimitiveType.Cube);
        l.name = "Edge";
        Destroy(l.GetComponent<Collider>());
        l.transform.SetParent(g, false);
        l.transform.position = pos;
        l.transform.localScale = size;
        if (lineMaterial != null) l.GetComponent<Renderer>().sharedMaterial = lineMaterial;
    }

    // ───────────── 재생 ─────────────

    void Update()
    {
        HandleProblemKeys();
        if (Schedule == null) return;
        HandleKeys();
        float last = Schedule.LastDay + 0.5f;   // 마지막 블록이 들려 나갈 때까지
        if (Playing && secondsPerDay > 0f) Day = Mathf.Min(last, Day + Time.deltaTime / secondsPerDay);
        if (Day >= last) Playing = false;

        for (int i = 0; i < blocks.Count; i++)
        {
            var pl = Schedule.Placements[i];
            if (!pl.Placed) continue;
            var t = blocks[i];
            // 하루 안의 순서 (대회 규칙: EXIT를 모두 먼저, 그다음 ENTRY): 0 ~ 0.25일 빼는 블록이 올라가고, 0.25 ~ 0.5일 넣는 블록이 내려온다
            float down = Mathf.InverseLerp(pl.Entry + 0.25f, pl.Entry + 0.5f, Day);
            float up = Mathf.InverseLerp(pl.Exit, pl.Exit + 0.25f, Day);
            bool visible = Day >= pl.Entry + 0.25f && Day < pl.Exit + 0.25f;
            t.gameObject.SetActive(visible);
            if (!visible) continue;
            float h = (1f - Smooth(down)) * craneHeight + Smooth(up) * craneHeight;
            t.position = BayOrigin(pl.Bay) + new Vector3(pl.X, h, pl.Y);

            var b = Schedule.Problem.blocks[i];
            Color c = Day >= b.due_date ? Late : Day >= pl.Entry + b.processing_time ? Waiting : WorkingShade(i);
            mpb.SetColor("_BaseColor", c);
            renderers[i].SetPropertyBlock(mpb);
        }
    }

    /// <summary>작업 중 색을 블록마다 조금씩 밝기를 달리해 이웃 블록이 구분되게</summary>
    static Color WorkingShade(int i)
    {
        float k = ((i * 2654435761u) >> 24) / 255f;   // 블록 번호로 만든 0 ~ 1 값 (늘 같음)
        return Color.Lerp(Working * 0.8f, Working * 1.25f, k);
    }

    static float Smooth(float t) => t * t * (3f - 2f * t);

    /// <summary>숫자 1 ~ 9: 문제 바꾸기 (불러오는 중이거나 실패했을 때도 받는다)</summary>
    void HandleProblemKeys()
    {
        var k = Keyboard.current;
        if (k == null) return;
        for (int i = 0; i < Mathf.Min(9, problems.Length); i++)
            if (k[Key.Digit1 + i].wasPressedThisFrame || k[Key.Numpad1 + i].wasPressedThisFrame) { Load(i); return; }
    }

    void HandleKeys()
    {
        var k = Keyboard.current;
        if (k == null) return;
        if (k.spaceKey.wasPressedThisFrame) Playing = !Playing;
        if (k.rightArrowKey.wasPressedThisFrame) { Playing = false; Day = Mathf.Min(Schedule.LastDay, Mathf.Floor(Day) + 1f); }
        if (k.leftArrowKey.wasPressedThisFrame) { Playing = false; Day = Mathf.Max(0f, Mathf.Ceil(Day) - 1f); }
        if (k.equalsKey.wasPressedThisFrame || k.numpadPlusKey.wasPressedThisFrame) secondsPerDay = Mathf.Max(0.05f, secondsPerDay / 1.5f);
        if (k.minusKey.wasPressedThisFrame || k.numpadMinusKey.wasPressedThisFrame) secondsPerDay = Mathf.Min(5f, secondsPerDay * 1.5f);
        if (k.rKey.wasPressedThisFrame) { Day = 0f; Playing = true; }
    }

    // ───────────── 화면 글 ─────────────

    void OnGUI()
    {
        UiFont.Apply();
        box ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 15, padding = new RectOffset(12, 12, 10, 10) };
        string text;
        if (Error != null) text = "문제 파일을 읽지 못함\n" + Error;
        else if (Schedule == null) text = $"불러오는 중… ({(Current >= 0 ? problems[Current] : "")})";
        else
        {
            var s = Schedule;
            int d = Mathf.FloorToInt(Day);
            var lines = new List<string>
            {
                $"[{Current + 1}/{problems.Length}] {s.Problem.name} · 블록 {s.Problem.blocks.Length}개 · 작업장 {s.Problem.bays.Length}개",
                $"블록 모양: {shapeInfo}",
                $"{d}일 / {s.LastDay}일 {(Playing ? "▶" : "Ⅱ")}  (하루 {secondsPerDay:0.##}초)",
            };
            for (int j = 0; j < s.Problem.bays.Length; j++)
                lines.Add($"작업장 {j} ({s.Problem.bays[j].width}×{s.Problem.bays[j].height} m): 블록 {s.CountInBay(j, d)}개 · 바닥 {s.FloorUse(j, d) * 100f:0}%");
            lines.Add($"지연 {s.TotalTardiness}일 · 작업량 불균형 {s.WorkloadImbalance:0.#} · 선호 손실 {s.PreferenceLoss}");
            lines.Add($"목적값 {s.Objective:#,0} (작을수록 좋음){(s.Unplaced > 0 ? $" · 미배정 {s.Unplaced}" : "")}");
            lines.Add($"Space 재생/멈춤 · ←→ 하루 · +/- 속도 · R 처음부터 · 1~{Mathf.Min(9, problems.Length)} 문제 바꾸기");
            text = string.Join("\n", lines);
        }
        var content = new GUIContent(text);
        Vector2 size = box.CalcSize(content);
        GUI.Box(new Rect(12, 12, size.x, size.y), content, box);
    }
}
