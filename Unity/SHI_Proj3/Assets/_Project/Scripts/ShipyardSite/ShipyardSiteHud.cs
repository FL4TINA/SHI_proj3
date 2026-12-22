using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 가상 조선소 화면 (IMGUI, 한글은 UiFont):
///  - 공정 이름표: 공장 위 공중에 번호 + 이름, 가까우면 공장 안 구역(절단·가공 등) 이름표도
///  - 왼쪽 버튼 / 숫자키: 0 전체 보기, 1 ~ 7 공정으로 이동 (오빗이면 날아가고, 1인칭이면 그 공정 앞으로 순간이동)
///  - 오른쪽 패널: 고른 공정(1인칭이면 지금 서 있는 공정)의 설명·입력·출력과 공정 흐름
///  - 지붕: 1인칭에서는 보이고, 오빗에서는 숨겨 공장 안이 보이게 (R로 바꿈)
///  - 날씨 버튼 (W로 차례로 바꿈): 맑음·흐림·비·안개·눈, 달력 = 날짜마다 거제 실제 기록 (SiteWeather). 비·눈이면 야외 작업 정지 (v1.2: 공장 안은 계속)
///  - 위 달력 (C로 켜고 끔): 이번 달 날짜마다 날씨 색, 오늘 테두리, 계절(장마·태풍철·겨울)
///  - 위 가운데: 시뮬레이션 시각·속도(Space 멈춤, [ ] 느리게·빠르게)·흐름 숫자. 가까운 블록 위에 블록 번호
///  - 왼쪽 아래 지표 패널 (M으로 켜고 끔): 적치율 그래프, 트랜스포터 거리·가동률, 대기·리드타임·반출 지연,
///    칸 고르기 규칙 버튼(누르면 처음부터 다시) + 규칙별 비교 표. 값은 모두 SiteMetrics에서
/// </summary>
public class ShipyardSiteHud : MonoBehaviour
{
    [SerializeField] OrbitCamera orbit;
    [SerializeField] CameraModeSwitcher switcher;
    [SerializeField] CharacterController player;
    [SerializeField] ShipyardSim sim;   // 비우면 같은 오브젝트에서 찾음
    [SerializeField] float flyDuration = 2f;

    [Header("전체 보기 (남쪽 위에서 북쪽 바다를 보며)")]
    [SerializeField] Vector3 overviewLook = new(35f, 0f, 190f);
    [SerializeField, Range(10f, 85f)] float overviewPitch = 50f;
    [SerializeField] float overviewDistance = 640f;

    [Header("공정 보기")]
    [SerializeField, Range(10f, 85f)] float stationPitch = 42f;
    [SerializeField] float stationYaw = 20f;

    [Header("이름표")]
    [Tooltip("공장 안 구역 이름표를 보여 줄 카메라 거리 (m)")]
    [SerializeField] float subLabelDistance = 280f;
    [Tooltip("블록 번호를 보여 줄 카메라 거리 (m)")]
    [SerializeField] float blockLabelDistance = 110f;

    static readonly float[] Speeds = { 0f, 1f, 5f, 20f, 60f, 300f, 1800f, 3600f };   // 2026-12-16: 도장 블록당 평균 5일 → 1800 · 3600배 추가 (하루 48초 · 24초)
    // 패널 켜고 끄기 (HudPanels, 오른쪽 위 「화면」 메뉴 · U). 지표 M · 달력 C 키도 같은 값을 바꾼다
    public const string PMenu = "site.menu", PTime = "site.time", PCalendar = "site.calendar", PStation = "site.station",
                        PMetrics = "site.metrics", PLabels = "site.labels", PHelp = "site.help", PLegend = "site.legend";
    const string WRight = "site.right";   // 오른쪽 공정 · 블록 패널 창 (끈 자리를 함께 씀)
    static bool showMetrics { get => HudPanels.On(PMetrics); set => HudPanels.Set(PMetrics, value); }
    static bool showCalendar { get => HudPanels.On(PCalendar); set => HudPanels.Set(PCalendar, value); }

    static ShipyardSiteHud()
    {
        const string g = "조선소 화면";
        HudPanels.Register(PMenu, "왼쪽 메뉴 · 날씨 버튼", g);
        HudPanels.Register(PTime, "위 시각 · 속도 막대", g);
        HudPanels.Register(PCalendar, "날씨 달력 (C)", g);
        HudPanels.Register(PStation, "오른쪽 공정 설명", g);
        HudPanels.Register(PMetrics, "왼쪽 아래 지표 (M)", g);
        HudPanels.Register(PLabels, "공정 · 블록 이름표", g);
        HudPanels.Register(PHelp, "아래 조작 도움말", g);
        HudPanels.Register(PLegend, "바닥 화살표 범례", g);
    }

    float buttonsBottom = 300f;       // 왼쪽 버튼 아래 끝 (지표 패널을 그 밑에서 시작)
    // 2026-12-22: 패널을 줄이고 창처럼 (HudWindow: 머리줄 끌기 · X 닫기)
    const float MenuW = 150f, Gap = 8f;
    float MenuRight => 12f + MenuW + Gap;                           // 왼쪽 메뉴 오른쪽 끝 (시각 막대 · 범례 기본 자리)
    Rect simBarBox = new(170f, 10f, 480f, 64f);                    // 지난번 그린 시각 막대 (달력 · 지표 기본 자리)
    Rect metricsBox;                                               // 지난번 그린 지표 패널 (달력이 비킬 자리)
    SiteStation fpDismissed;   // 1인칭에서 X로 닫은 공정 패널 (다른 공정에 들어가면 다시 뜸)
    GUIStyle head;

    SiteStation selected;
    bool rightPanel;               // 오른쪽 패널(공정 · 블록)이 떠 있나 → 위 시각 막대 폭
    SiteBlockInfo pickedBlock;     // 2026-12-15: 클릭한 블록 (크기 · 높이 · 무게 패널)
    Vector2 pressPos; bool pressed;
    bool roofsInOrbit;
    int roofLayer = -1;
    Camera cam;
    SiteWeather weather;
    GUIStyle title, body, label, subLabel, button, small, panelBox, blockLabel, speedButton, calendarDay;

    void Start()
    {
        roofLayer = LayerMask.NameToLayer(ShipyardSiteBuilder.RoofLayerName);
        if (sim == null) sim = GetComponent<ShipyardSim>();
        weather = GetComponent<SiteWeather>();
        if (weather == null) weather = gameObject.AddComponent<SiteWeather>();
        StartCoroutine(ShowOverviewNextFrame());
    }

