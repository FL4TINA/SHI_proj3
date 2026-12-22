using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 가상 조선소에 적치장 점검 드론 붙이기 (2026-12-14). ShipyardSite 오브젝트(ShipyardSim·ShipyardSiteHud와 같은 곳)에 붙인다.
///
///  - 드론 일 = 적치장 정사영상 촬영 (2026-12-14 변경, DroneSurvey): 격자 경로 자동 비행, 겹쳐 찍은 사진을 위에서 본 이미지로 합침.
///    수동 조종은 뺐다 (ManualControl = false). 촬영 시작·중단은 정사영상 패널 버튼, 드론 시점에서는 Tab
///  - 조선소 화면 위에 드론 화면을 겹쳐 보여 줌 (DroneHud.Overlay: 정사영상 아래 가운데, 드론 카메라·스캔 로그 오른쪽 아래).
///    패널마다 「화면」 메뉴(U)로 켜고 끔
///  - F: 드론 시점 들어가기/나오기. 들어가면 조선소 화면·오빗/1인칭 전환(Tab)을 끄고 메인 카메라가 드론을 따라감
///  - 촬영 구역 = 적치장(ShipyardSiteLayout 공정 3), 땅 높이 0. GCP 판 5개 (네 모서리 안쪽 8 m + 가운데)
///  - 블록마다 "Inspectable" 태그 + 트리거 BoxCollider (SiteBlockInfo.EnsureInspectable). 블록은 시뮬레이션이 계속 만들고
///    옮기므로 1초마다 새 블록을 챙긴다 (Refill·굽기로 다시 만들어도 Play 때 다시 붙음)
///  - 비·눈(야외 작업 정지와 같은 조건, SiteWeather.StopsWork)이면 비행 금지: 이륙 안 함, 날고 있으면 복귀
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
    DroneSurvey survey;
    SiteWeather weather;
    float nextTagScan;

    // 2026-12-22 사용자 요청: 화면이 복잡해서 드론 패널 · 광선 표시는 모두 꺼진 채 시작 (「화면」 메뉴 U로 켬, 「처음대로」도 꺼짐)
    static readonly string[] DronePanels = { DroneHud.PMosaic, DroneHud.PPip, DroneHud.PLog, DroneHud.PStatus, DroneHud.PHelp, DroneHud.PBeams };

    void Awake()
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(DroneHud).TypeHandle);   // 상수만 쓰면 등록(정적 생성자)이 안 돌 수 있음
        foreach (var k in DronePanels) { HudPanels.SetDefault(k, false); HudPanels.Set(k, false); }
    }

    void Start()
    {
        if (siteHud == null) siteHud = GetComponent<ShipyardSiteHud>();
        weather = GetComponent<SiteWeather>();
        if (drone == null) drone = FindAnyObjectByType<DroneInspectorController>();
        if (drone == null) { enabled = false; return; }
        if (droneHud == null) droneHud = drone.GetComponent<DroneHud>();
        if (orbit == null) orbit = FindAnyObjectByType<OrbitCamera>();
        if (switcher == null) switcher = FindAnyObjectByType<CameraModeSwitcher>();

        var yard = ShipyardSiteLayout.YardBounds;   // 야적장 3곳을 덮는 사각형
        drone.SetPatrolArea(yard);
        drone.FlightBlocked = Blocked;
        drone.InputEnabled = false;
        drone.ManualControl = false;
        drone.PatrolAltitude = DroneSpec.SurveyAltitude;
        survey = drone.GetComponent<DroneSurvey>();
        if (survey == null) survey = drone.gameObject.AddComponent<DroneSurvey>();
        survey.Configure(yard, 0f);
        drone.RouteProvider = survey.StartRoute;
        if (droneHud != null)
        {
            droneHud.ExitHint = $"{toggleKey} 드론 시점 끝";
            droneHud.EnterHint = $"{toggleKey} 드론 시점";
            droneHud.Overlay = true;
            droneHud.enabled = true;
        }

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
        return SiteWeather.Names[(int)weather.Current] + " (야외 작업 정지와 같은 조건)";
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
        drone.InputEnabled = true;   // Tab = 촬영 시작 / 중단
        if (droneHud != null) droneHud.Overlay = false;
        // 드론 시점에 들어가면 상태 · 조작 도움말은 켬 (드론 시점에서만 보이는 패널, X로 닫을 수 있음)
        HudPanels.Set(DroneHud.PStatus, true);
        HudPanels.Set(DroneHud.PHelp, true);
    }

    public void Exit()
    {
        if (!Active) return;
        Active = false;
        drone.InputEnabled = false;   // 촬영 중이면 계속 돎
        if (droneHud != null) droneHud.Overlay = true;
        chase.enabled = false;
        if (siteHud != null) siteHud.enabled = true;
        if (switcher != null) { switcher.enabled = true; switcher.EnterOrbit(); }
        else if (orbit != null) { orbit.enabled = true; orbit.SyncFromTransform(); }
    }
}
