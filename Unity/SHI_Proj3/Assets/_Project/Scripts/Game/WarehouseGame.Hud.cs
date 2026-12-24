using System.Linq;
using UnityEngine;

/// <summary>물류센터 게임 화면 (IMGUI, 높이 720 기준으로 늘임). 규칙 · 상태는 WarehouseGame.cs</summary>
public partial class WarehouseGame
{
    const float H = 720f;
    float W => Screen.width / Scale;
    float Scale => Mathf.Min(Screen.height / H, Screen.width / 960f);
    /// <summary>왼쪽 작업 · 정산 패널의 오른쪽 끝</summary>
    float PanelRight => Now == Phase.Result ? 450f : 312f;
    float ViewH => Screen.height / Scale;

    GUIStyle title, head, body, small, button, panel, center;
    Texture2D dark;
    string toast; bool toastGood; float toastUntil;
    Vector2 scroll;
    Rect uiRect;            // 마우스가 이 위면 3D 클릭으로 안 침

    void Say(string text, bool good) { toast = text; toastGood = good; toastUntil = Time.unscaledTime + 4f; }

    bool OverUi(Vector2 screen) => uiRect.Contains(new Vector2(screen.x, Screen.height - screen.y) / Scale);

    void Styles()
    {
        if (panel != null && dark != null) return;
        dark = new Texture2D(1, 1); dark.SetPixel(0, 0, new Color(0.1f, 0.09f, 0.08f, 0.9f)); dark.Apply();
        GUIStyle L(int size, FontStyle f = FontStyle.Normal) => new(GUI.skin.label) { fontSize = size, fontStyle = f, wordWrap = true, richText = true, normal = { textColor = Color.white } };
        title = L(30, FontStyle.Bold); head = L(20, FontStyle.Bold); body = L(16); small = L(13);
        small.normal.textColor = new Color(0.8f, 0.78f, 0.74f);
        center = L(18, FontStyle.Bold); center.alignment = TextAnchor.MiddleCenter;
        button = new GUIStyle(GUI.skin.button) { fontSize = 16, wordWrap = true, richText = true, padding = new RectOffset(10, 10, 9, 9) };
        panel = new GUIStyle(GUI.skin.box) { padding = new RectOffset(18, 18, 14, 14) };
        panel.normal.background = dark;
    }

    void OnGUI()
    {
        UiFont.Apply();
        Styles();
        GUI.matrix = Matrix4x4.Scale(new Vector3(Scale, Scale, 1f));
        uiRect = default;
        switch (Now)
        {
            case Phase.Loading: GUI.Label(new Rect(0, ViewH / 2f - 20f, W, 60f), Error == null ? "불러오는 중…" : "불러오기 실패: " + Error, center); break;
            case Phase.Title: DrawTitle(); break;
            case Phase.Walk: DrawWalk(); break;
            case Phase.Result: DrawResult(); break;
            default: DrawWork(); break;
        }
        if (Now >= Phase.Walk && Now <= Phase.Load) DrawTop();
        if (toast != null && Time.unscaledTime < toastUntil && Now != Phase.Result)
        {
            var r = new Rect(W / 2f - 230f, 58f, 460f, 44f);
            GUI.Box(r, GUIContent.none, panel);
            center.normal.textColor = toastGood ? new Color(0.55f, 0.95f, 0.6f) : new Color(1f, 0.6f, 0.45f);
            GUI.Label(r, toast, center);
            center.normal.textColor = Color.white;
        }
    }

    void Area(Rect r) { uiRect = r; GUILayout.BeginArea(r, GUIContent.none, panel); }

    void DrawTop()
    {
        var r = new Rect(W / 2f - 230f, 10f, 460f, 40f);
        GUI.Box(r, GUIContent.none, panel);
        string steps = string.Join("  ›  ", spots.Select((s, i) => i == Step ? $"<color=#FFC400>{s.title}</color>" : i < Step ? $"<color=#7FBF87>{s.title}</color>" : s.title));
        int t = Mathf.FloorToInt(Stats.Seconds);
        GUI.Label(r, $"{steps}     {t / 60}:{t % 60:00}", center);
    }

