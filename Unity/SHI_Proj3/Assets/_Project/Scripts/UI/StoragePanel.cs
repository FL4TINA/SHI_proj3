using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

/// <summary>
/// P10 대시보드 확장 (Dashboard와 같은 UIDocument에 붙인다). Dashboard.uxml은 그대로 두고 코드로 요소를 덧붙인다
/// → P08_UI 장면은 이 컴포넌트가 없으니 예전처럼 동작한다.
///
///  - 월드 라벨: 구역 이름·단계 번호(입고 초록 / 출고 파랑)·선택 선반 ID를 3D 위치 위에 띄움. "라벨" 버튼으로 켜고 끔
///  - 범례 + "움직임" 버튼 (StorageController.Ambient)
///  - 선반 클릭: 오빗 모드에서 클릭(드래그 아님) → StorageController.Pick → 선반 패널
///  - 선반 패널: 하중·이동 거리·단별 카드(하중/높이/바닥 점유율/물품), AGV 호출, 정면·위에서 보기
///  - 배치 결과 패널 (3단계): 진열 요약(Metrics.SummarizeSlotting) + SKU 목록(등급 필터). SKU를 누르면 그 상자를 노랗게,
///    첫 선반을 골라 카메라 이동. 선반 위 상자는 StorageController.SetContents(ShelfContents)로 등급 색으로 그린다
/// 숫자는 Metrics.ShelfLevels / StorageGrid에서 나온다 (지표 계산은 Metrics 한 곳).
/// </summary>
[RequireComponent(typeof(UIDocument))]
public class StoragePanel : MonoBehaviour
{
    [SerializeField] StorageController storage;
    [SerializeField] OrbitCamera orbit;
    [SerializeField] CameraModeSwitcher switcher;
    [SerializeField] Camera viewCamera;
    [SerializeField] float flyDuration = 1.2f;
    [SerializeField] float clickSlopPx = 6f;
    [SerializeField] float panRight = 1.6f;    // 선반 보기에서 화면을 오른쪽으로 미는 거리 m (패널에 가리지 않게)   // 이보다 많이 끌면 클릭이 아니라 카메라 회전
    [SerializeField] bool showLabels = true;
    [Tooltip("시작하면 전체 보기로 (CameraModeSwitcher는 1인칭 눈높이에서 오빗을 시작한다)")]
    [SerializeField] bool startOverview = true;

    VisualElement root, labelLayer, shelfPanel, levelsHost;
    Label shelfTitle, shelfSub, shelfLoad, shelfStatus;
    Button labelsButton, motionButton, resultsButton;
    VisualElement resultsPanel, stagePanel, skuList, filterRow;
    Label resultsHead, resultsBig;
    VisualElement resultsStats;
    bool showResults = true;
    string gradeFilter;          // null = 전체
    ShelfContents contents;
    MinimapElement minimap;
    readonly List<(Label label, Vector3 world)> worldLabels = new();
    Label shelfLabel;

    SlottingDto[] slotting = Array.Empty<SlottingDto>();
    ItemDto[] items = Array.Empty<ItemDto>();

    Vector2 pressPos;
    bool pressValid;
    int shownSlot = -2;   // 패널에 마지막으로 채운 칸 (-1 = 닫힘)
    bool firstFrame = true;

    static readonly Color InColor = new Color32(0x3D, 0xD6, 0x8C, 0xFF);
    static readonly Color OutColor = new Color32(0x4A, 0x9B, 0xFF, 0xFF);
    // 진열 상자 등급 색 (M_GradeA/B/C와 같은 색)
    public static readonly Color GradeA = new Color32(0xE5, 0x53, 0x3D, 0xFF);
    public static readonly Color GradeB = new Color32(0x4F, 0xC3, 0xA1, 0xFF);
    public static readonly Color GradeC = new Color32(0xC9, 0x9A, 0x5F, 0xFF);
    public static Color GradeColor(string g) => g == "A" ? GradeA : g == "B" ? GradeB : g == "C" ? GradeC : Color.gray;

    // ───────────── 시작 ─────────────

