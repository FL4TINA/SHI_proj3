using System;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// 경고 예시 (대시보드 조작 패널 "예시" 버튼 → 펼침 창). 경고등·카드가 어떻게 반응하는지 보여 주는 시연용.
///
///  배치 실패 3종: 예시 롤테이너(exampleLoading)가 잘못된 적재 계획 loading_EX-1 ~ 3.json을 재생하고,
///    그동안 대시보드 카드(롤테이너 적재율·배치 실패)는 예시 롤테이너를 따라간다 (Dashboard.SetLoading).
///    실패 판정은 실제와 같은 Metrics.FindOverlaps / FindOutOfBounds.
///  구역 이탈 3종: 고장 AGV(StorageController.SpawnStray)가 구역 밖으로 달려 나간다. OutOfZoneCount가 그대로 센다.
///  "정상으로": 예시를 모두 치우고 카드를 원래 롤테이너(RC-10)로 되돌린다.
/// 예시는 한 번에 하나 (새 예시를 고르면 앞 예시를 치움).
/// </summary>
[RequireComponent(typeof(UIDocument))]
public class ScenarioPanel : MonoBehaviour
{
    [SerializeField] Dashboard dashboard;
    [SerializeField] LoadingPlayer exampleLoading;        // 예시 롤테이너 (평소엔 꺼 둠)
    [SerializeField] StorageController ambient;
    [SerializeField] StorageController freezer;
    [SerializeField] OrbitCamera orbit;
    [SerializeField] CameraModeSwitcher switcher;
    [SerializeField] float flyDuration = 1.2f;

    VisualElement root, popup;
    Button openButton;
    Label status;
    LoadingPlayer normalLoading;

    struct Example
    {
        public string Title, Desc;
        public Action Run;
    }

    void OnEnable()
    {
        root = GetComponent<UIDocument>().rootVisualElement.Q("root");
        if (root == null) return;
        BuildPopup();
        var controls = root.Q(className: "controls");
        openButton = new Button(() => SetOpen(popup.style.display == DisplayStyle.None)) { text = "경고 예시" };
        openButton.AddToClassList("control-button");
        openButton.AddToClassList("example-button");
        controls.Add(openButton);
    }

    void Start()
    {
        if (dashboard != null) normalLoading = dashboard.Loading;
        if (exampleLoading != null) exampleLoading.transform.parent.gameObject.SetActive(false);
    }

    // ───────────── 예시 정의 ─────────────

    Example[] FailureExamples() => new[]
    {
        new Example { Title = "1 겹침", Desc = "EX-104가 앞 상자 자리를 10 cm 침범 (실측 전 예측 치수로 계산)", Run = () => PlayFailure("EX-1") },
        new Example { Title = "2 옆으로 삐져나옴", Desc = "90° 돌린 상자의 긴 변이 깊이로 가서 20 cm 밖 (회전 축 교환 실수)", Run = () => PlayFailure("EX-2") },
        new Example { Title = "3 높이 초과", Desc = "45 cm 상자 4층 = 180 cm, 내부 높이 160 cm 초과", Run = () => PlayFailure("EX-3") },
    };

    Example[] ExitExamples() => new[]
    {
        new Example { Title = "1 레인 이탈", Desc = "상온 AGV가 앞 레인을 지나쳐 작업자 통로로 (경로 계산 오류)",
            Run = () => Stray(ambient, "AGV_X1 레인 이탈", new Vector3(-4.2f, 0f, 19.4f), new Vector3(-4.2f, 0f, 13.2f), false,
                new Vector3(-0.5f, 7f, 6f), new Vector3(-4.2f, 0.5f, 15f)) },
        new Example { Title = "2 선반 들고 이탈", Desc = "선반을 든 AGV가 보관 구역 밖으로 (AGV + 선반 = 2건)",
            Run = () => Stray(ambient, "AGV_X2 선반 들고 이탈", new Vector3(4.2f, 0f, 19.4f), new Vector3(4.2f, 0f, 12.6f), true,
                new Vector3(8.5f, 7f, 6f), new Vector3(4.2f, 0.8f, 15f)) },
        new Example { Title = "3 냉동 AGV 냉동실 밖", Desc = "2층 냉동 AGV가 사람 문으로 냉동실 밖에 (온도 구역 이탈)",
            Run = () => Stray(freezer, "AGV_FX 냉동실 이탈", new Vector3(0f, CenterLayout.FloorY, 18.4f), new Vector3(0f, CenterLayout.FloorY, 13.4f), false,
                new Vector3(4f, CenterLayout.FloorY + 7f, 6f), new Vector3(0f, CenterLayout.FloorY + 0.5f, 15.5f)) },
    };