    /// <summary>CameraModeSwitcher.Start가 오빗으로 들어가며 가까운 시점으로 날기 시작하므로, 한 프레임 뒤에 전체 보기로 덮어쓴다</summary>
    IEnumerator ShowOverviewNextFrame()
    {
        yield return null;
        Overview(0.05f);
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.digit0Key.wasPressedThisFrame) Overview(flyDuration);
        for (int i = 0; i < ShipyardSiteLayout.Stations.Length && i < 9; i++)
            if (kb[Key.Digit1 + i].wasPressedThisFrame) Go(ShipyardSiteLayout.Stations[i]);
        if (kb.rKey.wasPressedThisFrame) roofsInOrbit = !roofsInOrbit;
        if (kb.mKey.wasPressedThisFrame) showMetrics = !showMetrics;
        if (kb.cKey.wasPressedThisFrame) showCalendar = !showCalendar;
        if (kb.wKey.wasPressedThisFrame && !IsFirstPerson && weather != null)   // 1인칭에서는 W가 걷기
        {
            if (weather.Calendar) weather.Set(SiteWeather.Kind.Clear);
            else if (weather.Current == SiteWeather.Kind.Snow) weather.SetCalendar();
            else weather.Set(weather.Current + 1);
        }
        if (sim != null)
        {
            // 1인칭에서 Space는 점프라서 멈춤은 오빗에서만
            if (kb.spaceKey.wasPressedThisFrame && !IsFirstPerson) TogglePause();
            if (kb.leftBracketKey.wasPressedThisFrame) StepSpeed(-1);
            if (kb.rightBracketKey.wasPressedThisFrame) StepSpeed(+1);
        }
    }

    void LateUpdate()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null || roofLayer < 0) return;
        // 2026-12-15: 웹(WebGL)은 깊이 정밀도가 낮아 멀리서 도로 · 바닥이 깨져 보임 → 높이 볼수록 near를 키움 (1인칭 0.3 m)
        cam.nearClipPlane = IsFirstPerson ? 0.3f : Mathf.Clamp(cam.transform.position.y * 0.02f, 0.3f, 8f);
        bool show = IsFirstPerson || roofsInOrbit;
        int bit = 1 << roofLayer;
        cam.cullingMask = show ? cam.cullingMask | bit : cam.cullingMask & ~bit;
    }

    float lastSpeed = 5f;

    void TogglePause()
    {
        if (sim.Speed > 0f) { lastSpeed = sim.Speed; sim.Speed = 0f; }
        else sim.Speed = lastSpeed;
    }

    void StepSpeed(int dir)
    {
        int i = System.Array.IndexOf(Speeds, sim.Speed);
        if (i < 0) i = 2;
        sim.Speed = Speeds[Mathf.Clamp(i + dir, 0, Speeds.Length - 1)];
    }

    bool IsFirstPerson => switcher != null && switcher.Current == CameraModeSwitcher.Mode.FirstPerson;

    // ───────────────────────── 이동 ─────────────────────────

    void Overview(float duration)
    {
        selected = null;
        if (IsFirstPerson) switcher.EnterOrbit();
        orbit.FlyTo(OrbitPose(overviewLook, 0f, overviewPitch, overviewDistance), overviewLook, duration);
    }

    void Go(SiteStation s)
    {
        selected = s;
        pickedBlock = null;
        if (IsFirstPerson)
        {
            // CharacterController는 켜진 채로 위치를 바꾸면 다음 Move에서 원래 자리로 되돌아가므로 잠깐 끈다
            player.enabled = false;
            player.transform.SetPositionAndRotation(s.WalkPoint, Quaternion.Euler(0f, s.WalkYaw, 0f));
            player.enabled = true;
            return;
        }
        float dist = Mathf.Max(s.Area.width, s.Area.height) * 1.15f + 30f;
        Vector3 look = s.Center + Vector3.up * s.Height * 0.3f;
        orbit.FlyTo(OrbitPose(look, stationYaw, stationPitch, dist), look, flyDuration);
    }

    /// <summary>look을 yaw·pitch 방향에서 dist만큼 떨어져 보는 카메라 위치 (OrbitCamera와 같은 식)</summary>
    static Vector3 OrbitPose(Vector3 look, float yaw, float pitch, float dist)
        => look - Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward * dist;

    // ───────────────────────── 화면 ─────────────────────────

    void OnGUI()
    {
        UiFont.Apply();
        if (title == null) MakeStyles();
        if (cam == null) return;

        if (HudPanels.On(PLabels)) DrawLabels();

        // 1인칭이면 지금 서 있는 공정, 오빗이면 고른 공정
        SiteStation panel = IsFirstPerson ? ShipyardSiteLayout.StationAt(player.transform.position, 12f) : selected;

        if (HudPanels.On(PMenu)) DrawMenu();
        else buttonsBottom = 12f;   // 메뉴를 끄면 지표 패널이 위로 올라감

        if (panel != fpDismissed) fpDismissed = null;
        bool stationShown = panel != null && HudPanels.On(PStation) && panel != fpDismissed;
        rightPanel = pickedBlock != null || stationShown;
        if (pickedBlock != null) DrawBlockPanel(pickedBlock);   // 클릭해서 고른 것이라 「화면」 켜고 끄기와 상관없이 보임
        else if (stationShown) DrawPanel(panel);
        if (sim != null && sim.Ready)
        {
            DrawSimBar();
            if (showMetrics) DrawMetrics();
        }

        // 지표 패널이 메뉴 옆 기본 자리에 뜨면 화살표 범례와 겹침 (둘 중 하나를 옮겼으면 그대로 그림)
        bool legendHidden = showMetrics && metricsBeside && !HudWindow.Moved(PMetrics) && !HudWindow.Moved(PLegend);
        if (HudPanels.On(PLegend) && !IsFirstPerson && !legendHidden) DrawFlowLegend();
        DrawHoverTip();
        HandleWorldClick();

        if (!HudPanels.On(PHelp)) return;
        string help = IsFirstPerson
            ? "WASD 이동 · Shift 달리기 · Space 점프 · 화면 클릭 = 시선 고정 · Esc = 커서 풀기 · 1 ~ 8 공정으로 순간이동"
            : "블록 클릭 = 정보 · 드래그 = 회전 · 휠 = 확대 · 우클릭 드래그 = 이동 · 0 ~ 8 = 시점 · Space = 멈춤 · [ ] = 속도 · M = 지표 · U = 화면";
        GUI.Label(new Rect(12, Screen.height - 22, Screen.width - 24, 20), help, small);
    }

    // ───────────────────────── 창 (2026-12-22) ─────────────────────────

    /// <summary>
    /// GUILayout 패널을 창으로 시작: def = 기본 자리 · 최대 크기 (배경 상자는 내용 높이만큼). 머리줄에 제목.
    /// X를 눌렀으면 false (그리지 않음, 닫기는 부른 쪽에서)
    /// </summary>
    bool BeginWin(string key, Rect def, string titleText, out Rect area)
    {
        area = HudWindow.Place(key, def);
        if (HudWindow.Handle(key, area)) return false;
        GUILayout.BeginArea(area);
        GUILayout.BeginVertical(panelBox);
        GUILayout.Label(titleText, head, GUILayout.Width(area.width - 46f));   // 오른쪽 X 자리 비움
        return true;
    }

    /// <summary>BeginWin 짝. 실제로 그린 상자(화면 좌표)를 돌려줌 (Repaint 때만 정확)</summary>
    Rect EndWin(string key, Rect area)
    {
        GUILayout.EndVertical();
        Rect box = GUILayoutUtility.GetLastRect();
        GUILayout.EndArea();
        box.position += area.position;
        box.width = Mathf.Min(box.width, area.width);   // 내용이 넓으면 영역 밖은 잘리므로, X는 영역 오른쪽 끝(누름 판정과 같은 자리)에
        HudWindow.End(key, box);
        return box;
    }

    /// <summary>왼쪽 메뉴: 공정 이동 · 1인칭 · 지붕 · 지표 · 날씨 버튼</summary>
    void DrawMenu()
    {
        if (!BeginWin(PMenu, new Rect(12, 12, MenuW, Screen.height - 24), "가상 조선소", out var area)) { HudPanels.Set(PMenu, false); buttonsBottom = 12f; return; }
        if (GUILayout.Button("0  전체 보기", button)) Overview(flyDuration);
        foreach (var s in ShipyardSiteLayout.Stations)
            if (GUILayout.Button($"{s.No}  {s.Name}", button)) Go(s);
        GUILayout.Space(4);
        if (GUILayout.Button(IsFirstPerson ? "오빗 보기 (Tab)" : "1인칭 걷기 (Tab)", button)) switcher.Toggle();
        if (!IsFirstPerson && GUILayout.Button(roofsInOrbit ? "지붕 숨기기 (R)" : "지붕 보이기 (R)", button)) roofsInOrbit = !roofsInOrbit;
        if (sim != null && GUILayout.Button(showMetrics ? "지표 숨기기 (M)" : "지표 보기 (M)", button)) showMetrics = !showMetrics;
        if (weather != null) DrawWeatherButtons();
        var box = EndWin(PMenu, area);
        if (Event.current.type == EventType.Repaint) buttonsBottom = HudWindow.Moved(PMenu) ? 12f : box.yMax;   // 메뉴를 옮겼으면 지표는 맨 위부터
    }

    /// <summary>
    /// 바닥 흐름 화살표 색 범례 (단계마다 색, 2026-12-15): 아래 도움말 줄 바로 위에 한 줄.
    /// 웹 페이지 화면(960 × 600)에서는 왼쪽 메뉴 아래가 잘리므로 메뉴 오른쪽 아래에 둔다
    /// </summary>
    GUIStyle legendStyle;

    void DrawFlowLegend()
    {
        // 세 줄 (웹 화면이 작아도 오른쪽 패널과 안 겹치게): 단계 두 개씩. 줄바꿈 끈 스타일로 크기를 재서 잘리지 않게
        if (legendStyle == null) legendStyle = new GUIStyle(small) { wordWrap = false, richText = true };
        var sb = new System.Text.StringBuilder();
        var st = ShipyardSiteLayout.FlowStages;
        for (int i = 0; i < st.Length; i++)
            sb.Append((i == 0 ? "" : i % 2 == 0 ? "\n" : "   ") + $"<color=#{ColorUtility.ToHtmlStringRGB(st[i].Color)}>■■</color> {st[i].Name}");
        var content = new GUIContent(sb.ToString());
        Vector2 size = legendStyle.CalcSize(content);
        float w = Mathf.Max(size.x + 16f, 120f), h = HudWindow.HeaderH + size.y + 8f;
        float lx = HudPanels.On(PMenu) && !HudWindow.Moved(PMenu) ? MenuRight : 12f;
        var r = HudWindow.Place(PLegend, new Rect(lx, Screen.height - 26f - h, w, h));
        if (HudWindow.Handle(PLegend, r)) { HudPanels.Set(PLegend, false); return; }
        GUI.Box(r, GUIContent.none, panelBox);
        GUI.Label(new Rect(r.x + 8f, r.y + 2f, w - 30f, 18f), "바닥 화살표", head);
        GUI.Label(new Rect(r.x + 8f, r.y + HudWindow.HeaderH, size.x + 4f, size.y), content, legendStyle);
        HudWindow.End(PLegend, r);
    }

    /// <summary>날씨 버튼: 맑음 흐림 / 비 안개 / 눈 + 달력(실제 기록)</summary>
    void DrawWeatherButtons()
    {
        GUILayout.Space(4);
        GUILayout.BeginVertical();
        GUILayout.Label($"<b>날씨: {SiteWeather.Names[(int)weather.Current]}" + (weather.Calendar ? " (달력)" : "") + (IsFirstPerson ? "" : "  · W") + "</b>", small);
        for (int row = 0; row < 3; row++)
        {
            GUILayout.BeginHorizontal();
            for (int i = row * 2; i < row * 2 + 2 && i < SiteWeather.Names.Length; i++)
            {
                bool on = !weather.Calendar && (int)weather.Current == i;
                if (GUILayout.Toggle(on, SiteWeather.Names[i], speedButton) && !on) weather.Set((SiteWeather.Kind)i);
            }
            if (row == 2 && GUILayout.Toggle(weather.Calendar, "달력", speedButton) && !weather.Calendar) weather.SetCalendar();
            GUILayout.EndHorizontal();
        }
        GUILayout.Label("<color=#BBBBBB>비·눈 = 야외 작업 정지 (공장 안은 계속) · 달력 = 거제 실제 기록</color>", small);
        GUILayout.EndVertical();
    }

    // 달력 칸 색: 맑음·흐림·비·안개·눈
    static readonly Color[] WeatherColors =
    {
        new(0.95f, 0.78f, 0.25f), new(0.6f, 0.63f, 0.67f), new(0.27f, 0.52f, 0.85f), new(0.82f, 0.83f, 0.85f), new(0.93f, 0.96f, 1f),
    };
    static readonly string[] WeekDays = { "일", "월", "화", "수", "목", "금", "토" };

    /// <summary>위 달력: 시간 막대 아래. 이번 달 날짜마다 날씨 색, 오늘은 흰 테두리, 지난 날은 흐리게. 제목에 날짜·계절</summary>
    void DrawCalendar(Rect simBar)
    {
        if (!showCalendar || weather == null) return;
        var today = weather.Today;
        var first = new System.DateTime(today.Year, today.Month, 1);
        int days = System.DateTime.DaysInMonth(today.Year, today.Month);
        int lead = (int)first.DayOfWeek;
        int rows = (lead + days + 6) / 7;
        const float cw = 24f, ch = 16f;
        float w = cw * 7 + 16f, h = 40f + 16f + rows * (ch + 2f) + 18f;
        var def = new Rect(simBar.x, simBar.yMax + 6f, w, h);
        // 지표 패널이 메뉴 옆(시각 막대 아래) 기본 자리면 그 오른쪽으로 비킴
        if (showMetrics && metricsBeside && !HudWindow.Moved(PMetrics)) def.x = Mathf.Max(def.x, metricsBox.xMax + Gap);
        if (def.x + w > Screen.width - 12f) def.x = Screen.width - 12f - w;
        var cr = HudWindow.Place(PCalendar, def);
        if (HudWindow.Handle(PCalendar, cr)) { showCalendar = false; return; }
        float x = cr.x, y = cr.y;
        GUI.Box(cr, GUIContent.none, panelBox);
        string season = SiteWeather.Season(today);
        GUI.Label(new Rect(x + 8, y + 2, w - 34, 18), $"<b>{today:yyyy-MM-dd} ({WeekDays[(int)today.DayOfWeek]})</b> {season}", small);
        var kind = SiteWeather.DayWeather(today);
        GUI.Label(new Rect(x + 8, y + 20, w - 16, 18),
            $"오늘 {SiteWeather.Names[(int)weather.Current]}" + (weather.Calendar ? "" : $" (기록 {SiteWeather.Names[(int)kind]})") +
            (SiteWeather.StopsWork(weather.Current) ? " · <color=#FFB74D>야외 작업 정지</color>" : ""), small);
        float gy = y + 40f;
        for (int i = 0; i < 7; i++)
            GUI.Label(new Rect(x + 8 + i * cw, gy, cw, 16), $"<color={(i == 0 ? "#FF8A80" : "#BBBBBB")}>{WeekDays[i]}</color>", small);
        gy += 16f;
        var old = GUI.color;
        for (int d = 1; d <= days; d++)
        {
            int cell = lead + d - 1;
            var r = new Rect(x + 8 + (cell % 7) * cw, gy + (cell / 7) * (ch + 2f), cw - 2f, ch);
            var date = new System.DateTime(today.Year, today.Month, d);
            var c = WeatherColors[(int)SiteWeather.DayWeather(date)];
            if (date < today.Date) c = Color.Lerp(c, new Color(0.2f, 0.2f, 0.2f), 0.55f);
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            if (date == today.Date)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(r.x - 2, r.y - 2, r.width + 4, 2), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(r.x - 2, r.yMax, r.width + 4, 2), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(r.x - 2, r.y, 2, r.height), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(r.xMax, r.y, 2, r.height), Texture2D.whiteTexture);
            }
            GUI.color = old;
            bool dark = c.grayscale > 0.6f;
            GUI.Label(r, $"<color={(dark ? "#222222" : "#FFFFFF")}>{(SiteWeather.IsRecorded(date) ? "" : "*")}{d}</color>", calendarDay);
        }
        GUI.color = old;
        float ly = gy + rows * (ch + 2f) + 2f;
        GUI.Label(new Rect(x + 8, ly, w - 16, 16), "<color=#F2C640>■</color>맑음 <color=#9AA1AB>■</color>흐림 <color=#4585D9>■</color>비 <color=#EEF5FF>■</color>눈 · C", small);
        HudWindow.End(PCalendar, cr);
    }

    void DrawLabels()
    {
        foreach (var s in ShipyardSiteLayout.Stations)
        {
            // 1인칭에서는 공정 이름표가 벽·지붕 너머로 비쳐 헷갈리므로 안 그린다 (오른쪽 패널이 지금 공정을 알려 줌)
            Vector3 top = s.Center + Vector3.up * (s.Height + 10f);
            if (!IsFirstPerson)
            {
                // 2026-12-21 사용자 요청: 이름과 가로 × 세로 · 넓이가 위에서 보면 겹쳐서, 넓이 줄은 화면에서 이름 바로 아래에 붙임
                float h = Tag(top, $"{s.No}  {s.Name}", label, 2000f);
                if (s.Role == SiteRole.Yard && h > 0f)   // 야적장 가로 × 세로 · 넓이 (2026-12-14 사용자 요청)
                    Tag(top, $"가로 {s.Area.width:0} m × 세로 {s.Area.height:0} m · {s.Area.width * s.Area.height:N0} m²", subLabel, 2000f, h / 2f + 2f);
            }
            foreach (var sub in s.SubAreas)
                Tag(new Vector3(sub.At.x, 4f, sub.At.y), sub.Name, subLabel, subLabelDistance);
        }
        if (!IsFirstPerson)
        {
            foreach (var f in ShipyardSiteLayout.Facilities)
                Tag(new Vector3(f.Area.center.x, f.Height + 6f, f.Area.center.y), f.Name, subLabel, 2000f);
            foreach (var b in ShipyardSiteLayout.BikeParking)
                Tag(new Vector3(b.center.x, 6f, b.center.y), "자전거·오토바이 주차장", subLabel, 2000f);
        }
        if (sim != null)
            foreach (var b in sim.Blocks)
                if (b.Go != null) Tag(b.T.position + Vector3.up * (b.Height + 2.5f), b.Id, blockLabel, blockLabelDistance);
    }

    /// <summary>월드 점을 화면에 투영해 이름표를 그린다. 카메라 뒤이거나 maxDistance보다 멀면 안 그림</summary>
    /// <summary>world 자리에 이름표 (dy: 화면에서 아래로 더 내림, px, 위 끝 기준). 그린 높이를 돌려줌 (안 그렸으면 0)</summary>
    float Tag(Vector3 world, string text, GUIStyle style, float maxDistance, float dy = 0f)
    {
        Vector3 p = cam.WorldToScreenPoint(world);
        if (p.z <= 0f || p.z > maxDistance) return 0f;
        Vector2 size = style.CalcSize(new GUIContent(text));
        // 화면 좌표는 아래가 0, GUI 좌표는 위가 0
        float y = dy > 0f ? Screen.height - p.y + dy : Screen.height - p.y - size.y / 2;
        var r = new Rect(p.x - size.x / 2, y, size.x, size.y);
        if (r.xMax < 0 || r.x > Screen.width || r.yMax < 0 || r.y > Screen.height) return 0f;
        GUI.Label(r, text, style);
        return size.y;
    }

    // ───────────────────────── 블록 클릭 (2026-12-15) ─────────────────────────

    /// <summary>
    /// 화면(버튼 · 패널이 아닌 곳)을 클릭하면 그 자리의 블록을 고른다. 끌면(드래그 = 카메라 회전) 고르지 않는다.
    /// GUI 버튼이 먼저 눌림을 가져가므로 여기까지 온 눌림은 장면을 누른 것. 빈 곳을 누르면 선택 해제
    /// </summary>
    void HandleWorldClick()
    {
        var e = Event.current;
        if (e.button != 0) return;
        if (e.type == EventType.MouseDown) { pressPos = e.mousePosition; pressed = true; return; }
        if (e.type != EventType.MouseUp || !pressed) return;
        pressed = false;
        if ((e.mousePosition - pressPos).magnitude > 6f) return;   // 드래그
        // 1인칭에서 시선이 잠겨 있으면 화면 가운데(조준점)로 고른다
        Vector2 sp = Cursor.lockState == CursorLockMode.Locked
            ? new Vector2(Screen.width / 2f, Screen.height / 2f)
            : new Vector2(e.mousePosition.x, Screen.height - e.mousePosition.y);
        pickedBlock = PickBlock(cam.ScreenPointToRay(sp));
        if (pickedBlock != null) selected = null;
    }

    /// <summary>광선에 가장 먼저 맞는 블록. 블록마다 바닥 가운데가 원점인 상자(폭 × 높이 × 길이)로 본다 (콜라이더 없이 계산)</summary>
    static SiteBlockInfo PickBlock(Ray ray)
    {
        SiteBlockInfo best = null;
        float bestD = float.MaxValue;
        foreach (var b in FindObjectsByType<SiteBlockInfo>())
        {
            if (b.HeightM <= 0f || !b.gameObject.activeInHierarchy) continue;
            var t = b.transform;
            var local = new Ray(t.InverseTransformPoint(ray.origin), t.InverseTransformDirection(ray.direction));
            var box = new Bounds(new Vector3(0f, b.HeightM / 2f, 0f), new Vector3(b.WidthM, b.HeightM, b.LengthM));
            if (!box.IntersectRay(local, out float d)) continue;
            float wd = (t.TransformPoint(local.GetPoint(d)) - ray.origin).magnitude;   // 크기 배율이 있어도 월드 거리로 비교
            if (wd < bestD) { bestD = wd; best = b; }
        }
        return best;
    }

    static string SizeClassText(SiteBlockInfo b) =>
        b.SizeCode == "GRAND" || b.LengthM <= 0f ? "?" : BlockCatalog.SizeClassNames[BlockCatalog.SizeClass(b.LengthM * b.WidthM)];

    void DrawBlockPanel(SiteBlockInfo b)
    {
        var sb = sim != null ? sim.Blocks.Find(x => x.Go == b.gameObject) : null;
        // 고른 블록 위에 노란 이름표
        Tag(b.transform.position + Vector3.up * (b.HeightM + 4f), "▼ " + b.Id, title, 2000f);
        float w = Mathf.Min(260f, Screen.width * 0.3f);
        if (!BeginWin(WRight, new Rect(Screen.width - w - 12, 40, w, Screen.height - 88), $"블록 {b.Id}", out var area)) { pickedBlock = null; return; }
        // 마스터 명세 2026-12-21판: 크기 코드 · 모양 없음 (모두 밑면이 평평한 직육면체). 등급 = 바닥 넓이 180 · 300 m² 기준
        GUILayout.Label($"크기 등급  <b>{SizeClassText(b)} 블록</b>{(BlockCatalog.FitsNarrowYard(Mathf.Min(b.LengthM, b.WidthM)) ? "" : " · 폭 14 m 초과 (동쪽 2 · 임시만)")}", body);
        GUILayout.Space(4);
        GUILayout.Label($"길이 × 폭  <b>{b.LengthM:0.#} × {b.WidthM:0.#} m</b>  (바닥 {b.LengthM * b.WidthM:0} m²)", body);
        GUILayout.Label($"높이  <b>{b.HeightM:0.0} m</b>", body);
        GUILayout.Label($"무게  <b>{b.WeightT:0.#} t</b>", body);
        // 맡을 트랜스포터 (2026-12-15: v1.2 150 · 300 · 400 t급, 넘으면 합동 운반)
        float need = b.WeightT, fit = float.MaxValue;
        foreach (float c in ShipyardSiteLayout.TransporterCapacityT) if (c >= need && c < fit) fit = c;
        GUILayout.Label(fit < float.MaxValue ? $"운반  {fit:0} t급 트랜스포터" : "운반  트랜스포터 2대 이상 합동", small);
        GUILayout.Space(4);
        if (sb != null && !string.IsNullOrEmpty(sb.State)) GUILayout.Label($"지금  {sb.State}", small);
        string slot = b.NearestYardSlot();
        if (slot != null) GUILayout.Label($"칸  {slot}", small);
        GUILayout.Label("다른 블록을 누르면 바뀜 · 빈 곳을 누르면 닫힘", small);
        EndWin(WRight, area);
    }

    void DrawPanel(SiteStation s)
    {
        float w = Mathf.Min(290f, Screen.width * 0.3f);
        // 영역은 화면 높이만큼 잡고, 배경 상자는 내용 높이만큼만 (BeginVertical이 내용에 맞춰 늘어남). 위 40: 「화면」 버튼 자리
        // X: 오빗이면 선택 해제, 1인칭이면 이 공정에 있는 동안만 닫음
        if (!BeginWin(WRight, new Rect(Screen.width - w - 12, 40, w, Screen.height - 88), $"{s.No}  {s.Name}", out var area))
        { if (IsFirstPerson) fpDismissed = s; else selected = null; return; }
        GUILayout.Label(s.Desc, body);
        GUILayout.Space(4);
        GUILayout.Label($"입력  {s.Input}", body);
        GUILayout.Label($"출력  {s.Output}", body);
        if (s.SubAreas.Length > 0)
        {
            var names = new string[s.SubAreas.Length];
            for (int i = 0; i < names.Length; i++) names[i] = s.SubAreas[i].Name;
            GUILayout.Label("안 구역  " + string.Join(" → ", names), body);
        }
        if (sim != null)
        {
            GUILayout.Space(4);
            GUILayout.Label("<b>지금</b>", body);
            foreach (var line in sim.StationStatus(s)) GUILayout.Label(line, small);
        }
        GUILayout.Space(4);
        // 공정 흐름: 지금 공정은 굵게 표시
        var sb = new System.Text.StringBuilder();
        foreach (var t in ShipyardSiteLayout.Stations)
        {
            if (sb.Length > 0) sb.Append("  →  ");
            sb.Append(t == s ? $"<b><color=#FFC400>{t.No} {t.Name}</color></b>" : $"{t.No} {t.Name}");
        }
        GUILayout.Label(sb.ToString(), small);
        EndWin(WRight, area);
    }

    /// <summary>위 가운데: 시각 · 속도 버튼 · 흐름 숫자</summary>
    void DrawSimBar()
    {
        // 왼쪽 버튼(190)과 오른쪽 패널(최대 360, 없으면 「화면」 버튼 자리 120) 사이에 둔다. 좁은 화면이면 아래쪽 도움말 위로
        // 2026-12-15: 웹 화면(960)에서 300× 버튼이 잘려서 → 패널이 없으면 넓게, 좁으면 버튼을 줄임
        float left = HudPanels.On(PMenu) && !HudWindow.Moved(PMenu) ? MenuRight : 12f;
        float right = rightPanel ? Mathf.Min(290f, Screen.width * 0.3f) + 24f : 100f;
        float w = Mathf.Min(470f, Screen.width - left - right);
        bool compact = w < 400f;
        float h = Screen.height;   // 영역 높이 (배경 상자는 내용만큼)
        Rect def = w >= 330f ? new Rect(left, 10, w, h) : new Rect(12, Screen.height - 30 - simBarBox.height, Mathf.Min(470f, Screen.width - 24f), h);
        if (!HudPanels.On(PTime))
        {
            // 시각 막대를 끄면 달력만 위로 올린다
            DrawCalendar(new Rect(def.x, 4f, def.width, 0f));
            return;
        }
        if (!BeginWin(PTime, def, $"<b>{sim.Clock}</b>", out var area)) { HudPanels.Set(PTime, false); return; }
        GUILayout.BeginHorizontal();
        foreach (float sp in Speeds)
        {
            string text = sp == 0f ? "정지" : $"{sp:0}×";
            bool on = Mathf.Approximately(sim.Speed, sp);
            float bw = compact ? (sp >= 1000f ? 38 : sp >= 100f ? 33 : 28) : (sp >= 1000f ? 46 : sp >= 100f ? 40 : 34);
            if (GUILayout.Toggle(on, text, speedButton, GUILayout.Width(bw)) && !on) sim.Speed = sp;
        }
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        if (sim.WorkStop) GUILayout.Label($"<color=#FFB74D><b>{SiteWeather.Names[(int)weather.Current]} · 야외 작업 정지 중</b></color> (트랜스포터 · 골리앗 멈춤, 공장 안 조립 · 의장 · 도장은 계속 · 멈춘 시간 누계 {sim.WorkStopTime / 3600f:0.0}시간)", small);
        GUILayout.Label($"조립 {sim.Made} · 도장 끝 {sim.PaintedCount} · 적치 {sim.YardCount}칸 ({sim.YardFill:P0}) · 반출 {sim.ShippedOut} · 트랜스포터 {sim.Moving}/{SiteRoutes.Parking.Length} · 시드 {sim.Seed}", small);
        var box = EndWin(PTime, area);
        if (Event.current.type == EventType.Repaint) simBarBox = box;
        DrawCalendar(simBarBox);
    }

    /// <summary>왼쪽 아래 지표 패널: 계획·규칙·지표·적치율 그래프·비교 표</summary>
    /// <summary>확인용: 0 이상이면 그 실험 설명 상자를 마우스 없이 띄움 (MCP 스크린샷)</summary>
    public static int DebugTipExperiment = -1;
    bool metricsBeside;   // 지표 패널을 메뉴 오른쪽에 띄움 (화면 높이가 낮을 때)
    string hoverTip;
    Vector2 hoverAt;
    GUIStyle tipStyle;

    /// <summary>실험 · 칸 고르기 버튼 설명 상자 (마우스 오른쪽 아래, 화면 밖으로 안 나가게)</summary>
    void DrawHoverTip()
    {
        if (string.IsNullOrEmpty(hoverTip) || !(showMetrics && sim != null && sim.Ready)) { if (Event.current.type == EventType.Repaint) hoverTip = null; return; }
        if (tipStyle == null)
        {
            tipStyle = new GUIStyle(GUI.skin.box) { richText = true, wordWrap = true, alignment = TextAnchor.UpperLeft, fontSize = small != null ? small.fontSize : 12, padding = new RectOffset(10, 10, 8, 8) };
            tipStyle.normal.textColor = Color.white;
            var bg = new Texture2D(1, 1); bg.SetPixel(0, 0, new Color(0.08f, 0.09f, 0.11f, 0.96f)); bg.Apply();
            tipStyle.normal.background = bg;
        }
        float w = Mathf.Min(520f, Screen.width - 24f);   // 웹 글꼴이 넓어 긴 줄이 잘렸음 → 설명 줄을 짧게 끊고 폭도 넓힘
        var content = new GUIContent(hoverTip);
        float h = tipStyle.CalcHeight(content, w);
        float x = Mathf.Clamp(hoverAt.x - 60f, 12f, Screen.width - w - 12f);   // 지표 패널 쪽으로 붙임 (오른쪽 드론 · 라이다 패널이 나중에 그려져 덮음)
        float y = hoverAt.y + 18f;
        if (y + h > Screen.height - 8f) y = Mathf.Max(8f, hoverAt.y - h - 8f);
        GUI.Box(new Rect(x, y, w, h), content, tipStyle);
    }

    /// <summary>
    /// 설명이 붙은 토글 버튼: 그릴 때 마우스가 버튼 안이면 설명을 잡아 둠 (OnGUI 끝에서 DrawHoverTip).
    /// GUI.tooltip은 웹에서 버튼을 벗어나도 지워지지 않아 쓰지 않음 (2026-12-16)
    /// </summary>
    bool TipToggle(bool on, string label, string tip)
    {
        bool r = GUILayout.Toggle(on, label, speedButton);
        if (Event.current.type == EventType.Repaint && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
        {
            hoverTip = tip;
            hoverAt = GUIUtility.GUIToScreenPoint(Event.current.mousePosition);
        }
        return r;
    }

    /// <summary>설명이 붙은 보통 버튼 (TipToggle과 같은 방식)</summary>
    bool TipButton(string label, string tip, params GUILayoutOption[] opts)
    {
        bool r = GUILayout.Button(label, speedButton, opts);
        if (Event.current.type == EventType.Repaint && GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
        {
            hoverTip = tip;
            hoverAt = GUIUtility.GUIToScreenPoint(Event.current.mousePosition);
        }
        return r;
    }

    int dragDay;   // 시작 일자 드래그바 값 (「이 날부터 시작」 전까지는 화면 값만)

    void DrawMetrics()
    {
        if (Event.current.type == EventType.Repaint) hoverTip = null;   // 이번 그림에서 마우스가 올라간 버튼만
        var m = sim.Metrics;
        float w = Mathf.Min(330f, Screen.width - 24f);
        float top = buttonsBottom + Gap;   // 왼쪽 버튼 바로 아래 (720 높이 화면에서 비교 표 3줄까지 들어감)
        float x = 12f;
        // 2026-12-16: 웹 화면(높이 600)에서는 메뉴 아래 자리가 없어 패널이 화면 밖으로 밀림 → 메뉴 오른쪽 · 시각 막대 아래(달력 위)에 띄움
        metricsBeside = Screen.height - top - 26f < 380f && HudPanels.On(PMenu) && !HudWindow.Moved(PMenu) && Screen.width >= MenuRight + w + 12f;
        if (metricsBeside) { x = MenuRight; top = (HudPanels.On(PTime) && !HudWindow.Moved(PTime) ? simBarBox.yMax : 10f) + Gap; }
        if (!BeginWin(PMetrics, new Rect(x, top, w, Screen.height - top - 26), "지표 (M)", out var area)) { showMetrics = false; return; }
        GUILayout.Label(sim.Plan != null
            ? $"계획 {sim.Plan.plan_id} · 새 블록 {sim.PlanStarted + sim.PlanDoneAtStart} / {sim.PlanTotal} 조립 시작" + (string.IsNullOrEmpty(sim.CurrentPhase) ? "" : sim.CurrentPhase == "peak" ? " · <color=#FFB74D>혼잡기</color>" : " · 보통")
            : "계획 파일 없음 → 적치율 기준 반출", small);

        // 배치 실험 4가지 (2026-12-16 마스터 명세 7장): 누르면 처음부터 다시 (지금 결과는 비교 표로)
        GUILayout.Label("실험", small);
        for (int row = 0; row < 2; row++)   // 이름이 길어 두 줄 (고정 칸 1 · 2 / 자유 면적 3 · 4)
        {
            GUILayout.BeginHorizontal();
            for (int i = row * 2; i < row * 2 + 2 && i < ShipyardSim.ExperimentNames.Length; i++)
            {
                bool on = (int)sim.Exp == i;
                if (TipToggle(on, ShipyardSim.ExperimentNames[i], ShipyardSim.ExperimentTips[i]) && !on) sim.Restart((ShipyardSim.Experiment)i);
            }
            GUILayout.EndHorizontal();
        }
        // 시작 시점 (방법 C: 일정표로 야적장을 채우고 그 시점부터)
        GUILayout.BeginHorizontal();
        GUILayout.Label("시작 시점", small, GUILayout.Width(54));
        for (int i = 0; i < ShipyardSim.StartPercents.Length; i++)
        {
            float pct = ShipyardSim.StartPercents[i];
            bool on = ShipyardSim.StartDay == 0 && Mathf.Approximately(ShipyardSim.StartPercent, pct);
            string label = pct <= 0f ? "처음" : $"{pct:0}%";
            string tip = pct <= 0f
                ? "<b>처음부터</b>\n일정 1일차(2023-01-01) 08:00, 빈 야적장에서 시작합니다."
                : $"<b>일정 {pct:0}% 시점에서 시작</b>\n" +
                  "마지막 반출 시각의 " + $"{pct:0}" + "%가 되는 날 08:00에서 시작합니다.\n" +
                  "· 그때 일정상 도장이 끝나고 반출 전인 블록을\n  도장 끝 순서대로, 지금 실험의 규칙으로 바로 놓습니다.\n" +
                  "· 이미 반출된 블록은 건너뜁니다.\n" +
                  "· 조립 중인 블록은 진행률을 채워 조립장에서 이어 갑니다.\n" +
                  "· 도장 중이던 블록은 도장을 처음부터 다시 합니다.\n" +
                  "대기 · 운반 시간은 보지 않아서, 처음부터 돌린 결과와는\n자리가 다릅니다 (시연용).";
            if (TipToggle(on, label, tip) && !on) { ShipyardSim.StartDay = 0; ShipyardSim.StartPercent = pct; sim.Restart(sim.Rule); dragDay = 0; }   // 드래그바는 그 % 시점 일차로 맞춤
        }
        GUILayout.EndHorizontal();
        // 시작 일자 드래그바 (2026-12-21 사용자 요청): 1일차 ~ 마지막 날. 끄는 동안은 숫자만 바뀌고, 「시작」을 눌러야 다시 시작
        int lastDay = sim.PlanLastDay;
        if (dragDay < 1) dragDay = ShipyardSim.StartDay > 0 ? ShipyardSim.StartDay : Mathf.Max(1, Mathf.RoundToInt(sim.WarmStartSec / 86400f) + 1);
        dragDay = Mathf.Clamp(dragDay, 1, lastDay);
        GUILayout.BeginHorizontal();
        GUILayout.Label("시작 일자", small, GUILayout.Width(54));
        GUILayout.BeginVertical();
        GUILayout.Space(6);
        dragDay = Mathf.RoundToInt(GUILayout.HorizontalSlider(dragDay, 1, lastDay));
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label($"{dragDay}일차 / {lastDay}일  {sim.DateOfDay(dragDay)}", small);
        if (GUILayout.Button("−", speedButton, GUILayout.Width(20))) dragDay = Mathf.Max(1, dragDay - 1);
        if (GUILayout.Button("+", speedButton, GUILayout.Width(20))) dragDay = Mathf.Min(lastDay, dragDay + 1);
        bool curDay = ShipyardSim.StartDay == dragDay;
        if (TipButton("이 날부터 시작", $"<b>{dragDay}일차({sim.DateOfDay(dragDay)}) 08:00에서 시작</b>\n%버튼과 같은 방법으로, 그날 일정상 도장이 끝나고\n반출 전인 블록을 야적장에 바로 놓고 시작합니다.\n1일차 = 처음부터.", GUILayout.Width(84)) && !curDay)
        { ShipyardSim.StartDay = dragDay; sim.Restart(sim.Rule); }
        GUILayout.EndHorizontal();
        if (sim.WarmStartSec > 0f)
            GUILayout.Label($"<color=#BBBBBB>" + (ShipyardSim.StartDay > 0 ? $"{ShipyardSim.StartDay}일차({sim.DateOfDay(ShipyardSim.StartDay)})" : $"{ShipyardSim.StartPercent:0}% 시점({sim.WarmStartSec / 86400f + 1f:0}일차)") + $"에서 시작 · 처음 적치 {sim.WarmYard}개" +
                (sim.WarmOverflow > 0 ? $" · 자리 없어 뺌 {sim.WarmOverflow}" : "") + $" · 반출 끝 {sim.WarmShipped} · 조립 중 {sim.WarmAsm}</color>", small);
        if (sim.Exp == ShipyardSim.Experiment.SlotRules)
        {
            // 칸 고르기 규칙 (실험 1)
            GUILayout.Label("칸 고르기", small);   // 규칙 이름이 길어 버튼은 다음 줄에 폭 전체로
            GUILayout.BeginHorizontal();
            for (int i = 0; i < ShipyardSim.RuleNames.Length; i++)
            {
                bool on = (int)sim.Rule == i;
                if (TipToggle(on, ShipyardSim.RuleNames[i], $"<b>{ShipyardSim.RuleNames[i]}</b>\n{ShipyardSim.RuleDescs[i]}") && !on) sim.Restart((ShipyardSim.SlotRule)i);
            }
            GUILayout.EndHorizontal();
        }
        if (Event.current.type == EventType.Repaint && DebugTipExperiment >= 0) { hoverTip = ShipyardSim.ExperimentTips[DebugTipExperiment]; hoverAt = new Vector2(200f, 140f); }   // 확인용 (MCP)
        // 설명은 비교 표가 없을 때만 (낮은 화면에서 자리 아낌)
        if (ShipyardSim.History.Count == 0)
            GUILayout.Label($"<color=#BBBBBB>{(sim.Exp == ShipyardSim.Experiment.SlotRules ? ShipyardSim.RuleDescs[(int)sim.Rule] : ShipyardSim.ExperimentDescs[(int)sim.Exp])}</color>", small);
        GUILayout.Space(2);

        float live = sim.LiveTempSec;
        GUILayout.Label($"<b>벌점 {m.Penalty(live):0.0}</b> = 임시 {m.TempDays(live):0.0}일 × 1 + 셀 대기 {m.PaintWaitDays:0.0}일 × 10 · 임시로 간 블록 {m.TempSent}", small);
        GUILayout.Label($"정규 최대 동시 {m.RegularMax} · 입고 {m.InAvgMin:0}분 · 출고 {m.OutAvgMin:0}분 · 다시 옮김 {m.Relocated} · 블록당 운반 {m.CarryPerBlock:0} m", small);
        GUILayout.Label($"적치율{(sim.AreaMode ? " (넓이)" : "")} 지금 {sim.YardFill:P0} · 평균 {m.FillAvg:P0} · 최대 {m.FillMax:P0}", small);
        Spark(GUILayoutUtility.GetRect(w - 20f, 20f), m.FillHistory);
        GUILayout.Label($"트랜스포터 {m.TotalKm:0.0} km (빈 차 {m.EmptyShare:P0}) · 운반 {m.Moves}번 · 1번에 {m.MetersPerMove:0} m", small);
        var util = new System.Text.StringBuilder("가동률");
        for (int i = 0; i < m.TaskTime.Length; i++) util.Append($"  T{i + 1} {m.Utilization(i, sim.SimTime):P0}");
        GUILayout.Label(util.ToString(), small);
        GUILayout.Label($"대기 반출대 {m.WaitTransferAvgMin:0.0}분 · 도장 끝 → 실림 {m.WaitCellAvgMin:0.0}분 · 리드타임 {m.LeadAvgMin:0}분", small);
        GUILayout.Label($"적치 {m.ToYard} · 반출 {m.Shipped}" + (sim.Plan == null ? "" :
            " · 납기 지연 " + (m.Late > 0 ? $"<color=#FF8A80>{m.Late} (평균 {m.LateAvgMin:0}분)</color>" : "0")), small);

        if (ShipyardSim.History.Count > 0)
        {
            GUILayout.Space(4);
            GUILayout.Label("<b>실험 비교</b> (바꾸기 전 결과)", small);
            GUILayout.Label("실험 · 시간 · 벌점 · 임시 블록 · 정규 최대 · 입고/출고 분 · 다시 옮김 · 블록당 m", small);
            var hist = ShipyardSim.History;
            for (int i = Mathf.Max(0, hist.Count - 3); i < hist.Count; i++)   // 최근 3개
            {
                var h = hist[i];
                GUILayout.Label($"{h.Rule} · {h.Hours:0}h · {h.Penalty:0.0} · {h.TempSent} · {h.RegularMax} · {h.InMin:0}/{h.OutMin:0} · {h.Relocated} · {h.CarryM:0}", small);
            }
        }
        var mb = EndWin(PMetrics, area);
        if (Event.current.type == EventType.Repaint) metricsBox = mb;
    }

    static Texture2D white;

    /// <summary>적치율 기록을 막대로 (최근 것이 오른쪽, 칸이 모자라면 오래된 것부터 버림)</summary>
    void Spark(Rect r, System.Collections.Generic.List<float> values)
    {
        if (white == null) { white = new Texture2D(1, 1); white.SetPixel(0, 0, Color.white); white.Apply(); }
        var old = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.08f);
        GUI.DrawTexture(r, white);
        int n = Mathf.Min(values.Count, Mathf.FloorToInt(r.width / 3f));
        for (int i = 0; i < n; i++)
        {
            float v = values[values.Count - n + i];
            float h = Mathf.Max(1f, v * r.height);
            GUI.color = v >= 0.9f ? new Color(0.95f, 0.35f, 0.3f) : new Color(1f, 0.77f, 0f, 0.9f);
            GUI.DrawTexture(new Rect(r.x + i * 3f, r.yMax - h, 2f, h), white);
        }
        GUI.color = old;
    }

    void MakeStyles()
    {
        // 2026-12-22: 글자 · 여백을 줄여 1280 × 720에서도 3D 화면이 보이게 (제목 18 → 14, 본문 14 → 12, 작은 글 13 → 11)
        title = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, wordWrap = true };
        title.normal.textColor = Color.white;
        head = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, wordWrap = false, richText = true, clipping = TextClipping.Clip, fixedHeight = 16, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 3) };
        head.normal.textColor = new Color(1f, 0.85f, 0.45f);
        body = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true, richText = true, margin = new RectOffset(2, 2, 1, 1) };
        body.normal.textColor = new Color(0.92f, 0.92f, 0.9f);
        small = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = true, richText = true, margin = new RectOffset(2, 2, 1, 1), padding = new RectOffset(1, 1, 1, 1) };
        small.normal.textColor = new Color(0.88f, 0.88f, 0.86f);
        button = new GUIStyle(GUI.skin.button) { fontSize = 12, alignment = TextAnchor.MiddleLeft, fixedHeight = 22, padding = new RectOffset(8, 4, 2, 2), margin = new RectOffset(2, 2, 1, 1) };

        var bg = new Texture2D(1, 1);
        bg.SetPixel(0, 0, new Color(0.17f, 0.15f, 0.13f, 0.85f));   // 잉크 #2B2521
        bg.Apply();
        label = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = false, padding = new RectOffset(7, 7, 3, 3) };
        label.normal.background = bg;
        label.normal.textColor = new Color(1f, 0.77f, 0f);           // 안전 노랑
        subLabel = new GUIStyle(label) { fontSize = 11, fontStyle = FontStyle.Normal };
        subLabel.normal.textColor = Color.white;
        panelBox = new GUIStyle(GUI.skin.box) { padding = new RectOffset(8, 8, 3, 6) };
        panelBox.normal.background = bg;
        blockLabel = new GUIStyle(subLabel) { fontSize = 10, padding = new RectOffset(4, 4, 1, 1) };
        blockLabel.normal.textColor = new Color(0.85f, 0.95f, 1f);
        speedButton = new GUIStyle(GUI.skin.button) { fontSize = 11, fixedHeight = 19, padding = new RectOffset(3, 3, 1, 1), margin = new RectOffset(1, 1, 1, 1) };
        calendarDay = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter, fontSize = 10, wordWrap = false };
    }
}
