using UnityEngine;

/// <summary>
/// 드론 화면 (IMGUI, 한글은 UiFont — 프로젝트 다른 화면과 같은 방식). 패널마다 HudPanels로 켜고 끈다 (「화면」 메뉴 · U)
///  - 드론 카메라(PIP): 오른쪽 아래, 짐벌 카메라가 RenderTexture 512×288에 그림. 꺼지면 짐벌 카메라도 끔 (WebGL 비용)
///  - 라이다 스캔 로그: 대상 이름·설명, 이격 거리, 맞은 점 월드 좌표 (최근에 맞은 순)
///  - 드론 상태: 상태·고도·속도
///  - 조작 도움말
///  - 정사영상 (DroneSurvey가 있을 때): 촬영하며 붙여 가는 모자이크, GCP 표시, 촬영 시작·중단 버튼, GCP 보정 켜고 끄기
/// 배치 두 가지:
///  - Overlay = true (조선소 기본 화면 위): PIP와 스캔 로그를 오른쪽 아래에 겹쳐 놓음. 상태는 PIP 밑 한 줄
///  - Overlay = false (드론 시점 · 시험 장면): 상태 위 가운데, 스캔 로그 왼쪽 위, PIP 오른쪽 아래(HidePip면 안 그림), 도움말 왼쪽 아래
/// </summary>
public class DroneHud : MonoBehaviour
{
    [SerializeField] DroneInspectorController drone;
    [SerializeField] YardLidarScanner scanner;
    [SerializeField] DroneSurvey survey;
    [SerializeField] Vector2Int pipSize = new(512, 288);
    [SerializeField] int logLines = 8;

    public const string PPip = "drone.pip", PLog = "drone.log", PStatus = "drone.status", PHelp = "drone.help", PBeams = "drone.beams", PMosaic = "drone.mosaic";

    static DroneHud()
    {
        const string g = "드론";
        HudPanels.Register(PMosaic, "정사영상 (촬영 결과)", g);
        HudPanels.Register(PPip, "드론 카메라 (PIP)", g);
        HudPanels.Register(PLog, "라이다 스캔 로그", g);
        HudPanels.Register(PStatus, "드론 상태", g);
        HudPanels.Register(PHelp, "드론 도움말", g);
        HudPanels.Register(PBeams, "라이다 광선 표시", g);
    }

    public bool Overlay;
    public bool HidePip;
    [Tooltip("도움말 줄 (비우면 수동 조종 키 설명)")]
    public string HelpText = "";
    [Tooltip("조선소 드론 모드처럼 나가는 키가 있으면 도움말 끝에 붙임")]
    public string ExitHint = "";
    [Tooltip("겹쳐 보기(Overlay)일 때 드론 시점으로 들어가는 키 안내")]
    public string EnterHint = "";

    bool gcpCorrect = true;

    RenderTexture rt;
    GUIStyle box, title, line, small, center;
    Camera cam;

    void Awake()
    {
        if (drone == null) drone = GetComponent<DroneInspectorController>();
        if (scanner == null) scanner = GetComponent<YardLidarScanner>();
        if (survey == null) survey = GetComponent<DroneSurvey>();
    }

    void OnEnable()
    {
        cam = drone != null ? drone.GimbalCamera : null;
        if (cam == null) return;
        if (rt == null) { rt = new RenderTexture(pipSize.x, pipSize.y, 16) { name = "RT_GimbalPip" }; rt.Create(); }
        cam.targetTexture = rt;
    }

    void OnDisable() { if (cam != null) cam.enabled = false; }

    void OnDestroy() { if (rt != null) { rt.Release(); Destroy(rt); } }

    bool PipVisible => rt != null && !HidePip && HudPanels.On(PPip);

    void Update()
    {
        if (cam != null) cam.enabled = PipVisible;   // 안 보일 때는 장면을 한 번 더 그리지 않음
        if (scanner != null) scanner.ShowBeams = HudPanels.On(PBeams);
    }

