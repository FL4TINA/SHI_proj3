using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 가상 조선소에 적치장 점검 드론 붙이기 (2026-12-14). ShipyardSite 오브젝트(ShipyardSim·ShipyardSiteHud와 같은 곳)에 붙인다.
///
///  - F: 드론 모드 들어가기/나오기. 들어가면 조선소 화면(ShipyardSiteHud)·오빗/1인칭 전환(Tab)을 끄고
///       메인 카메라가 드론을 3인칭으로 따라감, 드론 화면(DroneHud)·조종 입력을 켬. 나오면 원래 오빗으로
///       (드론 모드에서는 W/Space/Tab이 드론 조종이라 날씨·멈춤·1인칭 키와 겹치지 않게 하려는 것)
///  - 순찰 구역 = 적치장(ShipyardSiteLayout 공정 3). 그 안에 놓인 블록만 경유점이 됨
///  - 블록마다 "Inspectable" 태그 + 트리거 BoxCollider (SiteBlockInfo.EnsureInspectable). 블록은 시뮬레이션이 계속 만들고
///    옮기므로 1초마다 새 블록을 챙긴다 (Refill·굽기로 다시 만들어도 Play 때 다시 붙음)
///  - 비·눈(공정 정지와 같은 조건, SiteWeather.StopsWork)이면 비행 금지: 이륙 안 함, 날고 있으면 복귀
///  - 드론은 시뮬레이션 배속과 상관없이 실제 시간으로 난다 (점검 연출, 지표에는 안 들어감)
/// </summary>
public class SiteDroneMode : MonoBehaviour
{
    [SerializeField] DroneInspectorController drone;
    [SerializeField] DroneHud droneHud;
    [SerializeField] ShipyardSiteHud siteHud;
    [SerializeField] CameraModeSwitcher switcher;
    [SerializeField] OrbitCamera orbit;
    [SerializeField] Key toggleKey = Key.F;

    public bool Active { get; private set; }

    DroneChaseCamera chase;
    SiteWeather weather;
    float nextTagScan;

    void Start()
    {
        if (siteHud == null) siteHud = GetComponent<ShipyardSiteHud>();
        weather = GetComponent<SiteWeather>();
        if (drone == null) drone = FindAnyObjectByType<DroneInspectorController>();
        if (drone == null) { enabled = false; return; }
        if (droneHud == null) droneHud = drone.GetComponent<DroneHud>();
        if (orbit == null) orbit = FindAnyObjectByType<OrbitCamera>();
        if (switcher == null) switcher = FindAnyObjectByType<CameraModeSwitcher>();

        drone.SetPatrolArea(ShipyardSiteLayout.Stations[2].Area);
        drone.FlightBlocked = Blocked;
        drone.InputEnabled = false;
        if (droneHud != null) { droneHud.ExitHint = $"{toggleKey} 드론 모드 끝"; droneHud.enabled = false; }

        var cam = orbit != null ? orbit.GetComponent<Camera>() : Camera.main;
        chase = cam.GetComponent<DroneChaseCamera>();
        if (chase == null) chase = cam.gameObject.AddComponent<DroneChaseCamera>();
        chase.Target = drone.transform;
        chase.enabled = false;
        TagBlocks();
    }

    string Blocked()
    {
        if (weather == null) weather = GetComponent<SiteWeather>();
        if (weather == null || !SiteWeather.StopsWork(weather.Current)) return null;
        return SiteWeather.Names[(int)weather.Current] + " (공정 정지와 같은 조건)";
    }

    void TagBlocks()
    {
        foreach (var b in FindObjectsByType<SiteBlockInfo>()) b.EnsureInspectable(drone.InspectableTag);
    }

    void Update()
    {
        if (Time.unscaledTime >= nextTagScan) { nextTagScan = Time.unscaledTime + 1f; TagBlocks(); }
        var kb = Keyboard.current;
        if (kb != null && kb[toggleKey].wasPressedThisFrame) { if (Active) Exit(); else Enter(); }
    }

    public void Enter()
    {
        if (Active || drone == null) return;
        Active = true;
        if (switcher != null)
        {
            if (switcher.Current == CameraModeSwitcher.Mode.FirstPerson) switcher.EnterOrbit();
            switcher.enabled = false;   // Tab = 드론 자동 순찰
        }
        if (orbit != null) orbit.enabled = false;
        if (siteHud != null) siteHud.enabled = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        chase.enabled = true;
        chase.SnapToTarget();
        drone.InputEnabled = true;
        if (droneHud != null) droneHud.enabled = true;
    }

    public void Exit()
    {
        if (!Active) return;
        Active = false;
        drone.InputEnabled = false;   // 자동 순찰 중이면 계속 돎, 수동이면 그 자리 정지 비행
        if (droneHud != null) droneHud.enabled = false;
        chase.enabled = false;
        if (siteHud != null) siteHud.enabled = true;
        if (switcher != null) { switcher.enabled = true; switcher.EnterOrbit(); }
        else if (orbit != null) { orbit.enabled = true; orbit.SyncFromTransform(); }
    }

    void OnGUI()
    {
        if (Active || drone == null) return;
        UiFont.Apply();
        // 조선소 화면 오른쪽 아래 작은 안내: 드론이 어디서 뭘 하는지
        var r = new Rect(Screen.width - 330f, Screen.height - 34f, 320f, 26f);
        GUI.Box(r, $"{toggleKey} 드론 모드 · 드론: {drone.StateText}");
    }
}