    void OnEnable()
    {
        root = GetComponent<UIDocument>().rootVisualElement.Q("root");
        if (root == null) return;

        BuildLabels();
        BuildShelfPanel();
        BuildLegendAndButtons();
        BuildResultsPanel();
        ShowShelf(-1);
    }

    async void Start()
    {
        try
        {
            var source = new MockDataSource();
            slotting = await source.GetSlotting() ?? slotting;
            var inbound = await source.GetItems("inbound") ?? items;
            if (this == null) return;
            items = inbound;
            shownSlot = -2;   // 데이터가 왔으니 열려 있는 패널 다시 채움
            ApplySlotting();
        }
        catch (Exception e) { Debug.LogException(e); }
    }

    void BuildLabels()
    {
        // 라벨 층은 맨 앞(=맨 아래 그리기)에 넣어 패널이 라벨을 덮도록 한다
        labelLayer = new VisualElement { name = "world-labels", pickingMode = PickingMode.Ignore };
        labelLayer.AddToClassList("world-labels");
        root.Insert(0, labelLayer);

        foreach (var z in CenterLayout.Zones)
            if (z.Kind != CenterLayout.ZoneKind.Conveyor) AddWorldLabel(z.Name, z.Center + Vector3.up * 2.5f, "zone-label", null);
        foreach (var s in CenterLayout.Stages)
            AddWorldLabel($"{s.Number} {s.Title}", s.Position + Vector3.up * 2.2f, "stage-label", s.Outbound ? OutColor : InColor);
        foreach (var (title, pos, outbound) in CenterLayout.Floor2Labels)
            AddWorldLabel(title, pos + Vector3.up * 2.2f, "stage-label", outbound ? OutColor : InColor);

        shelfLabel = new Label { pickingMode = PickingMode.Ignore };
        shelfLabel.AddToClassList("world-label");
        shelfLabel.AddToClassList("shelf-label");
        labelLayer.Add(shelfLabel);
    }

    void AddWorldLabel(string text, Vector3 world, string cls, Color? color)
    {
        var label = new Label(text) { pickingMode = PickingMode.Ignore };
        label.AddToClassList("world-label");
        label.AddToClassList(cls);
        if (color.HasValue) label.style.backgroundColor = color.Value;
        labelLayer.Add(label);
        worldLabels.Add((label, world));
    }

    void BuildShelfPanel()
    {
        shelfPanel = new VisualElement { name = "shelf-panel" };
        shelfPanel.AddToClassList("panel");
        shelfPanel.AddToClassList("shelf-panel");

        var head = new VisualElement();
        head.AddToClassList("panel-head");
        shelfTitle = new Label();
        shelfTitle.AddToClassList("shelf-title");
        var close = new Button(() => Select(-1)) { text = "닫기" };
        close.AddToClassList("small-button");
        head.Add(shelfTitle);
        head.Add(close);
        shelfPanel.Add(head);

        shelfSub = new Label(); shelfSub.AddToClassList("muted"); shelfSub.AddToClassList("wrap");
        shelfLoad = new Label(); shelfLoad.AddToClassList("shelf-load");
        shelfStatus = new Label(); shelfStatus.AddToClassList("shelf-status");
        shelfPanel.Add(shelfSub);
        shelfPanel.Add(shelfLoad);
        shelfPanel.Add(shelfStatus);

        var buttons = new VisualElement();
        buttons.AddToClassList("shelf-buttons");
        buttons.Add(MakeButton("입고 스테이션 호출", () => CallSelected(StorageController.Station.Inbound), "call-button"));
        buttons.Add(MakeButton("피킹 스테이션 호출", () => CallSelected(StorageController.Station.Picking), "call-button"));
        buttons.Add(MakeButton("정면 보기", () => ViewSelected(top: false), "control-button"));
        buttons.Add(MakeButton("위에서 보기", () => ViewSelected(top: true), "control-button"));
        shelfPanel.Add(buttons);

        levelsHost = new ScrollView();
        levelsHost.AddToClassList("levels");
        shelfPanel.Add(levelsHost);

        // 몸통 가운데 빈 칸(spacer) 바로 뒤, 오른쪽 열 앞에 넣는다
        var body = root.Q("body");
        var side = root.Q("side");
        body.Insert(body.IndexOf(side), shelfPanel);
    }

