using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// P8 대시보드 (UI Toolkit). 얇은 MonoBehaviour: Dashboard.uxml 요소를 찾아 값을 넣고 버튼을 연결만 한다.
/// 숫자·문장은 DashboardModel(순수 C#) → Metrics에서 나온다.
///
///  - 지표 카드 5개: 0.25 s마다 + 상자가 하나 놓일 때마다 갱신
///  - 단계 패널: 탭·미니맵 점을 누르면 그 단계로 카메라 이동(FlyTo).
///    1인칭으로 작업장 4 m 안에 들어가면 그 단계가 자동으로 선택된다 (이동은 안 함)
///  - 미니맵: MinimapElement (2D 직접 그리기)
///  - 좁은 화면: 패널 폭 900 px 미만이면 .narrow → USS가 배치를 바꾼다
/// </summary>
[RequireComponent(typeof(UIDocument))]
public class Dashboard : MonoBehaviour
{
    [SerializeField] OrbitCamera orbit;
    [SerializeField] CameraModeSwitcher switcher;
    [SerializeField] LoadingPlayer loading;
    [Tooltip("(선택) 미니맵에 표시할 AGV")]
    [SerializeField] Transform agv;
    [Tooltip("(선택) P10 보관 구역: AGV 여러 대와 선택 선반을 미니맵에 표시")]
    [SerializeField] StorageController storage;
    [Tooltip("보는 사람 위치·방향 = 이 카메라")]
    [SerializeField] Transform viewCamera;

    [SerializeField] float refreshInterval = 0.25f;
    [SerializeField] float flyDuration = 1.5f;
    [Tooltip("이 폭(패널 px) 미만이면 좁은 화면 배치")]
    [SerializeField] float narrowWidth = 900f;
    [SerializeField] int startStage = 5;   // 0-based: 6 로봇팔 적재 (P11 장면에 있는 작업장)

    readonly DashboardModel model = new();
    StorageController[] controllers = System.Array.Empty<StorageController>();

    VisualElement root, cardsHost, stagePanel, stageTabsHost;
    Label dataStatus, stageTitle, stageDesc, stageInput, stageOutput, hint;
    ScrollView stageRows;
    Button modeButton, pauseButton;
    MinimapElement minimap;
    readonly List<CardView> cards = new();
    readonly List<Button> stageTabs = new();

    int selectedStage = -1;
    float nextRefresh;

    /// <summary>카드 하나의 Label 3개 묶음 (매번 새로 만들지 않고 글자만 바꾼다)</summary>
    class CardView
    {
        public VisualElement Box;
        public Label Title, Value, Sub;
    }

    // ───────────── 시작 ─────────────

    void OnEnable()
    {
        // UIDocument는 OnEnable에서 UXML을 복제해 rootVisualElement를 만든다 → 그 뒤에 찾는다
        var document = GetComponent<UIDocument>();
        root = document.rootVisualElement.Q("root");
        if (root == null) { Debug.LogError("Dashboard: UXML에 root가 없음"); return; }

        // 한글 글꼴: 루트에 주면 자식이 물려받는다 (WebGL에는 OS 글꼴이 없음. UiFont 참고)
        if (UiFont.Font != null) root.style.unityFontDefinition = FontDefinition.FromFont(UiFont.Font);

        cardsHost = root.Q("cards");
        dataStatus = root.Q<Label>("data-status");
        stagePanel = root.Q("stage-panel");
        stageTabsHost = root.Q("stage-tabs");
        stageTitle = root.Q<Label>("stage-title");
        stageDesc = root.Q<Label>("stage-desc");
        stageInput = root.Q<Label>("stage-input");
        stageOutput = root.Q<Label>("stage-output");
        stageRows = root.Q<ScrollView>("stage-rows");
        hint = root.Q<Label>("hint");
        modeButton = root.Q<Button>("mode");
        pauseButton = root.Q<Button>("pause");

        BuildCards();
        BuildStageTabs();

        minimap = new MinimapElement();
        minimap.StageClicked += i => SelectStage(i, fly: true);
        root.Q("minimap-host").Add(minimap);

        root.Q<Button>("overview").clicked += FlyOverview;
        modeButton.clicked += () => { if (switcher != null) switcher.Toggle(); };
        pauseButton.clicked += () => { if (loading != null) loading.TogglePause(); };
        root.Q<Button>("restart").clicked += () => { if (loading != null) loading.Restart(); };
        root.Q<Button>("collapse").clicked += ToggleCollapse;

        root.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);