    void DrawTitle()
    {
        Area(new Rect(W / 2f - 270f, ViewH / 2f - 215f, 540f, 430f));
        GUILayout.Label("물류센터 하루", title);
        GUILayout.Label("물건을 받아서 트럭에 실을 때까지, 네 가지 일을 직접 합니다.", body);
        GUILayout.Space(8);
        GUILayout.Label("<b>1 검수</b>  AI가 잰 치수가 맞는지 눈금으로 확인", body);
        GUILayout.Label("<b>2 진열</b>  폭 · 높이 · 하중이 맞는 선반 단에 넣기", body);
        GUILayout.Label("<b>3 포장</b>  물품 두 개가 들어가는 가장 알맞은 상자 고르기", body);
        GUILayout.Label("<b>4 적재</b>  택배 12개를 롤테이너에 무너지지 않게 쌓기", body);
        GUILayout.Space(8);
        GUILayout.Label("검수에서 놓친 치수는 진열과 포장에서 문제를 일으킵니다.", small);
        GUILayout.Label("이동: WASD · 마우스    작업 시작: E    걷지 않고 바로 가기: N", small);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("<b>일 시작</b>", button)) Begin();
        GUILayout.Label($"문제 번호 {Round.Seed}", small);
        GUILayout.EndArea();
    }

    void DrawWalk()
    {
        float d = DistanceToSpot;
        var r = new Rect(W / 2f - 230f, ViewH - 96f, 460f, 66f);
        GUI.Box(r, GUIContent.none, panel);
        GUI.Label(r, d < 3f ? $"<color=#FFC400>E</color>  {spots[Step].title} 시작" : $"노란 원으로 이동: {spots[Step].title} ({d:0} m)\n<size=13>N 바로 가기 · 화면 클릭 = 시선 고정</size>", center);
        // 갈 곳 방향 표시
        Vector3 p = cam.WorldToScreenPoint(spots[Step].stand + Vector3.up * 2.2f);
        if (p.z > 0f) GUI.Label(new Rect(p.x / Scale - 80f, (Screen.height - p.y) / Scale - 20f, 160f, 40f), $"<color=#FFC400>▼ {spots[Step].title}</color>", center);
    }

    void DrawWork()
    {
        Area(new Rect(12f, 62f, 300f, ViewH - 74f));
        switch (Now)
        {
            case Phase.Inspect: DrawInspect(); break;
            case Phase.Slot: DrawSlot(); break;
            case Phase.Pack: DrawPack(); break;
            case Phase.Load: DrawLoad(); break;
        }
        GUILayout.EndArea();
        if (Now == Phase.Slot) DrawRackTags();
    }

    void ItemLines(GameRound.Lot l)
    {
        string name = string.IsNullOrEmpty(l.Item.name) ? l.Item.item_id : l.Item.name;
        GUILayout.Label(name.Length > 40 ? name.Substring(0, 40) + "…" : name, head);
    }

    void DrawInspect()
    {
        var l = CurrentLot;
        GUILayout.Label($"검수 {Index + 1} / {Round.Lots.Length}", small);
        ItemLines(l);
        GUILayout.Space(6);
        GUILayout.Label("AI가 잰 치수 (긴 × 중간 × 높이)", small);
        GUILayout.Label($"<b>{Dims(l.Item.dims_cm)}</b> cm", head);
        GUILayout.Label($"확신도 {l.Item.confidence:P0}" + (l.Item.IsLowConfidence ? "  <color=#FF9A73>낮음</color>" : ""), body);
        GUILayout.Space(10);
        GUILayout.Label("눈금 한 칸은 10 cm입니다. 물건은 왼쪽 앞 모서리에 맞춰 놓여 있어요.", body);
        GUILayout.Label($"한 변이라도 {GameRound.WrongDimCm:0} cm 넘게 다르면 다시 재야 합니다.", body);
        GUILayout.Label("드래그 = 둘러보기 · 휠 = 확대", small);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("<b>통과</b>", button)) { Inspect(false); GUIUtility.ExitGUI(); }
        if (GUILayout.Button($"다시 측정 (+{GameScoring.RemeasureSeconds:0}초)", button)) { Inspect(true); GUIUtility.ExitGUI(); }
    }

    void DrawSlot()
    {
        var l = CurrentLot;
        GUILayout.Label($"진열 {Index + 1} / {Round.Lots.Length}", small);
        ItemLines(l);
        GUILayout.Label($"{l.Qty}개 · 장부 치수 {Dims(l.Recorded)} cm", body);
        GUILayout.Label($"모두 {l.Qty * l.Item.weight_kg:0.#} kg" + (l.Item.liquid ? " · 액체 (세워서)" : "") + (l.Item.fragile ? " · <color=#FF9A73>파손주의</color>" : ""), body);
        GUILayout.Label($"출고 빈도 <b>{l.Item.grade}등급</b>: " + (l.Item.grade == "A" ? "자주 나감 → 가까운 선반" : l.Item.grade == "C" ? "가끔 나감 → 먼 선반" : "보통 → 중간 · 먼 선반"), body);
        GUILayout.Space(10);
        if (hoverRack >= 0)
        {
            var rk = Round.Racks[hoverRack]; int i = hoverLevel - 1;
            var n = GameRound.Need(l, hoverLevel);
            GUILayout.Label($"{rk.Name} {hoverLevel}단", head);
            GUILayout.Label($"단 높이  {GameRound.Spec.LevelHeightCm(hoverLevel):0} cm\n남은 폭  {GameRound.Spec.InnerWidthCm - rk.UsedWidth[i]:0} cm\n남은 하중  {GameRound.Spec.LevelLoadKg(hoverLevel) - rk.UsedKg[i]:0} kg", body);
            GUILayout.Space(4);
            GUILayout.Label(n.Layers < 1 ? $"필요한 높이  {n.HeightCm:0} cm" : $"필요한 높이  {n.HeightCm:0} cm ({n.Layers}층)\n필요한 폭  {n.WidthCm:0} cm\n무게  {n.Kg:0.#} kg", body);
        }
        else GUILayout.Label("선반 단에 마우스를 올려 남은 공간을 확인하고 클릭해서 넣으세요.", body);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("자리가 없어요 (동료에게 맡기기)", button)) { SkipLot(); GUIUtility.ExitGUI(); }
    }

    void DrawRackTags()
    {
        for (int k = 0; k < rackViews.Count; k++)
        {
            Vector3 p = cam.WorldToScreenPoint(rackViews[k].position + new Vector3(0f, 2.2f, -0.5f));
            if (p.z > 0f) GUI.Label(new Rect(p.x / Scale - 90f, Mathf.Max(106f, (Screen.height - p.y) / Scale - 24f), 180f, 48f), $"{Round.Racks[k].Name}\n<size=13>스테이션까지 {Round.Racks[k].TripM:0} m</size>", center);
        }
    }

    void DrawPack()
    {
        var o = CurrentOrder;
        GUILayout.Label($"포장 {Index + 1} / {Round.Orders.Length} · 주문 {o.Id}", small);
        foreach (var l in o.Lots) { ItemLines(l); GUILayout.Label($"장부 치수 {Dims(l.Recorded)} cm" + (l.Item.fragile ? " · <color=#FF9A73>파손주의</color>" : ""), body); }
        GUILayout.Space(8);
        GUILayout.Label("두 물품이 함께 들어가는 상자를 고르세요. 채움률이 50 %보다 낮으면 과대포장입니다.", body);
        GUILayout.FlexibleSpace();
        for (int k = 0; k < o.Options.Length; k++)
            if (GUILayout.Button($"<b>{o.Options[k].box}</b>   {Dims(o.Options[k].box_size_cm)} cm", button)) { PackIn(k); GUIUtility.ExitGUI(); }
    }

    void DrawLoad()
    {
        GUILayout.Label($"적재 {Loader.Placed.Count} / {ParcelTotal}", head);
        GUILayout.Label($"적재율 {Metrics.FillRatio(Loader.Placed, Round.Container.InnerCm):P0}", body);
        GUILayout.Label("클릭 놓기 · R 돌리기 · Z 되돌리기 · 우클릭 드래그 둘러보기 · 휠 확대", small);
        GUILayout.Label("무거운 것은 아래, 파손주의(빨강)는 맨 위에.", small);
        GUILayout.Space(4);
        scroll = GUILayout.BeginScrollView(scroll);
        ParcelDto pick = null;
        foreach (var p in Loader.Waiting)
            if (GUILayout.Button($"{(p == held ? "<color=#FFC400>▶ </color>" : "")}<b>{p.parcel}</b>  {p.weight_kg:0.#} kg{(p.fragile ? "  <color=#FF9A73>파손주의</color>" : "")}\n<size=13>{Dims(p.dims_cm)} cm</size>", button)) pick = p;
        GUILayout.EndScrollView();
        if (pick != null) { Hold(pick); GUIUtility.ExitGUI(); }
        if (GUILayout.Button(Loader.Waiting.Count == 0 ? "<b>적재 끝 · 정산하기</b>" : $"여기까지 싣고 정산 ({Loader.Waiting.Count}개 남음)", button)) { Loader.Finish(); GUIUtility.ExitGUI(); }
    }

    void DrawResult()
    {
        float h = Mathf.Min(ViewH - 40f, 620f);
        Area(new Rect(20f, (ViewH - h) / 2f, 430f, h));
        GUILayout.BeginHorizontal();
        GUILayout.Label("정산", title); GUILayout.FlexibleSpace();
        GUILayout.Label($"<color=#FFC400>{Result.Grade}</color>", title);
        GUILayout.EndHorizontal();
        GUILayout.Label($"{Result.Total:N0}원", title);
        foreach (var r in Result.Rows)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{r.Label}  ×{r.Count}", body); GUILayout.FlexibleSpace();
            GUILayout.Label(r.Won >= 0 ? $"+{r.Won:N0}" : $"<color=#FF9A73>{r.Won:N0}</color>", body, GUILayout.Width(90f));
            GUILayout.EndHorizontal();
        }
        GUILayout.Space(6);
        int t = Mathf.FloorToInt(Stats.Seconds);
        GUILayout.Label($"작업 시간 {t / 60}:{t % 60:00} · 택배 {Result.Loaded} / {Result.Parcels} · 적재율 {Result.FillRatio:P0}", small);
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("<b>새 문제</b>", button)) { NewRound(0); GUIUtility.ExitGUI(); }
        if (GUILayout.Button("같은 문제 다시", button)) { NewRound(Round.Seed); GUIUtility.ExitGUI(); }
        GUILayout.EndArea();
    }
}
