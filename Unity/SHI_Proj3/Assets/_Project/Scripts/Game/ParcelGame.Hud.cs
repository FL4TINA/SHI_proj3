using System.Linq;
using UnityEngine;

/// <summary>택배 검사 게임 화면 (IMGUI, 높이 720 기준으로 늘임). 규칙 · 상태는 ParcelGame.cs</summary>
public partial class ParcelGame
{
    float Scale => Mathf.Min(Screen.height / 720f, Screen.width / 960f);
    float W => Screen.width / Scale;
    float ViewH => Screen.height / Scale;

    GUIStyle title, head, body16, small, center, button, panel;
    Texture2D dark, white;
    string toast; bool toastGood; float toastUntil;
    bool showRules = true;
    Vector2 scroll;

    const string Yellow = "#FFC400", Green = "#8DF29A", Red = "#FF9A73";

    void Say(string text, bool good) { toast = text; toastGood = good; toastUntil = Time.unscaledTime + 4f; }

    void Styles()
    {
        if (panel != null && dark != null) return;
        Texture2D Tex(Color c) { var t = new Texture2D(1, 1); t.SetPixel(0, 0, c); t.Apply(); return t; }
        dark = Tex(new Color(0.1f, 0.09f, 0.08f, 0.88f)); white = Tex(Color.white);
        GUIStyle L(int size, FontStyle f = FontStyle.Normal) => new(GUI.skin.label) { fontSize = size, fontStyle = f, wordWrap = true, richText = true, normal = { textColor = Color.white } };
        title = L(28, FontStyle.Bold); head = L(19, FontStyle.Bold); body16 = L(16); small = L(13);
        small.normal.textColor = new Color(0.8f, 0.78f, 0.74f);
        center = L(17, FontStyle.Bold); center.alignment = TextAnchor.MiddleCenter;
        button = new GUIStyle(GUI.skin.button) { fontSize = 17, richText = true, padding = new RectOffset(10, 10, 10, 10) };
        panel = new GUIStyle(GUI.skin.box) { padding = new RectOffset(16, 16, 12, 12) };
        panel.normal.background = dark;
    }

    void OnGUI()
    {
        UiFont.Apply();
        Styles();
        GUI.matrix = Matrix4x4.Scale(new Vector3(Scale, Scale, 1f));
        switch (Now)
        {
            case Phase.Loading: GUI.Label(new Rect(0f, ViewH / 2f - 30f, W, 60f), Error == null ? "불러오는 중…" : "불러오기 실패: " + Error, center); break;
            case Phase.Title: DrawTitle(); break;
            case Phase.Work: DrawWork(); break;
            case Phase.Result: DrawResult(); break;
        }
    }