    // ───────────── 실행 ─────────────

    void PlayFailure(string id)
    {
        ClearAll();
        if (exampleLoading == null) { status.text = "예시 롤테이너가 장면에 없음"; return; }
        Transform rc = exampleLoading.transform.parent;
        rc.gameObject.SetActive(true);
        exampleLoading.Load(id);
        if (dashboard != null) dashboard.SetLoading(exampleLoading);
        Vector3 c = rc.position + new Vector3(0.5f, 0.8f, 0.4f);
        Fly(c + new Vector3(2.6f, 2.4f, -3.4f), c);
        status.text = $"배치 실패 예시 {id} 재생 중 · 카드가 예시 롤테이너를 따라감";
    }

    void Stray(StorageController sc, string text, Vector3 from, Vector3 to, bool shelf, Vector3 camPos, Vector3 look)
    {
        ClearAll();
        if (sc == null) { status.text = "그 구역 컨트롤러가 없음"; return; }
        sc.SpawnStray(text, from, to, shelf);
        Fly(camPos, look);
        status.text = $"구역 이탈 예시: {text}";
    }

    void ClearAll()
    {
        if (ambient != null) ambient.ClearStrays();
        if (freezer != null) freezer.ClearStrays();
        if (exampleLoading != null) exampleLoading.transform.parent.gameObject.SetActive(false);
        if (dashboard != null && normalLoading != null && dashboard.Loading != normalLoading) dashboard.SetLoading(normalLoading);
    }

    void Fly(Vector3 pos, Vector3 look)
    {
        if (orbit == null) return;
        if (switcher != null && switcher.Current != CameraModeSwitcher.Mode.Orbit) switcher.EnterOrbit();
        orbit.FlyTo(pos, look, flyDuration);
    }

    // ───────────── UI ─────────────

    void BuildPopup()
    {
        popup = new VisualElement { name = "example-popup" };
        popup.AddToClassList("panel");
        popup.AddToClassList("detail-popup");
        popup.AddToClassList("example-popup");

        var head = new VisualElement();
        head.AddToClassList("panel-head");
        var title = new Label("경고 예시");
        title.AddToClassList("panel-title");
        var close = new Button(() => SetOpen(false)) { text = "닫기" };
        close.AddToClassList("small-button");
        head.Add(title);
        head.Add(close);
        popup.Add(head);

        var note = new Label("누르면 그 상황을 장면에서 재현합니다. 카드가 빨갛게 깜빡이는 경고등을 확인하세요");
        note.AddToClassList("muted");
        popup.Add(note);

        AddGroup("배치 실패 (로봇팔 적재 계획 검사)", FailureExamples());
        AddGroup("구역 이탈 (AGV가 자기 구역 밖)", ExitExamples());

        var normal = new Button(() => { ClearAll(); status.text = "정상으로 되돌림"; }) { text = "정상으로" };
        normal.AddToClassList("call-button");
        popup.Add(normal);
        status = new Label();
        status.AddToClassList("muted");
        popup.Add(status);

        popup.style.display = DisplayStyle.None;
        root.Add(popup);
    }

    void AddGroup(string heading, Example[] examples)
    {
        var h = new Label(heading);
        h.AddToClassList("example-heading");
        popup.Add(h);
        foreach (var ex in examples)
        {
            var row = new VisualElement();
            row.AddToClassList("example-row");
            var run = ex.Run;
            var b = new Button(() => run()) { text = ex.Title };
            b.AddToClassList("control-button");
            b.AddToClassList("example-run");
            var d = new Label(ex.Desc);
            d.AddToClassList("example-desc");
            row.Add(b);
            row.Add(d);
            popup.Add(row);
        }
    }

    void SetOpen(bool open)
    {
        popup.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
        openButton.EnableInClassList("selected", open);
    }
}
