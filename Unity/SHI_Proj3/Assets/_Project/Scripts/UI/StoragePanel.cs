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
    [SerializeField] float clickSlopPx = 6f;   // 이보다 많이 끌면 클릭이 아니라 카메라 회전
    [SerializeField] bool showLabels = true;
    [Tooltip("시작하면 전체 보기로 (CameraModeSwitcher는 1인칭 눈높이에서 오빗을 시작한다)")]
    [SerializeField] bool startOverview = true;

    VisualElement root, labelLayer, shelfPanel, levelsHost;
    Label shelfTitle, shelfSub, shelfLoad, shelfStatus;
    Button labelsButton, motionButton;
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

    // ───────────── 시작 ─────────────

    void OnEnable()
    {
        root = GetComponent<UIDocument>().rootVisualElement.Q("root");
        if (root == null) return;

        BuildLabels();
        BuildShelfPanel();
        BuildLegendAndButtons();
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
        AddLegend(legend, new Color32(0xF0, 0x8A, 0x24, 0xFF), "AGV");
        AddLegend(legend, new Color32(0xFF, 0xC4, 0x00, 0xFF), "레인·정차 칸·선택");
        side.Insert(0, legend);

        var controls = side.Q(className: "controls");
        labelsButton = MakeButton("", ToggleLabels, "control-button");
        motionButton = MakeButton("", ToggleMotion, "control-button");
        controls.Insert(0, labelsButton);
        controls.Insert(1, motionButton);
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
        foreach (var (label, world) in worldLabels) Place(label, world);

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
        var spec = RackSpec.Artifact;
        var levels = Metrics.ShelfLevels(id, slotting, items, spec);
        float total = Metrics.ShelfTotalKg(levels);
        float toStation = Mathf.Min(StorageGrid.DistanceToStop(slot, CenterLayout.InboundStop),
                                    StorageGrid.DistanceToStop(slot, CenterLayout.PickingStop));

        shelfTitle.text = $"{id} 선반";
        shelfSub.text = $"가까운 스테이션까지 AGV 이동 {toStation:0.0} m · {spec.InnerWidthCm * 10:0}×{spec.InnerDepthCm * 10:0} mm · {spec.Levels}단";
        shelfLoad.text = $"총하중 {total:0.#} / {AgvSpec.MaxPayloadKg:0} kg (선반 무게 {RackSpec.ShelfWeightKg:0} kg 포함)";
        shelfLoad.EnableInClassList("bad", total > AgvSpec.MaxPayloadKg);

        levelsHost.Clear();
        for (int k = levels.Length - 1; k >= 0; k--) levelsHost.Add(LevelCard(levels[k], spec));
        RefreshStatus();
    }

    VisualElement LevelCard(Metrics.LevelStat l, RackSpec spec)
    {
        var card = new VisualElement();
        card.AddToClassList("level-card");

        var head = new Label($"{l.Level}단 · 하중 {l.LoadKg:0.#} / {RackSpec.MaxLevelLoadKg:0} kg · 최고 높이 {l.MaxHeightCm * 10:0} / {spec.LevelHeightCm * 10:0} mm");
        head.AddToClassList("level-head");
        bool over = l.LoadKg > RackSpec.MaxLevelLoadKg || l.MaxHeightCm > spec.LevelHeightCm;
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
        foreach (string item in l.Items)
        {
            var chip = new Label(item);
            chip.AddToClassList("chip");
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
            text += " · 쉬는 AGV 없음";
        shelfStatus.text = text;
    }

    void CallSelected(StorageController.Station station)
    {
        int slot = storage != null ? storage.Selected : -1;
        if (slot < 0) return;
        if (!storage.Call(slot, station))
            shelfStatus.text = storage.StateOf(slot) != StorageController.ShelfState.Parked
                ? "이미 움직이는 선반" : "쉬는 AGV가 없음 (잠시 뒤 다시)";
    }

    void ViewSelected(bool top)
    {
        if (storage == null || storage.Selected < 0 || orbit == null) return;
        if (switcher != null && switcher.Current != CameraModeSwitcher.Mode.Orbit) switcher.EnterOrbit();
        Vector3 p = storage.ShelfPosition(storage.Selected);
        Vector3 look = p + Vector3.up * 1f;
        // 정면 = 선반이 드나드는 레인 쪽에서
        float side = Mathf.Sign(StorageGrid.AccessLaneZ(storage.Selected) - p.z);
        if (Mathf.Approximately(side, 0f)) side = 1f;
        Vector3 cam = top ? p + new Vector3(0f, 9f, side * 0.5f) : p + new Vector3(0f, 1.8f, side * 4f);
        orbit.FlyTo(cam, look, flyDuration);
    }
}