    void DrawTitle()
    {
        float h = 330f + Today.Rules.Count * 26f;
        GUILayout.BeginArea(new Rect(W / 2f - 270f, (ViewH - h) / 2f, 540f, h), GUIContent.none, panel);
        GUILayout.Label($"{Today.Day}일째 근무", title);
        GUILayout.Label($"택배 {Today.Cases.Length}개를 검사해 트럭 시간 안에 분류하세요.", body16);
        GUILayout.Space(8);
        GUILayout.Label("오늘의 기준", head);
        foreach (var r in Today.Rules) GUILayout.Label("· " + Today.Describe(r) + (Today.IsNew(r) ? $"  <color={Yellow}>새 기준</color>" : ""), body16);
        GUILayout.Space(8);
        GUILayout.Label("라벨의 치수는 AI가 잰 값이라 틀릴 수 있습니다. 확신도가 낮으면 줄자로 꼭 재 보세요.", small);
        GUILayout.Label("이동 WASD · 집기/놓기 클릭 · 밀기/당기기 휠 · 돌리기 Q E R · 줄자 F 누르고 있기 · 승인 1 · 거부 2", small);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("<b>근무 시작</b>", button)) { Begin(); GUIUtility.ExitGUI(); }
        GUILayout.EndArea();
    }

    void DrawWork()
    {
        // 위: 날짜 · 남은 시간 · 분류한 개수
        int t = Mathf.CeilToInt(TimeLeft);
        var top = new Rect(W / 2f - 190f, 10f, 380f, 38f);
        GUI.Box(top, GUIContent.none, panel);
        GUI.Label(top, $"{Today.Day}일째     트럭 출발까지 <color={(t < 60 ? Red : Yellow)}>{t / 60}:{t % 60:00}</color>     {parcels.Count(Sorted)} / {parcels.Count}", center);

        if (showRules)
        {
            float h = 62f + Today.Rules.Count * 40f;
            GUILayout.BeginArea(new Rect(12f, 10f, 260f, h), GUIContent.none, panel);
            GUILayout.Label("오늘의 기준  <size=12>Tab 숨기기</size>", head);
            foreach (var r in Today.Rules) GUILayout.Label("· " + Today.Describe(r), small);
            GUILayout.EndArea();
        }

        foreach (var b in bins)
        {
            int n = parcels.Count(p => BinOf(p) == b);
            Tag(b.transform.TransformPoint(b.innerCenter + Vector3.up * (b.innerSize.y / 2f + 0.25f)), $"{b.Title}\n<size=13>{n}개</size>", 9f);
        }
        Tag(unload + new Vector3(2f * UnloadStep, 1.1f, UnloadStep), "하역 자리", 12f);
        Tag(ScaleTop + new Vector3(0f, 0.02f, -0.36f), OnScale != null ? $"<color={Green}>{OnScale.Case.TrueKg:0.0} kg</color>" : "저울", 5f);
        Tag(departButton.bounds.center + Vector3.up * 0.35f, "트럭 보내기", 6f);
        if (reading is { } m) Tag(m.mid, $"<color={Yellow}>{m.cm:0.#} cm</color>", 9f);

        var target = Held != null ? Held : aimed;
        if (target != null) DrawLabel(target);

        // 조준점
        GUI.DrawTexture(new Rect(W / 2f - 2f, ViewH / 2f - 2f, 4f, 4f), white);
        string hint = Cursor.lockState != CursorLockMode.Locked ? "화면을 클릭하면 시선이 고정됩니다"
            : Held != null ? "클릭 놓기 · 휠 밀기/당기기 · Q E R 돌리기 · 1 승인 · 2 거부"
            : aimButton ? "클릭 = 트럭 보내기"
            : aimed != null ? "클릭 집기 · F 줄자 · 1 승인 · 2 거부"
            : null;
        if (hint != null) { var r = new Rect(W / 2f - 270f, ViewH - 52f, 540f, 36f); GUI.Box(r, GUIContent.none, panel); GUI.Label(r, hint, center); }
        if (toast != null && Time.unscaledTime < toastUntil)
        {
            var r = new Rect(W / 2f - 270f, ViewH - 96f, 540f, 36f);
            GUI.Box(r, GUIContent.none, panel);
            GUI.Label(r, $"<color={(toastGood ? Green : Red)}>{toast}</color>", center);
        }
    }

    /// <summary>오른쪽 라벨 카드: 적힌 값 + 직접 잰 값</summary>
    void DrawLabel(GameParcel p)
    {
        var c = p.Case;
        GUILayout.BeginArea(new Rect(W - 282f, 10f, 270f, 330f), GUIContent.none, panel);
        GUILayout.Label($"라벨 {c.Id}", head);
        GUILayout.Label(c.Contents, small);
        GUILayout.Space(4);
        GUILayout.Label($"{c.Camp} 캠프 · <color={Yellow}>{ParcelCase.ShipName(c.Ship)}</color>", head);
        GUILayout.Label($"무게  <b>{c.LabelKg:0.0} kg</b>", body16);
        GUILayout.Label($"치수  <b>{ParcelDay.Dims(c.LabelDims)}</b> cm", body16);
        bool low = c.Confidence < ItemDto.LowConfidenceThreshold;
        GUILayout.Label($"AI 확신도 {c.Confidence:P0}" + (low ? $"  <color={Red}>낮음</color>" : ""), small);
        GUILayout.Space(6);
        GUILayout.Label("직접 잰 값", small);
        var edges = Enumerable.Range(0, 3).Where(a => p.Measured[a]).Select(a => TapeCm(p, a)).OrderByDescending(v => v).Select(v => $"{v:0.#}").ToArray();
        GUILayout.Label($"저울  {(p.Weighed is { } kg ? $"{kg:0.0} kg" : "-")}", body16);
        GUILayout.Label($"줄자  {(edges.Length > 0 ? string.Join(" · ", edges) + " cm" : "-")}", body16);
        GUILayout.FlexibleSpace();
        GUILayout.Label(p.Stamp switch { Stamp.Approved => $"<color={Green}>승인 도장</color>", Stamp.Rejected => $"<color={Red}>거부 도장</color>", _ => "도장 없음" }, head);
        GUILayout.EndArea();
    }

    void Tag(Vector3 world, string text, float within)
    {
        Vector3 p = cam.WorldToScreenPoint(world);
        if (p.z <= 0.1f || p.z > within) return;
        var r = new Rect(p.x / Scale - 70f, (Screen.height - p.y) / Scale - 22f, 140f, 44f);
        // 밝은 바닥 위에서도 읽히게 그림자 한 겹
        var shadow = r; shadow.position += Vector2.one * 1.5f;
        var c = GUI.color; GUI.color = new Color(0f, 0f, 0f, 0.9f);
        GUI.Label(shadow, System.Text.RegularExpressions.Regex.Replace(text, "</?color[^>]*>", ""), center);
        GUI.color = c;
        GUI.Label(r, text, center);
    }

    void DrawResult()
    {
        float h = Mathf.Min(ViewH - 40f, 600f);
        GUILayout.BeginArea(new Rect(W / 2f - 300f, (ViewH - h) / 2f, 600f, h), GUIContent.none, panel);
        int ok = report.Count(r => r.Item2 == ParcelDay.Outcome.Correct);
        GUILayout.Label($"{Today.Day}일째 결과   <color={Yellow}>{ok} / {report.Count}</color>", title);
        int Count(ParcelDay.Outcome o) => report.Count(r => r.Item2 == o);
        GUILayout.Label($"잘못 승인 {Count(ParcelDay.Outcome.WrongApprove)} · 잘못 거부 {Count(ParcelDay.Outcome.WrongReject)} · 잘못 분류 {Count(ParcelDay.Outcome.WrongBin)} · 못 끝냄 {Count(ParcelDay.Outcome.Left)}", body16);
        GUILayout.Space(8);
        scroll = GUILayout.BeginScrollView(scroll);
        if (ok == report.Count) GUILayout.Label($"<color={Green}>하나도 틀리지 않았어요!</color>", head);
        foreach (var (p, o, why) in report)
            if (o != ParcelDay.Outcome.Correct) GUILayout.Label($"<b>{p.Case.Id}</b>  <color={Red}>{why}</color>", body16);
        GUILayout.EndScrollView();
        if (GUILayout.Button("<b>다음 날</b>", button)) { Load(Today.Day + 1); GUIUtility.ExitGUI(); }
        if (GUILayout.Button("같은 날 다시", button)) { Load(Today.Day); GUIUtility.ExitGUI(); }
        GUILayout.EndArea();
    }
}