    static Button MakeButton(string text, Action onClick, string cls)
    {
        var b = new Button(onClick) { text = text };
        b.AddToClassList(cls);
        return b;
    }

    void BuildLegendAndButtons()
    {
        var side = root.Q("side");
        var legend = new VisualElement { name = "legend" };
        legend.AddToClassList("panel");
        legend.AddToClassList("legend");
        AddLegend(legend, InColor, "입고 흐름");
        AddLegend(legend, OutColor, "출고 흐름");
        AddLegend(legend, new Color(0.27f, 0.45f, 0.8f), "GTP 선반");
        AddLegend(legend, GradeA, "A등급 물품");
        AddLegend(legend, GradeB, "B등급");
        AddLegend(legend, GradeC, "C등급");
        AddLegend(legend, new Color32(0xF0, 0x8A, 0x24, 0xFF), "AGV");
        AddLegend(legend, new Color32(0xFF, 0xC4, 0x00, 0xFF), "레인·정차 칸·선택");
        side.Insert(0, legend);

        var controls = side.Q(className: "controls");
        labelsButton = MakeButton("", ToggleLabels, "control-button");
        motionButton = MakeButton("", ToggleMotion, "control-button");
        controls.Insert(0, labelsButton);
        controls.Insert(1, motionButton);
        resultsButton = MakeButton("", ToggleResults, "control-button");
        controls.Insert(2, resultsButton);
    }

    // ───────────── 배치 결과 (P10 3단계) ─────────────

    void BuildResultsPanel()
    {
        resultsPanel = new VisualElement { name = "results-panel" };
        resultsPanel.AddToClassList("panel");
        resultsPanel.AddToClassList("results-panel");

        var head = new VisualElement();
        head.AddToClassList("panel-head");
        resultsHead = new Label("배치 결과");
        resultsHead.AddToClassList("panel-title");
        var hint = new Label("mock 엔진 · SKU 누르면 위치 표시");
        hint.AddToClassList("muted");
        // 접기: 제목 줄만 남긴다 (작업 단계 패널의 "접기"와 같음)
        Button collapse = null;
        collapse = MakeButton("접기", () =>
        {
            resultsPanel.ToggleInClassList("collapsed");
            collapse.text = resultsPanel.ClassListContains("collapsed") ? "펼치기" : "접기";
        }, "small-button");
        head.Add(resultsHead);
        head.Add(hint);
        head.Add(collapse);
        resultsPanel.Add(head);

        var detail = new VisualElement();          // 접으면 숨는 부분
        detail.AddToClassList("results-detail");
        resultsPanel.Add(detail);
        resultsBig = new Label("–");
        resultsBig.AddToClassList("results-big");
        detail.Add(resultsBig);
        resultsStats = new VisualElement();
        resultsStats.AddToClassList("results-stats");
        detail.Add(resultsStats);

        filterRow = new VisualElement();
        filterRow.AddToClassList("filter-row");
        foreach (string g in new[] { null, "A", "B", "C" })
        {
            string grade = g;
            var b = MakeButton(g == null ? "전체" : $"{g}등급", () => { gradeFilter = grade; FillSkuList(); }, "filter-button");
            b.userData = grade;
            filterRow.Add(b);
        }
        detail.Add(filterRow);

        skuList = new ScrollView();
        skuList.AddToClassList("sku-list");
        detail.Add(skuList);

        // 몸통 맨 앞(작업 단계 패널 자리)에. 보일 때는 작업 단계 패널을 숨긴다
        var body = root.Q("body");
        stagePanel = root.Q("stage-panel");
        body.Insert(0, resultsPanel);
        ApplyResultsVisibility();
    }

    void ToggleResults()
    {
        showResults = !showResults;
        ApplyResultsVisibility();
    }

    void ApplyResultsVisibility()
    {
        // 인라인 style 대신 클래스: 그래야 루트의 hide-left(왼쪽 패널 끄기)가 USS로 둘 다 숨길 수 있다
        resultsPanel.EnableInClassList("off", !showResults);
        if (stagePanel != null) stagePanel.EnableInClassList("off", showResults);
        if (resultsButton != null) resultsButton.text = showResults ? "작업 단계" : "배치 결과";
    }

