using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>오른쪽 위 「화면」 버튼과 패널 목록. 다른 화면보다 앞에 그린다 (GUI.depth)</summary>
public class HudPanelMenu : MonoBehaviour
{
    [SerializeField] Key toggleKey = Key.U;
    bool open;
    GUIStyle box, head, item, button;

    public static float ButtonHeight => 26f;

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && kb[toggleKey].wasPressedThisFrame) open = !open;
    }

    void OnGUI()
    {
        GUI.depth = -10;
        UiFont.Apply();
        if (box == null)
        {
            var bg = new Texture2D(1, 1); bg.SetPixel(0, 0, new Color(0.08f, 0.08f, 0.09f, 0.9f)); bg.Apply();
            box = new GUIStyle(GUI.skin.box) { normal = { background = bg }, padding = new RectOffset(10, 10, 8, 8) };
            head = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.65f, 0.3f) } };
            item = new GUIStyle(GUI.skin.toggle) { fontSize = 13 };
            button = new GUIStyle(GUI.skin.button) { fontSize = 13 };
        }
        var br = new Rect(Screen.width - 92f, 8f, 84f, ButtonHeight);
        if (GUI.Button(br, open ? $"화면 ▴ ({toggleKey})" : $"화면 ▾ ({toggleKey})", button)) open = !open;
        if (!open) return;

        int groups = 0; string last = null;
        foreach (var e in HudPanels.Entries) if (e.Group != last) { groups++; last = e.Group; }
        float h = 16f + HudPanels.Entries.Count * 22f + groups * 22f + 30f;
        var r = new Rect(Screen.width - 232f, br.yMax + 4f, 224f, h);
        GUI.Box(r, GUIContent.none, box);
        GUILayout.BeginArea(new Rect(r.x + 10f, r.y + 8f, r.width - 20f, r.height - 12f));
        last = null;
        foreach (var e in HudPanels.Entries)
        {
            if (e.Group != last) { GUILayout.Label(e.Group, head); last = e.Group; }
            bool on = HudPanels.On(e.Key);
            bool now = GUILayout.Toggle(on, " " + e.Label, item);
            if (now != on) HudPanels.Set(e.Key, now);
        }
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("모두 켜기", button)) HudPanels.SetAll(true);
        if (GUILayout.Button("모두 끄기", button)) HudPanels.SetAll(false);
        if (GUILayout.Button("처음대로", button)) HudPanels.ResetDefaults();
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }
}
