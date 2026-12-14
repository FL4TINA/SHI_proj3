using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 화면 패널 켜고 끄기 (2026-12-14). 패널마다 이름(키)을 정해 두고 HudPanels.On(키)로 그릴지 묻는다.
/// 상태는 PlayerPrefs에 저장 (WebGL에서도 새로고침 뒤 유지).
/// 메뉴: 오른쪽 위 「화면」 버튼 또는 U 키 → 패널 목록 체크. HudPanelMenu 컴포넌트가 그린다 (장면에 하나)
/// </summary>
public static class HudPanels
{
    public struct Entry { public string Key, Label, Group; public bool Default; }

    static readonly List<Entry> entries = new();
    static readonly Dictionary<string, bool> state = new();

    public static IReadOnlyList<Entry> Entries => entries;

    /// <summary>패널 등록 (여러 번 불러도 한 번만). 그룹은 메뉴에서 묶어 보여 줄 제목</summary>
    public static void Register(string key, string label, string group, bool defaultOn = true)
    {
        foreach (var e in entries) if (e.Key == key) return;
        entries.Add(new Entry { Key = key, Label = label, Group = group, Default = defaultOn });
    }

    public static bool On(string key)
    {
        if (state.TryGetValue(key, out bool v)) return v;
        bool def = true;
        foreach (var e in entries) if (e.Key == key) def = e.Default;
        v = PlayerPrefs.GetInt("hud." + key, def ? 1 : 0) == 1;
        state[key] = v;
        return v;
    }

    public static void Set(string key, bool on)
    {
        state[key] = on;
        PlayerPrefs.SetInt("hud." + key, on ? 1 : 0);
    }

    public static void Toggle(string key) => Set(key, !On(key));

    public static void SetAll(bool on) { foreach (var e in entries) Set(e.Key, on); }

    public static void ResetDefaults() { foreach (var e in entries) Set(e.Key, e.Default); }
}
