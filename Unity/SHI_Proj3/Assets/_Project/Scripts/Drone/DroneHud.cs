using UnityEngine;

/// <summary>
/// 드론 화면 (IMGUI, 한글은 UiFont — 프로젝트 다른 화면과 같은 방식):
///  - 왼쪽 위: 라이다 스캔 로그 (대상 이름·설명, 이격 거리, 맞은 점 월드 좌표). 최근에 맞은 순
///  - 오른쪽 아래: 짐벌 카메라 PIP (RenderTexture 512×288을 짐벌 카메라가 그림), 피치·FOV 표시
///  - 위 가운데: 수동/자동, 상태, 고도, 속도, 스테이션 상태, 비행 금지 이유
///  - 왼쪽 아래: 조작 키
/// 꺼져 있으면(enabled = false) 짐벌 카메라도 끈다 (WebGL에서 장면을 한 번 더 그리는 비용)
/// </summary>
public class DroneHud : MonoBehaviour
{
    [SerializeField] DroneInspectorController drone;
    [SerializeField] YardLidarScanner scanner;
    [SerializeField] Vector2Int pipSize = new(512, 288);
    [SerializeField] int logLines = 8;
    [Tooltip("조선소 드론 모드처럼 나가는 키가 있으면 도움말 끝에 붙임")]
    public string ExitHint = "";

    RenderTexture rt;
    GUIStyle box, title, line, small, center;

    void Awake()
    {
        if (drone == null) drone = GetComponent<DroneInspectorController>();
        if (scanner == null) scanner = GetComponent<YardLidarScanner>();
    }

    void OnEnable()
    {
        var cam = drone != null ? drone.GimbalCamera : null;
        if (cam == null) return;
        if (rt == null) { rt = new RenderTexture(pipSize.x, pipSize.y, 16) { name = "RT_GimbalPip" }; rt.Create(); }
        cam.targetTexture = rt;
        cam.enabled = true;
    }

    void OnDisable()
    {
        var cam = drone != null ? drone.GimbalCamera : null;
        if (cam != null) cam.enabled = false;
    }

    void OnDestroy() { if (rt != null) { rt.Release(); Destroy(rt); } }

    void Styles()
    {
        if (box != null) return;
        var bg = new Texture2D(1, 1); bg.SetPixel(0, 0, new Color(0.08f, 0.08f, 0.09f, 0.78f)); bg.Apply();
        box = new GUIStyle(GUI.skin.box) { normal = { background = bg }, padding = new RectOffset(10, 10, 8, 8) };
        title = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.6f, 0.25f) } };
        line = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true, wordWrap = false, normal = { textColor = Color.white } };
        small = new GUIStyle(line) { fontSize = 12, normal = { textColor = new Color(0.8f, 0.82f, 0.85f) } };
        center = new GUIStyle(line) { alignment = TextAnchor.MiddleCenter, fontSize = 14 };
    }

    void OnGUI()
    {
        if (drone == null) return;
        UiFont.Apply();
        Styles();
        float w = Screen.width, h = Screen.height;

        // 위 가운데 상태
        string mode = drone.AutoMode ? "<color=#FFB347>자동 순찰</color>" : "수동 조종";
        string status = $"{mode} · {drone.StateText} · 고도 {drone.Altitude:F1} m · 속도 {drone.Speed:F1} m/s";
        if (drone.BlockReason != null) status += $"\n<color=#FF6B5B>비행 금지: {drone.BlockReason}</color>";
        float sw = Mathf.Min(720f, w - 40f), sh = drone.BlockReason != null ? 50f : 30f;
        GUI.Box(new Rect((w - sw) / 2f, 10f, sw, sh), GUIContent.none, box);
        GUI.Label(new Rect((w - sw) / 2f, 10f, sw, sh), status, center);

        // 왼쪽 위 스캔 로그
        if (scanner != null)
        {
            var recent = scanner.Log.Recent(logLines);
            float lw = Mathf.Min(460f, w * 0.42f), lh = 44f + Mathf.Max(1, recent.Count) * 52f;   // 한 대상 = 이름 줄 + 설명 줄 (IMGUI 줄 높이 약 22 + 20, 간격 포함)
            var r = new Rect(10f, 10f, lw, lh);
            GUI.Box(r, GUIContent.none, box);
            GUILayout.BeginArea(new Rect(r.x + 10f, r.y + 6f, r.width - 20f, r.height - 10f));
            GUILayout.Label($"라이다 스캔 로그 · 대상 {scanner.Log.UniqueCount}개 · 광선 {scanner.RaysPerScan}개 중 {scanner.HitsLastScan}개 맞음", title);
            if (recent.Count == 0) GUILayout.Label(drone.Docked ? "스테이션에 있음 (이륙하면 스캔 시작)" : "점검 대상 없음 (Inspectable)", small);
            float now = Time.time;
            foreach (var e in recent)
            {
                bool live = now - e.LastSeen < 0.3f;
                string name = live ? $"<color=#FFB347><b>{e.Name}</b></color>" : $"<b>{e.Name}</b>";
                GUILayout.Label($"{name}  {e.Distance:F1} m  ({e.Point.x:F1}, {e.Point.y:F1}, {e.Point.z:F1})", line);
                GUILayout.Label(string.IsNullOrEmpty(e.Detail) ? $"맞은 횟수 {e.Hits}" : $"{e.Detail} · 맞은 횟수 {e.Hits}", small);
            }
            GUILayout.EndArea();
        }

        // 오른쪽 아래 PIP
        if (rt != null)
        {
            float pw = Mathf.Min(pipSize.x, w * 0.36f), ph = pw * pipSize.y / pipSize.x;
            var pr = new Rect(w - pw - 14f, h - ph - 34f, pw, ph);
            GUI.Box(new Rect(pr.x - 4f, pr.y - 4f, pr.width + 8f, pr.height + 30f), GUIContent.none, box);
            GUI.DrawTexture(pr, rt, ScaleMode.ScaleToFit, false);
            var c = pr.center;   // 조준선
            GUI.DrawTexture(new Rect(c.x - 10f, c.y, 20f, 1f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(c.x, c.y - 10f, 1f, 20f), Texture2D.whiteTexture);
            GUI.Label(new Rect(pr.x, pr.yMax + 2f, pr.width, 22f), $"짐벌 카메라 · 피치 {drone.GimbalPitch:F0}° · 요 {drone.GimbalYaw:F0}° · FOV {drone.Fov:F0}°", small);
        }

        // 왼쪽 아래 조작 키
        string help = drone.AutoMode
            ? "Tab 수동으로 · H 복귀·착륙 · 왼쪽 드래그 카메라 돌리기 · 휠 짐벌 줌"
            : "W/S 앞뒤 · A/D 좌우 · Q/E 회전 · Space 상승(스테이션에서는 이륙) · Ctrl 하강 · Shift 빠르게\n오른쪽 드래그 짐벌 · 휠 줌 · 왼쪽 드래그 카메라 · Tab 자동 순찰 · H 복귀·착륙";
        if (!string.IsNullOrEmpty(ExitHint)) help += " · " + ExitHint;
        float hw = Mathf.Min(620f, w * 0.55f);
        var hr = new Rect(10f, h - 62f, hw, 52f);
        GUI.Box(hr, GUIContent.none, box);
        GUI.Label(new Rect(hr.x + 10f, hr.y + 6f, hr.width - 20f, hr.height - 8f), help, new GUIStyle(small) { wordWrap = true });
    }
}