    /// <summary>진열·물품 JSON이 오면: 선반 상자, 요약, SKU 목록, 미니맵 점</summary>
    void ApplySlotting()
    {
        var spec = RackSpec.Gtp;
        contents = new ShelfContents(slotting, items, spec, storage != null ? storage.Grid : null);
        if (storage != null) storage.SetContents(contents);
        // 다른 구역 컨트롤러(냉동)도 같은 진열 JSON에서 자기 구역 선반 줄만 받는다
        var others = new List<(StorageController sc, ShelfContents c)>();
        foreach (var sc in FindObjectsByType<StorageController>(FindObjectsSortMode.None))
        {
            if (sc == storage) continue;
            var oc = new ShelfContents(slotting, items, spec, sc.Grid);
            sc.SetContents(oc);
            others.Add((sc, oc));
        }

        var sum = Metrics.SummarizeSlotting(slotting, items, spec);
        int inbound = 0;
        foreach (var it in items) if (it.station == "inbound") inbound++;
        resultsHead.text = $"배치 결과 · 입고 {inbound}종";
        resultsBig.text = $"{sum.VolumeUtil * 100f:0.0}%  선반 부피 활용률";

        resultsStats.Clear();
        AddStat("SKU · 낱개", $"{sum.Skus}종 · {sum.Units}개");
        AddStat("사용 선반", $"{sum.Shelves} / {StorageGrid.SlotCount}개 · 칸 {slotting.Length}개");
        AddStat("단 바닥 점유", $"평균 {sum.FloorUtil * 100f:0}%");
        AddStat("최대 총하중", $"{sum.MaxShelf} {sum.MaxShelfKg:0.#} kg (물품 {RackSpec.MaxGoodsKg:0} + 선반 {RackSpec.ShelfWeightKg:0} 한도)", sum.OverShelves > 0);
        AddStat("단 한도 초과", $"{sum.OverLevels}단 (하중 {spec.LevelsText(true)} kg·높이)", sum.OverLevels > 0);
        AddStat("팔레트 랙", sum.Pallet > 0 ? $"{sum.Pallet}종 (긴 변 {SlottingRules.PalletLongCm:0} cm 초과·{SlottingRules.PalletKg:0} kg 이상)" : "없음");
        AddStat("AGV 이동 평균", $"A등급 {sum.AvgTripA:0.0} m · 전체 {sum.AvgTripAll:0.0} m");
        AddStat("배치 실패", sum.Unplaced > 0 ? $"{sum.Unplaced}종 덜 넣음" : "없음", sum.Unplaced > 0);

        minimap ??= root.Q<MinimapElement>();   // Dashboard가 만든 것 (OnEnable 순서와 무관하게 여기서 찾음)
        if (minimap != null)
        {
            minimap.ShelfMarks.Clear();
            foreach (int slot in contents.Slots) minimap.ShelfMarks.Add((contents.Zone.SlotCenter(slot), GradeColor(contents.GradeOf(slot))));
            foreach (var (sc, oc) in others)
                foreach (int slot in oc.Slots) minimap.ShelfMarks.Add((oc.Zone.SlotCenter(slot), GradeColor(oc.GradeOf(slot))));
            minimap.MarkDirtyRepaint();
        }
        FillSkuList();
    }

    void AddStat(string key, string value, bool bad = false)
    {
        var row = new VisualElement();
        row.AddToClassList("io-row");
        var k = new Label(key);
        k.AddToClassList("stat-key");
        var v = new Label(value);
        v.AddToClassList("io-value");
        v.EnableInClassList("bad-text", bad);
        row.Add(k);
        row.Add(v);
        resultsStats.Add(row);
    }