    void Styles()
    {
        if (box != null) return;
        var bg = new Texture2D(1, 1); bg.SetPixel(0, 0, new Color(0.08f, 0.08f, 0.09f, 0.78f)); bg.Apply();
        box = new GUIStyle(GUI.skin.box) { normal = { background = bg }, padding = new RectOffset(10, 10, 8, 8) };
        // 2026-12-22: 글자 한 단계씩 줄임 (조선소 화면과 맞춤)
        title = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Clip, normal = { textColor = new Color(1f, 0.6f, 0.25f) } };
        line = new GUIStyle(GUI.skin.label) { fontSize = 11, richText = true, wordWrap = false, clipping = TextClipping.Clip, margin = new RectOffset(2, 2, 0, 0), normal = { textColor = Color.white } };
        small = new GUIStyle(line) { fontSize = 10, normal = { textColor = new Color(0.8f, 0.82f, 0.85f) } };
        center = new GUIStyle(line) { alignment = TextAnchor.MiddleCenter, fontSize = 12 };
    }

    string Status()
    {
        string mode = !drone.ManualControl ? "" : drone.AutoMode ? "<color=#FFB347>자동 비행</color> · " : "수동 조종 · ";
        string s = $"{mode}{drone.StateText} · 고도 {drone.Altitude:F0} m · 속도 {drone.Speed:F1} m/s";
        if (survey != null && survey.Running) s += $" · 사진 {survey.PhotosTaken}/{survey.Plan.PhotoCount}";
        if (drone.BlockReason != null) s += $" · <color=#FF6B5B>비행 금지: {drone.BlockReason}</color>";
        return s;
    }

    void OnGUI()
    {
        if (drone == null) return;
        GUI.depth = -5;   // 조선소 화면(이름표)보다 앞, 「화면」 메뉴(−10)보다 뒤
        UiFont.Apply();
        Styles();
        float w = Screen.width, h = Screen.height;

        // 2026-12-22: 패널마다 창 (HudWindow: 머리줄 끌기 · 오른쪽 위 X 닫기). 기본 자리는 전과 같고 크기만 줄임
        // ---- PIP (오른쪽 아래) ----
        Rect pip = default;      // 기본 자리 (다른 패널 기본 자리 계산용)
        if (PipVisible)
        {
            float pw = Mathf.Min(Overlay ? 300f : 380f, w * (Overlay ? 0.24f : 0.3f)), ph = pw * pipSize.y / pipSize.x;
            pip = new Rect(w - pw - 14f, h - ph - (Overlay ? 32f : 30f), pw, ph);
            var pb = HudWindow.Place(PPip, new Rect(pip.x - 4f, pip.y - HudWindow.HeaderH, pip.width + 8f, pip.height + HudWindow.HeaderH + 4f));
            if (HudWindow.Handle(PPip, pb)) HudPanels.Set(PPip, false);
            else
            {
                var img = new Rect(pb.x + 4f, pb.y + HudWindow.HeaderH, pip.width, pip.height);
                GUI.Box(pb, GUIContent.none, box);
                GUI.DrawTexture(img, rt, ScaleMode.ScaleToFit, false);
                var c = img.center;   // 조준선
                GUI.DrawTexture(new Rect(c.x - 10f, c.y, 20f, 1f), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(c.x, c.y - 10f, 1f, 20f), Texture2D.whiteTexture);
                string cap = $"드론 카메라 · 피치 {drone.GimbalPitch:F0}° · FOV {drone.Fov:F0}°";
                if (Overlay && HudPanels.On(PStatus)) cap += " · " + drone.StateText;
                if (!string.IsNullOrEmpty(EnterHint) && Overlay) cap += " · " + EnterHint;
                GUI.Label(new Rect(pb.x + 6f, pb.y + 2f, pb.width - 32f, 18f), cap, small);
                HudWindow.End(PPip, pb);
            }
        }

        // ---- 상태 (드론 시점·시험 장면: 위 가운데) ----
        if (!Overlay && HudPanels.On(PStatus))
        {
            string status = Status();
            float sw = Mathf.Min(520f, w - 40f);
            var sr = HudWindow.Place(PStatus, new Rect((w - sw) / 2f, 40f, sw, 26f));   // 위 40: 오른쪽 위 「화면」 버튼과 겹치지 않게 한 줄 내림
            if (HudWindow.Handle(PStatus, sr)) HudPanels.Set(PStatus, false);
            else
            {
                GUI.Box(sr, GUIContent.none, box);
                GUI.Label(new Rect(sr.x, sr.y, sr.width - 22f, sr.height), status, center);
                HudWindow.End(PStatus, sr);
            }
        }

        bool mosaicOn = survey != null && survey.Configured && HudPanels.On(PMosaic);
        Rect mbox = mosaicOn ? MosaicBox(w, h, pip) : default;
        bool mosaicRight = mosaicOn && Overlay && mbox.x > w * 0.5f;   // 좁은 화면: 정사영상이 오른쪽 열(드론 카메라 위)로

        // ---- 스캔 로그 ----
        if (scanner != null && HudPanels.On(PLog))
        {
            int n = Overlay ? Mathf.Min(mosaicRight ? 1 : 3, logLines) : Mathf.Min(5, logLines);
            var recent = scanner.Log.Recent(n);
            float lw = Overlay ? (pip.width > 0f ? pip.width + 8f : 300f) : Mathf.Min(360f, w * 0.34f);
            float lh = 40f + Mathf.Max(1, recent.Count) * 30f;   // 한 대상 = 이름 줄 + 설명 줄
            Rect r;
            if (Overlay)
            {
                float bottom = mosaicRight ? mbox.y - 8f : pip.width > 0f ? pip.y - HudWindow.HeaderH - 8f : h - 32f;
                r = new Rect(w - lw - 10f, bottom - lh, lw, lh);
            }
            else r = new Rect(10f, 10f, lw, lh);
            r = HudWindow.Place(PLog, r);
            if (HudWindow.Handle(PLog, r)) { HudPanels.Set(PLog, false); goto afterLog; }
            GUI.Box(r, GUIContent.none, box);
            GUILayout.BeginArea(new Rect(r.x + 8f, r.y + 3f, r.width - 16f, r.height - 6f));
            GUILayout.Label($"라이다 스캔 로그 · 대상 {scanner.Log.UniqueCount}개 · 광선 {scanner.RaysPerScan}개 중 {scanner.HitsLastScan}개", title, GUILayout.Width(r.width - 46f));
            if (recent.Count == 0) GUILayout.Label(drone.Docked ? "스테이션에 있음 (이륙하면 스캔 시작)" : "아직 맞은 대상 없음 (Inspectable)", small);
            float now = Time.time;
            foreach (var e in recent)
            {
                bool live = now - e.LastSeen < 0.3f;
                string name = live ? $"<color=#FFB347><b>{e.Name}</b></color>" : $"<b>{e.Name}</b>";
                GUILayout.Label($"{name}  {e.Distance:F1} m  ({e.Point.x:F1}, {e.Point.y:F1}, {e.Point.z:F1})", line);
                GUILayout.Label(string.IsNullOrEmpty(e.Detail) ? $"맞은 횟수 {e.Hits}" : $"{e.Detail} · 맞은 횟수 {e.Hits}", small);
            }
            GUILayout.EndArea();
            HudWindow.End(PLog, r);
        }
        afterLog:

        if (mosaicOn)
        {
            mbox = HudWindow.Place(PMosaic, mbox);
            if (HudWindow.Handle(PMosaic, mbox, true, 106f)) HudPanels.Set(PMosaic, false);   // 106: 머리줄의 「촬영 시작」 버튼 자리
            else { DrawMosaic(mbox); HudWindow.End(PMosaic, mbox); }
        }

        // ---- 도움말 (드론 시점·시험 장면: 왼쪽 아래) ----
        if (!Overlay && HudPanels.On(PHelp))
        {
            string help = !string.IsNullOrEmpty(HelpText) ? HelpText
                : !drone.ManualControl ? (drone.AutoMode ? "Tab 촬영 중단 (스테이션으로 복귀)" : "Tab 정사영상 촬영 시작") + " · 왼쪽 드래그 카메라 돌리기"
                : drone.AutoMode ? "Tab 수동으로 · H 복귀·착륙 · 왼쪽 드래그 카메라 돌리기 · 휠 짐벌 줌"
                : "W/S 앞뒤 · A/D 좌우 · Q/E 회전 · Space 상승(스테이션에서는 이륙) · Ctrl 하강 · Shift 빠르게\n오른쪽 드래그 짐벌 · 휠 줌 · 왼쪽 드래그 카메라 · Tab 자동 순찰 · H 복귀·착륙";
            if (!string.IsNullOrEmpty(ExitHint)) help += " · " + ExitHint;
            help += " · U 화면 켜고 끄기";
            float hw = Mathf.Min(520f, w * 0.5f);
            var hr = HudWindow.Place(PHelp, new Rect(10f, h - 58f, hw, 50f));
            if (HudWindow.Handle(PHelp, hr)) HudPanels.Set(PHelp, false);
            else
            {
                GUI.Box(hr, GUIContent.none, box);
                GUI.Label(new Rect(hr.x + 8f, hr.y + 3f, hr.width - 34f, 16f), "드론 조작", title);
                GUI.Label(new Rect(hr.x + 8f, hr.y + 18f, hr.width - 16f, hr.height - 20f), help, new GUIStyle(small) { wordWrap = true });
                HudWindow.End(PHelp, hr);
            }
        }
    }

    /// <summary>
    /// 정사영상 패널. 겹쳐 보기 = 아래 가운데, 드론 시점 = 오른쪽 위. 북쪽(+z)이 위, 동쪽(+x)이 오른쪽.
    /// GCP 보정을 켜면 GCP로 추정한 GPS 치우침만큼 모자이크를 되돌려 그린다
    /// </summary>
    /// <summary>
    /// 정사영상 패널 자리. 드론 시점 = 오른쪽 위. 겹쳐 보기 = 왼쪽 지표 패널(360)과 오른쪽 드론 카메라 사이 아래쪽,
    /// 그 사이가 300 px보다 좁으면 오른쪽 열 드론 카메라 위
    /// </summary>
    Rect MosaicBox(float w, float h, Rect pip)
    {
        var plan = survey.Plan;
        float aspect = plan != null ? plan.Area.width / Mathf.Max(1f, plan.Area.height) : 1f;   // Play 중 다시 컴파일되면 Plan이 비어 있음
        float mw;
        if (!Overlay) { mw = Mathf.Min(380f, w * 0.3f); return new Rect(w - mw - 24f, 40f, mw + 20f, mw / aspect + 88f); }
        float left = 350f, right = pip.width > 0f ? pip.width + 34f : 20f;
        float avail = w - left - right;
        if (avail >= 300f)
        {
            mw = Mathf.Min(380f, avail - 20f);
            float bh = mw / aspect + 88f;
            return new Rect(left + (avail - mw - 20f) / 2f, h - bh - 28f, mw + 20f, bh);
        }
        mw = pip.width > 0f ? pip.width - 12f : Mathf.Min(300f, w * 0.24f);
        float boxH = mw / aspect + 88f;
        float bottom = pip.width > 0f ? pip.y - HudWindow.HeaderH - 8f : h - 32f;
        return new Rect(w - mw - 30f, bottom - boxH, mw + 20f, boxH);
    }

    void DrawMosaic(Rect box)
    {
        var plan = survey.Plan;
        float mw = box.width - 20f, mh = box.height - 88f;
        GUI.Box(box, GUIContent.none, this.box);
        var img = new Rect(box.x + 10f, box.y + 24f, mw, mh);

        string head = survey.Running ? $"정사영상 촬영 중 · 사진 {survey.PhotosTaken}/{plan.PhotoCount}"
                    : survey.Done ? $"정사영상 · 사진 {survey.PhotosTaken}장" : "정사영상 · 아직 안 찍음";
        GUI.Label(new Rect(box.x + 10f, box.y + 3f, mw - 130f, 18f), head, title);
        if (Overlay || !drone.ManualControl)
        {
            bool canStart = !drone.AutoMode && drone.Docked && drone.BlockReason == null;
            string label = drone.AutoMode ? "촬영 중단" : "촬영 시작";
            GUI.enabled = drone.AutoMode || canStart;
            if (GUI.Button(new Rect(box.xMax - 128f, box.y + 2f, 100f, 18f), label)) drone.ToggleAuto();   // 오른쪽 끝은 X 자리
            GUI.enabled = true;
        }

        if (survey.Mosaic != null && (survey.PhotosTaken > 0))
        {
            var b = gcpCorrect ? survey.EstimatedBias : Vector3.zero;
            var tc = new Rect(b.x / plan.Area.width, b.z / plan.Area.height, 1f, 1f);
            GUI.DrawTextureWithTexCoords(img, survey.Mosaic, tc, false);
        }
        else
        {
            GUI.DrawTexture(img, Texture2D.whiteTexture, ScaleMode.StretchToFill, false, 0f, new Color(0.15f, 0.15f, 0.16f), 0f, 0f);
            GUI.Label(img, drone.BlockReason != null ? $"비행 금지: {drone.BlockReason}" : "「촬영 시작」 → 격자 경로로 날며 겹치게 찍어\n바로 위에서 본 이미지로 합침", new GUIStyle(center) { wordWrap = true });
        }

        // GCP: 실제 자리 (노랑 십자) · 이름
        foreach (var g in survey.Gcps)
        {
            float gx = img.x + (g.Pos.x - plan.Area.xMin) / plan.Area.width * img.width;
            float gy = img.yMax - (g.Pos.z - plan.Area.yMin) / plan.Area.height * img.height;
            var col = GUI.color;
            GUI.color = new Color(1f, 0.85f, 0.1f);
            GUI.DrawTexture(new Rect(gx - 6f, gy, 12f, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(gx, gy - 6f, 1f, 12f), Texture2D.whiteTexture);
            GUI.color = col;
            GUI.Label(new Rect(gx + 3f, gy - 16f, 60f, 16f), g.Seen > 0 ? $"<b>{g.Name}</b>" : g.Name, small);
        }

        float y = img.yMax + 2f;
        string info = $"고도 {plan.Altitude:F0} m · 겹침 앞뒤 {plan.FrontOverlap:P0} 옆 {plan.SideOverlap:P0} · 줄 {plan.Lines.Count}개 · 경로 {plan.Length / 1000f:F1} km · 해상도 {plan.GsdCm(DroneSpec.PhotoWidthPx):F1} cm/px";
        GUI.Label(new Rect(img.x, y, mw, 20f), info, small);
        y += 20f;
        string gcp = survey.GcpSeen == 0 ? $"GCP {survey.Gcps.Count}개 (노랑 십자 = 측량 위치) · 아직 사진에 안 찍힘"
            : $"GCP {survey.GcpSeen}/{survey.Gcps.Count} 찍힘 · 위치 오차 보정 전 {survey.GcpError(false):F2} m → 보정 후 {survey.GcpError(true):F2} m";
        GUI.Label(new Rect(img.x, y, mw - 110f, 20f), gcp, small);
        gcpCorrect = GUI.Toggle(new Rect(img.xMax - 104f, y, 104f, 20f), gcpCorrect, " GCP 보정");
        y += 20f;
        GUI.Label(new Rect(img.x, y, mw, 20f), "<color=#9AA0A6>땅 기준 투영이라 높은 블록은 옆면이 조금 늘어나 보임 (일반 정사영상의 한계). 실제는 WebODM 등으로 수십 분 ~ 몇 시간 처리</color>", small);
    }
}
