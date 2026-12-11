using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 가상 조선소 화면 (IMGUI, 한글은 UiFont):
///  - 공정 이름표: 공장 위 공중에 번호 + 이름, 가까우면 공장 안 구역(절단·가공 등) 이름표도
///  - 왼쪽 버튼 / 숫자키: 0 전체 보기, 1 ~ 3 공정으로 이동 (오빗이면 날아가고, 1인칭이면 그 공정 앞으로 순간이동)
///  - 오른쪽 패널: 고른 공정(1인칭이면 지금 서 있는 공정)의 설명·입력·출력과 공정 흐름
///  - 지붕: 1인칭에서는 보이고, 오빗에서는 숨겨 공장 안이 보이게 (R로 바꿈)
/// </summary>
public class ShipyardSiteHud : MonoBehaviour
{
    [SerializeField] OrbitCamera orbit;
    [SerializeField] CameraModeSwitcher switcher;
    [SerializeField] CharacterController player;
    [SerializeField] float flyDuration = 2f;

    [Header("전체 보기 (남쪽 위에서 북쪽 바다를 보며)")]
    [SerializeField] Vector3 overviewLook = new(15f, 0f, 130f);
    [SerializeField, Range(10f, 85f)] float overviewPitch = 50f;
    [SerializeField] float overviewDistance = 460f;

    [Header("공정 보기")]
    [SerializeField, Range(10f, 85f)] float stationPitch = 42f;
    [SerializeField] float stationYaw = 20f;

    [Header("이름표")]
    [Tooltip("공장 안 구역 이름표를 보여 줄 카메라 거리 (m)")]
    [SerializeField] float subLabelDistance = 280f;

    SiteStation selected;
    bool roofsInOrbit;
    int roofLayer = -1;
    Camera cam;
    GUIStyle title, body, label, subLabel, button, small, panelBox;

    void Start()
    {
        roofLayer = LayerMask.NameToLayer(ShipyardSiteBuilder.RoofLayerName);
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
    }