        if (loading != null) loading.Placed += OnPlaced;
        selectedStage = -1;
        SelectStage(Mathf.Clamp(startStage, 0, CenterLayout.Stages.Length - 1), fly: false);
    }

    void OnDisable()
    {
        if (loading != null) loading.Placed -= OnPlaced;
    }

    async void Start()
    {
        controllers = FindObjectsByType<StorageController>(FindObjectsSortMode.None);
        try
        {
            await model.LoadAsync(new MockDataSource());
            if (this == null) return;
            dataStatus.text = $"mock JSON · 입고 {model.Inbound.Length} · 진열 {model.Slotting.Length} · 포장 {model.Packing.Length}";
            Refresh();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            if (dataStatus != null) dataStatus.text = "데이터 불러오기 실패 (콘솔 확인)";
        }
    }

    void BuildCards()
    {
        cardsHost.Clear();
        cards.Clear();
        for (int i = 0; i < 6; i++)
        {
            var view = new CardView { Box = new VisualElement() };
            view.Box.AddToClassList("panel");
            view.Box.AddToClassList("card");
            view.Title = new Label(); view.Title.AddToClassList("card-title");
            view.Value = new Label("–"); view.Value.AddToClassList("card-value");
            view.Sub = new Label(); view.Sub.AddToClassList("card-sub");
            view.Box.Add(view.Title);
            view.Box.Add(view.Value);
            view.Box.Add(view.Sub);
            cardsHost.Add(view.Box);
            cards.Add(view);
        }
    }

    void BuildStageTabs()
    {
        stageTabsHost.Clear();
        stageTabs.Clear();
        for (int i = 0; i < CenterLayout.Stages.Length; i++)
        {
            int index = i;   // 람다가 반복 변수 대신 이 값을 잡도록 복사
            var s = CenterLayout.Stages[i];
            var button = new Button(() => SelectStage(index, fly: true)) { text = $"{s.Number} {s.Title}" };
            button.AddToClassList("stage-tab");
            stageTabsHost.Add(button);
            stageTabs.Add(button);
        }
    }

    // ───────────── 매 프레임 ─────────────

    void Update()
    {
        if (root == null) return;

        bool firstPerson = switcher != null && switcher.Current == CameraModeSwitcher.Mode.FirstPerson;

        // 1인칭: 작업장 반경 안에 들어가면 그 단계 패널 (카메라는 움직이지 않음)
        if (firstPerson && viewCamera != null)
        {
            int near = CenterLayout.NearestStage(viewCamera.position);
            if (near >= 0 && near != selectedStage) SelectStage(near, fly: false);
        }

        // WebGL은 클릭해야 시선이 잠긴다 → 잠기기 전에는 안내 (CLAUDE.md WebGL 제약)
        hint.EnableInClassList("visible", firstPerson && UnityEngine.Cursor.lockState != CursorLockMode.Locked);
        modeButton.text = firstPerson ? "오빗 (Tab)" : "1인칭 (Tab)";
        pauseButton.text = loading != null && !loading.IsPlaying ? "적재 재생" : "적재 일시정지";

        UpdateMinimap();

        if (Time.unscaledTime >= nextRefresh) Refresh();
    }

    void OnPlaced(PlacementDto placement, int count) => Refresh();

    DashboardModel.LoadingSnapshot Snapshot()
    {
        if (loading == null || loading.Plan == null) return default;
        return new DashboardModel.LoadingSnapshot(loading.Plan, loading.PlacedCount, loading.Total,
            loading.CurrentFill, loading.PlannedFill, loading.Overlaps.Count, loading.OutOfBounds.Count);
    }

    /// <summary>구역마다 AGV 수·구역 이탈 수·AGV 상태 (카드 "구역 이탈", 단계 7·8 줄)</summary>
    void UpdateZones()
    {
        model.Zones.Clear();
        foreach (var sc in controllers)
        {
            if (sc == null) continue;
            var z = new DashboardModel.ZoneStatus { Name = sc.Grid.Name, Label = sc.Grid.Label, Slots = sc.Grid.SlotCount, Outside = sc.OutOfZoneCount() };
            foreach (var a in sc.Agvs)
            {
                if (a == null) continue;
                z.Agvs++;
                z.AgvLines.Add($"{a.name}: {a.Status}");
            }
            model.Zones.Add(z);
        }
        model.Zones.Sort((a, b) => a.Name == "ambient" ? -1 : b.Name == "ambient" ? 1 : 0);
    }

    /// <summary>카드와(진행 중인 값이 있는 단계면) 단계 줄을 다시 채운다</summary>
    void Refresh()
    {
        nextRefresh = Time.unscaledTime + refreshInterval;
        var snap = Snapshot();
        UpdateZones();

        var values = model.BuildCards(snap);
        for (int i = 0; i < cards.Count && i < values.Length; i++)
        {
            var v = values[i];
            cards[i].Title.text = v.Title;
            cards[i].Value.text = model.Loaded || i >= 3 ? v.Value : "–";   // 3, 4번(적재)·5번(구역 이탈)은 JSON 기다리지 않음
            cards[i].Sub.text = v.Sub;
            cards[i].Box.EnableInClassList("warn", v.Level == DashboardModel.Level.Warn);
            cards[i].Box.EnableInClassList("bad", v.Level == DashboardModel.Level.Bad);
        }

        if (selectedStage >= 0) FillStageRows(snap);
    }

    // ───────────── 단계 ─────────────

    void SelectStage(int index, bool fly)
    {
        if (index < 0 || index >= CenterLayout.Stages.Length) return;
        var s = CenterLayout.Stages[index];

        if (index != selectedStage)
        {
            selectedStage = index;
            for (int i = 0; i < stageTabs.Count; i++) stageTabs[i].EnableInClassList("selected", i == index);
            stageTitle.text = $"{s.Number}. {s.Title}";
            stageDesc.text = s.Description;
            stageInput.text = s.Input;
            stageOutput.text = s.Output;
            stagePanel.RemoveFromClassList("collapsed");
            FillStageRows(Snapshot());
        }

        if (fly) FlyTo(s.CameraPos, s.LookAt);
    }

    void FillStageRows(in DashboardModel.LoadingSnapshot snap)
    {
        var rows = model.StageRows(CenterLayout.Stages[selectedStage].Number, snap);
        // 줄 수가 같으면 글자만 바꾼다 (0.25 s마다 새로 만들면 스크롤 위치가 튄다)
        if (stageRows.contentContainer.childCount != rows.Count)
        {
            stageRows.Clear();
            for (int i = 0; i < rows.Count; i++)
            {
                var label = new Label();
                label.AddToClassList("data-row");
                stageRows.Add(label);
            }
        }
        for (int i = 0; i < rows.Count; i++)
        {
            var label = (Label)stageRows.contentContainer[i];
            label.text = rows[i].Text;
            label.EnableInClassList("warn", rows[i].Level == DashboardModel.Level.Warn);
            label.EnableInClassList("bad", rows[i].Level == DashboardModel.Level.Bad);
        }
    }

    void FlyOverview() => FlyTo(CenterLayout.OverviewCameraPos, CenterLayout.OverviewLookAt);

    void FlyTo(Vector3 cameraPos, Vector3 lookAt)
    {
        if (orbit == null) return;
        if (switcher != null && switcher.Current != CameraModeSwitcher.Mode.Orbit) switcher.EnterOrbit();
        orbit.FlyTo(cameraPos, lookAt, flyDuration);
    }

    void ToggleCollapse()
    {
        stagePanel.ToggleInClassList("collapsed");
        root.Q<Button>("collapse").text = stagePanel.ClassListContains("collapsed") ? "펼치기" : "접기";
    }

    // ───────────── 미니맵 · 반응형 ─────────────

    void UpdateMinimap()
    {
        minimap.SelectedStage = selectedStage;
        minimap.HasViewer = viewCamera != null;
        if (viewCamera != null)
        {
            minimap.ViewerPos = viewCamera.position;
            minimap.ViewerForward = viewCamera.forward;
        }
        minimap.HasAgv = agv != null;
        if (agv != null) minimap.AgvPos = agv.position;
        minimap.Agvs.Clear();
        minimap.HasShelf = false;
        // 모든 구역(상온·냉동) AGV
        foreach (var sc in controllers) if (sc != null) foreach (var a in sc.Agvs) if (a != null) minimap.Agvs.Add(a.transform.position);
        if (storage != null)
        {
            minimap.HasShelf = storage.Selected >= 0;
            if (minimap.HasShelf) minimap.ShelfPos = storage.ShelfPosition(storage.Selected);
        }
        minimap.MarkDirtyRepaint();
    }

    void OnGeometryChanged(GeometryChangedEvent evt)
    {
        root.EnableInClassList("narrow", evt.newRect.width < narrowWidth);
    }
}
