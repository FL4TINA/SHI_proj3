using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// IMGUI 패널을 창처럼: 위 머리줄(HeaderH)을 끌면 옮겨지고, 오른쪽 위 X를 누르면 닫힌다 (2026-12-22 사용자 요청).
/// 패널은 지금처럼 기본 자리(def)를 계산해 넘기고, 한 번 끌면 그 뒤로는 끈 자리에 그린다 (Play 동안만 기억).
///
/// 쓰는 순서 (OnGUI 안):
///   var r = HudWindow.Place(key, defaultRect);          // 끈 자리 · 화면 안으로
///   if (HudWindow.Handle(key, r)) { 닫기; return; }     // 내용보다 먼저: 머리줄 · X 누름을 먼저 가져감
///   ... 내용 그리기 (머리줄 높이만큼 제목) ...
///   HudWindow.End(key, r 또는 실제 그린 크기);           // X 그리기 + 크기 기억 (마우스가 패널 위인지 판단용)
///
/// OrbitCamera는 IsOver로 패널 위 드래그 · 휠을 무시한다 (패널을 끌 때 카메라가 같이 돌지 않게)
/// </summary>
public static class HudWindow
{
    public const float HeaderH = 20f;

    static readonly Dictionary<string, Vector2> moved = new();
    static readonly Dictionary<string, Vector2> sizes = new();
    static readonly Dictionary<string, (Rect r, int frame)> drawn = new();
    static string dragging;
    static Vector2 grab;
    static GUIStyle closeStyle, grip;

    /// <summary>패널 자리: 끈 적이 있으면 끈 자리(크기는 def), 화면 밖으로 안 나가게</summary>
    public static Rect Place(string key, Rect def)
    {
        if (moved.TryGetValue(key, out var p)) def.position = p;
        float h = sizes.TryGetValue(key, out var s) ? Mathf.Min(s.y, def.height) : HeaderH;
        def.x = Mathf.Clamp(def.x, 0f, Mathf.Max(0f, Screen.width - def.width));
        def.y = Mathf.Clamp(def.y, 0f, Mathf.Max(0f, Screen.height - Mathf.Max(HeaderH, h)));
        return def;
    }

    /// <summary>끈 자리를 잊고 기본 자리로</summary>
    public static void ResetPosition(string key) => moved.Remove(key);

    public static bool Moved(string key) => moved.ContainsKey(key);

    static Rect CloseRect(Rect r) => new(r.xMax - 22f, r.y + 2f, 20f, HeaderH - 2f);

    /// <summary>머리줄 끌기 · X 누름 처리. X를 눌렀으면 true (그 패널을 닫음). 내용보다 먼저 부른다</summary>
    /// <param name="reserveRight">머리줄 오른쪽에서 끌기에서 뺄 폭 (그 자리에 다른 버튼이 있을 때)</param>
    public static bool Handle(string key, Rect r, bool closable = true, float reserveRight = 0f)
    {
        var e = Event.current;
        var head = new Rect(r.x, r.y, r.width - (closable ? 24f : 0f) - reserveRight, HeaderH);
        switch (e.type)
        {
            case EventType.MouseDown when e.button == 0 && closable && CloseRect(r).Contains(e.mousePosition):
                e.Use();
                return true;
            case EventType.MouseDown when e.button == 0 && head.Contains(e.mousePosition):
                dragging = key;
                grab = e.mousePosition - r.position;
                e.Use();
                break;
            case EventType.MouseDrag when dragging == key:
                moved[key] = e.mousePosition - grab;
                e.Use();
                break;
            case EventType.MouseUp when dragging == key:
                dragging = null;
                e.Use();
                break;
        }
        return false;
    }

    /// <summary>X · 끄는 자리 표시를 그리고, 그린 크기를 기억한다 (r = 실제로 그린 패널 상자)</summary>
    public static void End(string key, Rect r, bool closable = true)
    {
        if (Event.current.type != EventType.Repaint) return;
        sizes[key] = r.size;
        drawn[key] = (r, Time.frameCount);
        if (closeStyle == null)
        {
            closeStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            closeStyle.normal.textColor = new Color(0.85f, 0.85f, 0.85f);
            closeStyle.hover.textColor = new Color(1f, 0.45f, 0.4f);
            grip = new GUIStyle(GUI.skin.label) { fontSize = 9, alignment = TextAnchor.MiddleCenter };
            grip.normal.textColor = new Color(1f, 1f, 1f, 0.35f);
        }
        if (closable)
        {
            var c = CloseRect(r);
            bool over = c.Contains(Event.current.mousePosition);
            var old = GUI.color;
            GUI.color = over ? new Color(0.75f, 0.2f, 0.18f, 0.9f) : new Color(1f, 1f, 1f, 0.12f);
            GUI.DrawTexture(c, Texture2D.whiteTexture);
            GUI.color = old;
            GUI.Label(c, "X", closeStyle);
        }
        // 머리줄 가운데 끄는 자리 표시 (점 몇 개)
        GUI.Label(new Rect(r.center.x - 20f, r.y, 40f, 10f), "• • •", grip);
    }

    /// <summary>화면 점(GUI 좌표, 위가 0)이 지난 프레임에 그린 패널 위인가</summary>
    public static bool IsOverGui(Vector2 guiPos)
    {
        int f = Time.frameCount;
        foreach (var kv in drawn)
            if (f - kv.Value.frame <= 2 && kv.Value.r.Contains(guiPos)) return true;
        return dragging != null;
    }

    /// <summary>Input System 마우스 좌표(아래가 0)로</summary>
    public static bool IsOverScreen(Vector2 screenPos) => IsOverGui(new Vector2(screenPos.x, Screen.height - screenPos.y));
}