    void FillSkuList()
    {
        foreach (var b in filterRow.Children()) b.EnableInClassList("selected", (string)b.userData == gradeFilter);
        skuList.Clear();
        if (contents == null) return;
        foreach (var it in items)
        {
            if (it.station != "inbound" || (gradeFilter != null && it.grade != gradeFilter)) continue;
            var shelves = contents.SlotsOf(it.item_id);
            var row = new VisualElement();
            row.AddToClassList("sku-row");
            row.EnableInClassList("selected", storage != null && storage.Marked == it.item_id);

            var grade = new Label(string.IsNullOrEmpty(it.grade) ? "-" : it.grade);
            grade.AddToClassList("grade-chip");
            grade.style.backgroundColor = GradeColor(it.grade);
            var name = new Label(string.IsNullOrEmpty(it.name) ? it.item_id : it.name);
            name.AddToClassList("sku-name");
            string where = shelves.Count == 0 ? "미배치" : shelves.Count == 1 ? StorageGrid.SlotId(shelves[0]) : $"{StorageGrid.SlotId(shelves[0])} 외 {shelves.Count - 1}";
            var info = new Label($"{it.qty}개 · {where}");
            info.AddToClassList("sku-info");
            info.EnableInClassList("bad-text", shelves.Count == 0);
            row.Add(grade);
            row.Add(name);
            row.Add(info);
            string id = it.item_id;
            row.RegisterCallback<ClickEvent>(_ => MarkSku(id));
            skuList.Add(row);
        }
    }

    /// <summary>SKU 위치 표시: 상자를 노랗게, 첫 선반 선택 + 카메라 이동. 같은 SKU를 다시 누르면 해제</summary>
    void MarkSku(string itemId)
    {
        if (storage == null || contents == null) return;
        bool off = storage.Marked == itemId;
        storage.Mark(off ? null : itemId);
        FillSkuList();
        if (off) return;
        var shelves = contents.SlotsOf(itemId);
        if (shelves.Count == 0) return;
        Select(shelves[0]);
        ViewSelected(top: false);
    }

    static void AddLegend(VisualElement legend, Color color, string text)
    {
        var row = new VisualElement();
        row.AddToClassList("legend-row");
        var swatch = new VisualElement();
        swatch.AddToClassList("legend-swatch");
        swatch.style.backgroundColor = color;
        var label = new Label(text);
        label.AddToClassList("legend-text");
        row.Add(swatch);
        row.Add(label);
        legend.Add(row);
    }

    void ToggleLabels() => showLabels = !showLabels;

    void ToggleMotion() { if (storage != null) storage.Ambient = !storage.Ambient; }

    // ───────────── 매 프레임 ─────────────

    void Update()
    {
        if (root == null) return;
        // 모든 Start(카메라 전환기의 오빗 진입 포함)가 끝난 첫 Update에서 전체 보기로
        if (firstFrame)
        {
            firstFrame = false;
            if (startOverview && orbit != null) orbit.FlyTo(CenterLayout.OverviewCameraPos, CenterLayout.OverviewLookAt, 0.01f);
        }
        labelsButton.text = showLabels ? "라벨 끄기" : "라벨 켜기";
        motionButton.text = storage != null && storage.Ambient ? "움직임 멈춤" : "움직임";

        HandleClick();
        if (storage != null && storage.Selected != shownSlot) ShowShelf(storage.Selected);
        if (storage != null && storage.Selected >= 0) RefreshStatus();
    }

    // 카메라가 움직인 뒤 라벨을 놓아야 흔들리지 않는다
    void LateUpdate()
    {
        if (root == null || viewCamera == null) return;
        labelLayer.style.display = showLabels ? DisplayStyle.Flex : DisplayStyle.None;
        if (!showLabels) return;
        // 보는 층의 라벨만 (2층을 볼 땐 1층 라벨이 슬래브 밑, 1층을 볼 땐 2층이 안 그려짐)
        if (floorView == null) floorView = FindAnyObjectByType<FloorView>();
        bool upper = floorView != null && floorView.Upper;
        foreach (var (label, world) in worldLabels)
        {
            if (floorView != null && CenterLayout.IsUpper(world.y - 2.5f) != upper) { label.visible = false; continue; }
            Place(label, world);
        }

        bool hasShelf = storage != null && storage.Selected >= 0;
        shelfLabel.style.display = hasShelf ? DisplayStyle.Flex : DisplayStyle.None;
        if (hasShelf)
        {
            shelfLabel.text = StorageGrid.SlotId(storage.Selected);
            Place(shelfLabel, storage.ShelfPosition(storage.Selected) + Vector3.up * (StorageGrid.RackSize.y + 0.4f));
        }
    }