    void LateUpdate()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null || roofLayer < 0) return;
        bool show = IsFirstPerson || roofsInOrbit;
        int bit = 1 << roofLayer;
        cam.cullingMask = show ? cam.cullingMask | bit : cam.cullingMask & ~bit;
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

        DrawLabels();

        // 1인칭이면 지금 서 있는 공정, 오빗이면 고른 공정
        SiteStation panel = IsFirstPerson ? ShipyardSiteLayout.StationAt(player.transform.position, 12f) : selected;

        GUILayout.BeginArea(new Rect(12, 12, 190, Screen.height - 24));
        GUILayout.Label("가상 조선소", title);
        if (GUILayout.Button("0  전체 보기", button)) Overview(flyDuration);
        foreach (var s in ShipyardSiteLayout.Stations)
            if (GUILayout.Button($"{s.No}  {s.Name}", button)) Go(s);
        GUILayout.Space(8);
        if (GUILayout.Button(IsFirstPerson ? "오빗 보기 (Tab)" : "1인칭 걷기 (Tab)", button)) switcher.Toggle();
        if (!IsFirstPerson && GUILayout.Button(roofsInOrbit ? "지붕 숨기기 (R)" : "지붕 보이기 (R)", button)) roofsInOrbit = !roofsInOrbit;
        GUILayout.EndArea();

        if (panel != null) DrawPanel(panel);

        string help = IsFirstPerson
            ? "WASD 이동 · Shift 달리기 · Space 점프 · 화면 클릭 = 시선 고정 · Esc = 커서 풀기 · 1 ~ 3 공정으로 순간이동"
            : "드래그 = 회전 · 휠 = 확대 · 우클릭 드래그 = 이동 · 0 ~ 3 = 시점 이동";
        GUI.Label(new Rect(12, Screen.height - 30, Screen.width - 24, 24), help, small);
    }

    void DrawLabels()
    {
        foreach (var s in ShipyardSiteLayout.Stations)
        {
            // 1인칭에서는 공정 이름표가 벽·지붕 너머로 비쳐 헷갈리므로 안 그린다 (오른쪽 패널이 지금 공정을 알려 줌)
            Vector3 top = s.Center + Vector3.up * (s.Height + 10f);
            if (!IsFirstPerson) Tag(top, $"{s.No}  {s.Name}", label, 2000f);
            foreach (var sub in s.SubAreas)
                Tag(new Vector3(sub.At.x, 4f, sub.At.y), sub.Name, subLabel, subLabelDistance);
        }
    }

    /// <summary>월드 점을 화면에 투영해 이름표를 그린다. 카메라 뒤이거나 maxDistance보다 멀면 안 그림</summary>
    void Tag(Vector3 world, string text, GUIStyle style, float maxDistance)
    {
        Vector3 p = cam.WorldToScreenPoint(world);
        if (p.z <= 0f || p.z > maxDistance) return;
        Vector2 size = style.CalcSize(new GUIContent(text));
        // 화면 좌표는 아래가 0, GUI 좌표는 위가 0
        var r = new Rect(p.x - size.x / 2, Screen.height - p.y - size.y / 2, size.x, size.y);
        if (r.xMax < 0 || r.x > Screen.width || r.yMax < 0 || r.y > Screen.height) return;
        GUI.Label(r, text, style);
    }

    void DrawPanel(SiteStation s)
    {
        float w = Mathf.Min(360f, Screen.width * 0.35f);
        // 영역은 화면 높이만큼 잡고, 배경 상자는 내용 높이만큼만 (BeginVertical이 내용에 맞춰 늘어남)
        GUILayout.BeginArea(new Rect(Screen.width - w - 12, 12, w, Screen.height - 60));
        GUILayout.BeginVertical(panelBox);
        GUILayout.BeginHorizontal();
        GUILayout.Label($"{s.No}  {s.Name}", title);
        if (!IsFirstPerson && GUILayout.Button("✕", GUILayout.Width(28))) selected = null;
        GUILayout.EndHorizontal();
        GUILayout.Label(s.Desc, body);
        GUILayout.Space(6);
        GUILayout.Label($"입력  {s.Input}", body);
        GUILayout.Label($"출력  {s.Output}", body);
        if (s.SubAreas.Length > 0)
        {
            var names = new string[s.SubAreas.Length];
            for (int i = 0; i < names.Length; i++) names[i] = s.SubAreas[i].Name;
            GUILayout.Label("안 구역  " + string.Join(" → ", names), body);
        }
        GUILayout.Space(8);
        // 공정 흐름: 지금 공정은 굵게 표시
        var sb = new System.Text.StringBuilder();
        foreach (var t in ShipyardSiteLayout.Stations)
        {
            if (sb.Length > 0) sb.Append("  →  ");
            sb.Append(t == s ? $"<b><color=#FFC400>{t.No} {t.Name}</color></b>" : $"{t.No} {t.Name}");
        }
        GUILayout.Label(sb.ToString(), small);
        GUILayout.EndVertical();
        GUILayout.EndArea();
    }

    void MakeStyles()
    {
        title = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, wordWrap = true };
        title.normal.textColor = Color.white;
        body = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = true, richText = true };
        body.normal.textColor = new Color(0.92f, 0.92f, 0.9f);
        small = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true, richText = true };
        button = new GUIStyle(GUI.skin.button) { fontSize = 14, alignment = TextAnchor.MiddleLeft, fixedHeight = 30, padding = new RectOffset(10, 6, 4, 4) };

        var bg = new Texture2D(1, 1);
        bg.SetPixel(0, 0, new Color(0.17f, 0.15f, 0.13f, 0.85f));   // 잉크 #2B2521
        bg.Apply();
        label = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = false, padding = new RectOffset(10, 10, 5, 5) };
        label.normal.background = bg;
        label.normal.textColor = new Color(1f, 0.77f, 0f);           // 안전 노랑
        subLabel = new GUIStyle(label) { fontSize = 13, fontStyle = FontStyle.Normal };
        subLabel.normal.textColor = Color.white;
        panelBox = new GUIStyle(GUI.skin.box) { padding = new RectOffset(14, 14, 10, 12) };
        panelBox.normal.background = bg;
    }
}