    /// <summary>월드 점 → 패널 좌표 → 라벨 층 좌표. 카메라 뒤에 있으면 숨김. 라벨 가운데 아래가 그 점에 오도록</summary>
    void Place(Label label, Vector3 world)
    {
        Vector3 vp = viewCamera.WorldToViewportPoint(world);
        bool visible = vp.z > 0.1f && vp.x > -0.1f && vp.x < 1.1f && vp.y > -0.1f && vp.y < 1.1f;
        label.visible = visible;
        if (!visible) return;
        Vector2 panel = RuntimePanelUtils.CameraTransformWorldToPanel(labelLayer.panel, world, viewCamera);
        Vector2 local = labelLayer.WorldToLocal(panel);
        float w = label.resolvedStyle.width, h = label.resolvedStyle.height;
        label.style.left = local.x - (float.IsNaN(w) ? 0f : w / 2f);
        label.style.top = local.y - (float.IsNaN(h) ? 0f : h);
    }

    /// <summary>오빗 모드에서 누른 곳과 뗀 곳이 가까우면 클릭 → 선반 고르기. UI 위에서 누른 건 무시</summary>
    void HandleClick()
    {
        var mouse = Mouse.current;
        if (mouse == null || storage == null || viewCamera == null) return;
        bool orbitMode = switcher == null || switcher.Current == CameraModeSwitcher.Mode.Orbit;

        if (mouse.leftButton.wasPressedThisFrame)
        {
            bool overUi = UnityEngine.EventSystems.EventSystem.current != null
                          && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
            pressValid = orbitMode && !overUi;
            pressPos = mouse.position.ReadValue();
        }
        if (mouse.leftButton.wasReleasedThisFrame && pressValid)
        {
            pressValid = false;
            Vector2 pos = mouse.position.ReadValue();
            if ((pos - pressPos).magnitude > clickSlopPx) return;
            if (floorView == null) floorView = FindAnyObjectByType<FloorView>();
            if (floorView != null && floorView.Upper) return;   // 2층을 보는 중: 1층 선반은 슬래브에 가려 있다
            int slot = storage.Pick(viewCamera.ScreenPointToRay(pos));
            if (slot >= 0) Select(slot);
        }
    }

    // ───────────── 선반 패널 ─────────────

    public void Select(int slot)
    {
        if (storage == null) return;
        storage.Select(slot);
        ShowShelf(slot);
    }

    void ShowShelf(int slot)
    {
        shownSlot = slot;
        shelfPanel.style.display = slot >= 0 ? DisplayStyle.Flex : DisplayStyle.None;
        if (slot < 0) return;

        string id = StorageGrid.SlotId(slot);
        var spec = RackSpec.Gtp;
        var levels = Metrics.ShelfLevels(id, slotting, items, spec);
        float total = Metrics.ShelfTotalKg(levels);
        float toStation = Mathf.Min(StorageGrid.DistanceToStop(slot, CenterLayout.InboundStop),
                                    StorageGrid.DistanceToStop(slot, CenterLayout.PickingStop));

        shelfTitle.text = $"{id} 선반";
        shelfSub.text = $"가까운 스테이션까지 AGV 이동 {toStation:0.0} m · {spec.OuterWidthCm * 10:0}×{spec.OuterDepthCm * 10:0} mm 양면 · {spec.Levels}단 · 레인 쪽 {(StorageGrid.LaneFace(slot) == 0 ? "A" : "B")}면";
        float goods = total - RackSpec.ShelfWeightKg;
        shelfLoad.text = $"물품 {goods:0.#} / {RackSpec.MaxGoodsKg:0} kg · 총하중 {total:0.#} / {AgvSpec.MaxPayloadKg:0} kg (선반 {RackSpec.ShelfWeightKg:0} kg 포함)";
        shelfLoad.EnableInClassList("bad", goods > RackSpec.MaxGoodsKg || total > AgvSpec.MaxPayloadKg);

        levelsHost.Clear();
        for (int k = levels.Length - 1; k >= 0; k--) levelsHost.Add(LevelCard(levels[k], spec));
        RefreshStatus();
    }

    VisualElement LevelCard(Metrics.LevelStat l, RackSpec spec)
    {
        var card = new VisualElement();
        card.AddToClassList("level-card");

        var head = new Label($"{l.Level}단 · 하중 {l.LoadKg:0.#} / {spec.LevelLoadKg(l.Level):0} kg · 최고 높이 {l.MaxHeightCm * 10:0} / {spec.LevelHeightCm(l.Level) * 10:0} mm");
        head.AddToClassList("level-head");
        bool over = Metrics.LevelOver(l, spec);
        card.EnableInClassList("bad", over);
        card.Add(head);

        // 바닥 점유율 막대
        var bar = new VisualElement();
        bar.AddToClassList("bar");
        var fill = new VisualElement();
        fill.AddToClassList("bar-fill");
        fill.style.width = Length.Percent(Mathf.Clamp01(l.FloorRatio) * 100f);
        bar.Add(fill);
        var barText = new Label($"바닥 점유 {l.FloorRatio * 100f:0}%");
        barText.AddToClassList("muted");
        card.Add(bar);
        card.Add(barText);

        var chips = new VisualElement();
        chips.AddToClassList("chips");
        if (l.Items.Count == 0)
        {
            var empty = new Label("비어 있음");
            empty.AddToClassList("muted");
            chips.Add(empty);
        }
        for (int k = 0; k < l.Items.Count; k++)
        {
            string id = l.Items[k];
            ItemDto it = contents?.Item(id);
            var chip = new Label($"{(l.Face[k] == 0 ? "A" : "B")} · {(it != null && !string.IsNullOrEmpty(it.name) ? it.name : id)} ×{l.Qty[k]}");
            chip.AddToClassList("chip");
            bool isMarked = storage != null && storage.Marked == id;
            if (!isMarked && it != null && !string.IsNullOrEmpty(it.grade))   // 인라인 색은 USS .marked보다 강해서 표시 중엔 안 씀
            {
                Color c = GradeColor(it.grade);
                chip.style.backgroundColor = new Color(c.r, c.g, c.b, 0.35f);
            }
            chip.EnableInClassList("marked", storage != null && storage.Marked == id);
            chip.RegisterCallback<ClickEvent>(_ => { MarkSku(id); shownSlot = -2; });
            chips.Add(chip);
        }
        card.Add(chips);
        return card;
    }

    void RefreshStatus()
    {
        int slot = storage.Selected;
        string text = storage.StatusText(slot);
        if (storage.StateOf(slot) == StorageController.ShelfState.Parked && storage.IdleCount() == 0)
            text += " · 쉬는 AGV 없음 (부르면 대기 목록에)";
        shelfStatus.text = text;
    }

    void CallSelected(StorageController.Station station)
    {
        int slot = storage != null ? storage.Selected : -1;
        if (slot < 0) return;
        if (!storage.Call(slot, station))
            shelfStatus.text = storage.StateOf(slot) != StorageController.ShelfState.Parked
                ? "이미 움직이는 선반" : "호출할 수 없음";
    }

    FloorView floorView;

    void ViewSelected(bool top)
    {
        if (storage == null || storage.Selected < 0 || orbit == null) return;
        if (switcher != null && switcher.Current != CameraModeSwitcher.Mode.Orbit) switcher.EnterOrbit();
        Vector3 p = storage.ShelfPosition(storage.Selected);
        Vector3 look = p + Vector3.up * 1f;
        // 정면 = 선반이 드나드는 레인 쪽에서
        float side = Mathf.Sign(StorageGrid.AccessLaneZ(storage.Selected) - p.z);
        if (Mathf.Approximately(side, 0f)) side = 1f;
        Vector3 cam = top ? p + new Vector3(0f, 9f, side * 0.5f) : p + new Vector3(0f, 2f, side * 4.5f);
        // 선반 패널이 화면 가운데~오른쪽을 덮으므로, 화면을 오른쪽으로 밀어 선반이 왼쪽 빈 곳에 보이게
        Vector3 right = Vector3.Cross(Vector3.up, look - cam).normalized;
        Vector3 pan = right * (shelfPanel.style.display.value == DisplayStyle.Flex ? panRight : 0f);
        orbit.FlyTo(cam + pan, look + pan, flyDuration);
    }
}
