using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 가상 조선소 블록 흐름 시뮬레이션. 시간은 "시뮬레이션 초"로 세고, 화면 속도(Speed)를 곱해 흐른다.
///
///   1 조립   조립 자리 48개(v1.2, 동시에 조립하는 수)에서 블록을 만들고, 끝나면 화면의 칸 2개에 나타난다 (assemblyTimePerPosition)
///   2 크레인  다 된 블록을 천장 크레인이 들어 동문 안 반출대에 내려놓는다 (반출대가 비어 있을 때만)
///   3 운반   빈 도장 셀이 있으면 트랜스포터가 반출대 → 셀로 나른다
///   4 도장   셀에서 프라이머색 → 도장색 (paintTime). 표시등: 회색 빔 · 파랑 들어오는 중 · 주황 도장 중 · 초록 끝
///   5 운반   빈 적치장 칸이 있으면 셀 → 칸으로 나른다 (칸은 계획 JSON의 yard_slot, 없으면 칸 고르기 규칙 SlotRule)
///   6 반출   계획이 있으면 반출 시각(ship_out_min)이 된 블록을, 없으면 적치율이 shipOutAbove를 넘을 때 가장 오래 둔 블록을
///            도크(OUT)로 내보낸다 (탑재로 나감)
///
/// C 단계 (데이터 연동): 계획 JSON(StreamingAssets/shipyard/site_plan.json, SitePlanDto)을 읽어 블록 번호·조립 시작 가능 시각·
/// 반출 시각·지정 칸을 따른다. 지표는 SiteMetrics 한 곳에서 센다. 칸 고르기 규칙을 바꾸면 장면을 처음부터 다시 돌리고,
/// 바꾸기 전 결과는 비교 표(History)에 남는다.
///
/// 트랜스포터는 SiteRoutes 길 그래프로 최단 경로를 찾고, 꺾이는 곳에서 제자리 회전, 반대 방향이면 후진한다.
/// 앞 26 m 안에 다른 차가 있으면 멈추고, 10초 넘게 막히면 그냥 지나간다 (교착 방지, 그레이박스라 겹침 허용).
/// </summary>
public class ShipyardSim : MonoBehaviour
{
    [SerializeField] ShipyardSiteBuilder builder;
    [Tooltip("켜면 Play마다 시드를 새로 뽑아 블록(크기·모양·높이·중량)이 매번 다르다 (2026-12-15 사용자 요청). 끄면 아래 seed 고정")]
    [SerializeField] bool randomSeed = true;
    [SerializeField] int seed = 7;
    /// <summary>이번 실행에 쓴 시드 (화면에 표시, 같은 결과를 다시 보려면 randomSeed를 끄고 seed에 넣는다)</summary>
    public int Seed { get; private set; }
    static int keepSeed = -1;   // 칸 고르기 규칙을 바꿔 다시 돌릴 때는 같은 시드 → 같은 블록으로 규칙만 비교

    [Header("공정 시간 (시뮬레이션 초)")]
    [Tooltip("옛 값 (쓰지 않음). 2026-12-16 마스터 명세: 도장 시간은 크기 등급마다 80 · 120 · 160시간 ±10 % (ShipyardSiteLayout.PaintHoursByClass)")]
    [SerializeField] float paintTime = 900f;
    [SerializeField] float startHour = 8f;

    [Header("장비 속도")]
    // v1.2 (2026-12-15 지시문 · v1.2 그림): 기존 값 적재 4 km/h · 빈 차 8 km/h (예전 2 · 3 m/s). km/h로 두고 m/s로 바꿔 씀
    [Tooltip("트랜스포터 블록 실었을 때 km/h (v1.2: 4)")]
    [SerializeField] float loadedKmh = 4f;
    [Tooltip("트랜스포터 빈 차 km/h (v1.2: 8)")]
    [SerializeField] float emptyKmh = 8f;
    float loadedSpeed => loadedKmh / 3.6f;   // m/s
    float emptySpeed => emptyKmh / 3.6f;
    [SerializeField] float turnSpeed = 12f;       // 도/s
    [SerializeField] float liftSpeed = 0.1f;      // m/s
    [SerializeField] float bridgeSpeed = 0.8f;    // 천장 크레인 다리 m/s
    [SerializeField] float trolleySpeed = 0.6f;
    [SerializeField] float hoistSpeed = 0.4f;

    [Header("적치장")]
    [Tooltip("블록 모델: 팀 RB 블록 FBX 30종 (Art/ShipyardBlocks/ModelsRB, 2026-12-14). 새 블록은 크기 카탈로그대로 뽑고, 처음 적치장에는 종류마다 하나씩. 메뉴 SHI/Shipyard Blocks/Put Blocks In Stockyard가 채운다")]
    [UnityEngine.Serialization.FormerlySerializedAs("yardModels")]
    [SerializeField] GameObject[] blockModels;
    [Tooltip("블록 모양마다 밑면 높이 지도 (핀 지그 핀 · 적치장 스크류 잭 높이). 메뉴 SHI/Shipyard Blocks/Bake Bottom Profiles가 만들고 넣는다")]
    [SerializeField] BlockBottomProfiles bottomProfiles;
    [Tooltip("계획이 없을 때만: 적치율이 이 값을 넘으면 가장 오래 둔 블록을 반출")]
    [SerializeField, Range(0f, 1f)] float shipOutAbove = 0.6f;

    [Header("계획 (C 단계)")]
    [Tooltip("StreamingAssets/shipyard/ 아래 파일. 없으면 계획 없이 B 단계 규칙대로")]
    [SerializeField] string planFile = SitePlan.DefaultFile;
    [Tooltip("반출일 고려 규칙: 반출까지 이만큼(초) 이상 남은 블록은 가장 불리한 칸으로")]
    [SerializeField] float dueHorizon = 6f * 3600f;
    [Tooltip("계획이 있을 때 동시에 반출하러 가는 블록 수 (2026-12-15: 선행탑재 끔 → 야적장 → 도크 직행, 시간당 6개를 따라가게 2 → 3)")]
    [SerializeField] int maxOutgoing = 3;
    [Tooltip("반출 출발 여유(초): 빈 차가 칸까지 오고 · 골리앗이 싣고 · 도크 골리앗이 들 때까지. 칸 → 도크 운반 시간에 더해 그만큼 납기보다 먼저 출발. 2026-12-15 v1.2 속도(빈 차 8 km/h)로 300 → 2400 (300이면 블록이 모두 평균 27분 늦음). TODO(팀 확정)")]
    [SerializeField] float shipOutMargin = 2400f;

    /// <summary>적치장 칸 고르기 규칙 (계획 JSON이 칸을 정하지 않은 블록에 씀)</summary>
    public enum SlotRule { Nearest, RoundTrip, DueAware }
    public static readonly string[] RuleNames = { "가까운 칸", "왕복 최단", "반출일 고려" };
    public static readonly string[] RuleDescs =
    {
        "도장 셀에서 길 따라 가장 가까운 빈 칸",
        "셀 → 칸 + 칸 → 도크 거리 합이 가장 짧은 빈 칸",
        "왕복 거리 순으로 줄 세운 빈 칸 중, 곧 나갈 블록일수록 앞쪽(좋은 칸), 오래 둘 블록은 뒤쪽",
    };
    // static: 규칙을 바꿔 장면을 다시 불러도 남는 값
    public static SlotRule SelectedRule = SlotRule.Nearest;
    public static readonly List<SiteRunSummary> History = new();
    static float keepSpeed = -1f;

    public SlotRule Rule { get; private set; }

    /// <summary>배치 실험 4가지 (2026-12-16 마스터 명세 7장): 같은 일정 · 날씨 · 장비로 돌려 비교</summary>
    public enum Experiment { SlotRules, SlotOurs, AreaSimple, AreaOurs }
    public static readonly string[] ExperimentNames = { "1 칸·기존", "2 칸·우리", "3 면적·단순", "4 면적·우리" };
    public static readonly string[] ExperimentDescs =
    {
        "칸 배치 + 기존 칸 고르기 규칙 3종 (목표 1의 비교 기준)",
        "칸 배치 + 우리 알고리즘 (지금은 임시 점수: 운반 거리 · 반출 시각 · 크기 등급)",
        "면적 배치 + 단순 규칙: 왕복 짧은 야적장부터, 통로에서 가장 먼 안쪽 · 왼쪽부터, 직각 먼저 (목표 2의 비교 기준)",
        "면적 배치 + 우리 알고리즘 (지금은 임시 점수: 운반 거리 · 막힘 · 반출 시각)",
    };
    public static Experiment SelectedExperiment = Experiment.SlotRules;
    public Experiment Exp { get; private set; }
    public bool AreaMode => Exp == Experiment.AreaSimple || Exp == Experiment.AreaOurs;
    /// <summary>「우리 알고리즘」 자리. TODO(팀 확정): 팀 알고리즘이 오면 IYardSpotChooser를 구현해 여기에 넣는다</summary>
    public static IYardSpotChooser OurChooser = new TempScoreChooser();
    static readonly IYardSpotChooser simpleChooser = new CornerFirstChooser();
    public string RunLabel => Exp == Experiment.SlotRules ? $"1 칸·{RuleNames[(int)Rule]}" : ExperimentNames[(int)Exp];
    public SitePlanDto Plan { get; private set; }
    public int PlanStarted, PlanTotal, PlanSlotUsed;
    public SiteMetrics Metrics { get; private set; }
    public bool Ready { get; private set; }
    readonly List<SitePlanBlockDto> planNew = new();
    readonly Dictionary<(string, string), float> distCache = new();

    /// <summary>화면 속도: 1초에 시뮬레이션 몇 초가 흐르는지 (0 = 멈춤)</summary>
    public float Speed = 5f;
    public float SimTime { get; private set; }
    public int Made, PaintedCount, ShippedOut;
    /// <summary>비·눈 오는 날은 야외 작업 정지 (2026-12-13, v1.2에서 바뀜): 시계·납기는 흐르고, 트랜스포터·골리앗은 그 자리에서 멈춘다. 공장 안 조립·의장·도장·천장 크레인·지게차는 계속</summary>
    public bool WorkStop => weather != null && SiteWeather.StopsWork(weather.Current);
    public float WorkStopTime { get; private set; }   // 날씨로 야외 작업이 멈춘 시뮬레이션 초 누계
    SiteWeather weather;
    public readonly List<SiteBlock> Blocks = new();

    float dt;     // 야외 (트랜스포터 · 골리앗 · 받침대 블록 오르내림): 비 · 눈이면 0
    float dtIn;   // 공장 안 (조립 · 핀 지그 · 천장 크레인 · 도장 · 선행 의장 · 지게차): v1.2 비 오는 날에도 계속
    System.Random rng;
    ShipyardSiteBuilder.SiteRig rig;
    List<BridgeCrane> cranes;   // 조립 공장마다 1대 (SiteRoutes.Shops 순서)
    SiteForkliftRunner forklifts;
    int nextId = 1;

    // 자리마다 놓인 블록과 예약 상태
    SiteBlock[] asmBlock;
    float[] asmProgress;
    SiteBlock[] transferBlock;   // 공장마다 반출대 하나
    bool[] transferIncoming, transferTaken;
    SiteBlock[] cellBlock;
    bool[] cellReserved, cellTaken;
    // 야적장 자리 (2026-12-16): 칸 배치 = 칸 40개 그대로, 면적 배치 = 고를 때마다 만드는 자리 (빈 번호는 다시 씀)
    readonly List<SiteStand> spots = new();
    readonly List<SiteBlock> slotBlock = new();
    readonly List<bool> slotReserved = new(), slotTaken = new();
    readonly List<YardArea.Spot> areaSpot = new();
    YardArea area;
    int yardVersion, areaSeq;
    readonly List<Task> pending = new();

    // ── 선행탑재 공정장 (2026-12-14): 야적장 블록 2 ~ 3개를 정반에 길이 방향으로 이어 놓고 붙여 그랜드 블록 → 도크 ──
    class PeBay
    {
        public SiteStand St;
        public Vector3 Center;                         // 정반 가운데 (크레인 범위 안)
        public readonly List<SiteBlock> Parts = new(); // 이 칸으로 정해진 블록 (오는 중 포함)
        public int Placed;                             // 정반에 내려놓은 수
        public bool Closed;                            // 더 받지 않음 → 다 놓이면 붙이기 시작
        public float SumL, Progress;
        public SiteBlock Grand;
        // v1.2 결합 (2026-12-15): 면 하나에 블록을 두 줄(폭 방향)로, 줄마다 길이 방향으로 잇는다
        public readonly float[] LaneL = new float[2], LaneW = new float[2];
        public float WeightT;                                     // 모인 블록 + 받침 무게 t
        public readonly Dictionary<SiteBlock, Vector3> At = new(); // 블록마다 정반 위 자리 (받을 때 정함)
        public float LastAdd;                                     // 마지막으로 블록을 받은 시각
    }
    int peShop = -1;                     // 선행탑재 공정 (SiteRoutes.Shops 번호), 끄면 −1 → 야적장 → 도크
    int peBuilding = -1;                 // 선행탑재 공정장 건물 (공정을 꺼도 칸에 블록을 만들지 않게)
    [Tooltip("선행탑재 공정 쓰기. 2026-12-15 팀 답: 선행탑재부터는 고려 대상이 아님, 그랜드 블록은 도크에서 바로 조립되어 재고가 쌓이지 않는다고 가정 → 끔 (야적장 → 도크 탑재). 켜면 v1.2 정반 6면 · 2 ~ 4개 결합")]
    [SerializeField] bool usePreErection = false;
    [Tooltip("마스터 명세 (2026-12-15) 5장: 반출 = 야적장 → 선행탑재 반입대 (한 번에 하나). 반입대에 인계되면 시뮬레이션 범위 끝 (블록이 장면에서 빠짐). 그랜드 블록은 바로 도크에서 조립된다고 가정해 선행탑재 안 작업 · 도크까지 운반은 다루지 않는다. 끄면 예전처럼 야적장 → 도크")]
    [SerializeField] bool shipToPeStand = true;
    public bool ShipsToPeStand => peShop < 0 && peBuilding >= 0 && shipToPeStand;
    PeBay[] peBays;
    bool peInbound, grandOnTransfer;     // 야적장 → 반입대로 오는 중 / 반출대에 그랜드 블록
    readonly Dictionary<SiteBlock, PeBay> peTarget = new();
    int nextGrand = 1;
    public int GrandMade, GrandOut;
    public bool HasPreErection => peShop >= 0;
    readonly Dictionary<SiteTransporter, float> idleSince = new();

    class Task
    {
        public SiteBlock Block;
        public SiteStand From, To;    // To == null → 도크 OUT으로 반출
        public System.Action OnPicked, OnDropped;
    }

    static readonly Color LampOff = new(0.35f, 0.35f, 0.35f), LampIncoming = new(0.2f, 0.45f, 0.95f),
        LampWork = new(0.95f, 0.45f, 0.1f), LampDone = new(0.2f, 0.85f, 0.3f);

    [Tooltip("Play 때 숨길 장면 최상위 오브젝트 이름. FleetPark = 조선 3사 장비 견본(크레인·골리앗·트랜스포터 등). 에디터에서는 그대로 보인다")]
    [SerializeField] string[] hideInPlay = { "FleetPark" };

    void Awake()
    {
        // 시뮬레이션·이미지 생성 화면에는 조선소 현장만 나오게 (2026-12-13)
        foreach (var root in gameObject.scene.GetRootGameObjects())
            if (System.Array.IndexOf(hideInPlay, root.name) >= 0) root.SetActive(false);
    }

    async void Start()
    {
        if (builder == null) builder = GetComponent<ShipyardSiteBuilder>();
        Rule = SelectedRule;
        Exp = SelectedExperiment;
        if (keepSpeed >= 0f) Speed = keepSpeed;
        Plan = string.IsNullOrEmpty(planFile) ? null : await SitePlan.Load(planFile);
        if (this == null) return;   // 읽는 동안 장면이 바뀜

        rig = builder.Rig;
        Metrics = new SiteMetrics(rig.Transporters.Count);
        cranes = rig.Cranes;
        foreach (var c in cranes) { c.Load = null; c.State = "대기"; }
        int ns = SiteRoutes.Shops.Count;
        transferBlock = new SiteBlock[ns]; transferIncoming = new bool[ns]; transferTaken = new bool[ns];
        foreach (var t in rig.Transporters) t.Reset();
        Seed = keepSeed >= 0 ? keepSeed : randomSeed ? new System.Random().Next(1, 1000000) : seed;
        keepSeed = -1;
        rng = new System.Random(Seed);

        int na = SiteRoutes.Assembly.Count, nc = SiteRoutes.PaintCells.Count, ny = SiteRoutes.YardSlots.Count;
        asmBlock = new SiteBlock[na]; asmProgress = new float[na];
        cellBlock = new SiteBlock[nc]; cellReserved = new bool[nc]; cellTaken = new bool[nc];
        paintPool.Clear(); paintIncoming = 0;
        spots.Clear(); slotBlock.Clear(); slotReserved.Clear(); slotTaken.Clear(); areaSpot.Clear();
        area = AreaMode ? YardArea.Build() : null;
        if (!AreaMode) foreach (var st in SiteRoutes.YardSlots) AddSpot(st, null);
        aisleHolds.Clear(); yardVersion++;
        asmPool.Clear(); asmPoolStarted = false;
        foreach (var j in rig.Jigs) j.Step(null, bottomProfiles, 0f, snap: true);

        // 적치장에 처음부터 있는 블록: 구운 장면이면 장면의 블록을 쓰고, 아니면 여기서 만든다. 놓인 지 0 ~ 2시간으로 둔다
        var infos = rig.Dynamic.GetComponentsInChildren<SiteBlockInfo>();
        if (infos.Length == 0)
        {
            SpawnInitialYard(rig);
            infos = rig.Dynamic.GetComponentsInChildren<SiteBlockInfo>();
        }
        // 계획: 처음부터 적치장에 있는 블록은 block_id로 반출 시각을 맞추고, 나머지는 조립 시작 가능 시각 순으로 줄 세움
        var planById = new Dictionary<string, SitePlanBlockDto>();
        if (Plan != null)
        {
            foreach (var pb in Plan.blocks)
            {
                if (pb.in_yard_at_start) planById[pb.block_id] = pb;
                else planNew.Add(pb);
            }
            planNew.Sort((a, c) =>
            {
                int r = a.release_min.CompareTo(c.release_min);
                if (r != 0) return r;
                if (a.initial_wip != c.initial_wip) return a.initial_wip ? -1 : 1;   // 처음부터 조립 중인 블록 먼저 (생산 일정 v0.3)
                return string.CompareOrdinal(a.block_id, c.block_id);
            });
            if (!string.IsNullOrEmpty(Plan.start_date))
            {
                if (weather == null) weather = GetComponent<SiteWeather>();
                if (weather != null) weather.UseStartDate(Plan.start_date);   // 날씨 달력 1일차 = 일정 시작일
            }
            PlanTotal = planNew.Count;
        }
        foreach (var info in infos)
        {
            if (info.Slot < 0 || info.Slot >= ny) continue;
            int k0 = InitialSpot(info);
            if (k0 < 0 || slotBlock[k0] != null) continue;
            var b = SiteBlock.From(info);
            b.SetPaint(1f);   // 처음부터 적치장에 있는 블록은 도장 끝 (색은 장면에 저장되지 않아 Play 때 다시 칠함)
            if (planById.TryGetValue(info.Id, out var pb)) b.Due = pb.ship_out_min * 60f;
            b.YardTime = -(float)rng.NextDouble() * 7200f;
            b.State = $"적치 {spots[k0].Name}";
            PlaceSpot(k0, b);
            var slotSt = spots[k0];
            b.T.position = new Vector3(b.T.position.x, slotSt.Top, b.T.position.z);   // 반목 위 (예전에 구운 장면은 바닥에 있음)
            AddSupports(b, slotSt);
            Blocks.Add(b);
            if (int.TryParse(info.Id.Replace("B-", ""), out int n)) nextId = Mathf.Max(nextId, n + 1);
        }
        for (int i = 0; i < nc; i++) SetLamp(i, LampOff);
        peBuilding = SiteRoutes.Shops.FindIndex(x => x.Station.PreErection);
        peShop = usePreErection ? peBuilding : -1;
        if (peBuilding >= 0)
        {
            peStandNode = SiteRoutes.Shops[peBuilding].Transfer.Node;
            string r = "R_" + peStandNode;
            foreach (var nb in SiteRoutes.Graph.Neighbors(r)) { var sg = SiteRoutes.SegmentOf(r, nb); if (sg != null) standSegs.Add(sg); }
        }
        if (peShop >= 0)
        {
            var bays = new List<PeBay>();
            for (int i = 0; i < na; i++)
                if (SiteRoutes.AssemblyShop[i] == peShop)
                    bays.Add(new PeBay { St = SiteRoutes.Assembly[i], Center = new Vector3(SiteRoutes.Assembly[i].Pos.x, SiteRoutes.StandTop, SiteRoutes.Assembly[i].Pos.z) });
            peBays = bays.ToArray();
        }
        for (int k = 0; k < ns && k < cranes.Count; k++)
        {
            if (k == peBuilding && peShop < 0) { cranes[k].State = "쓰지 않음 (선행탑재 고려 안 함)"; continue; }
            Run(k == peShop ? PeCraneLoop(k) : CraneLoop(k));
        }
        goliaths.Clear(); goliathJobs.Clear();
        foreach (var g in FindObjectsByType<YardGoliath>(FindObjectsSortMode.None))
        {
            goliaths[g.YardCode] = g;
            goliathJobs[g] = new List<GJob>();
            g.Load = null; g.State = "대기"; g.Lifts = 0;
            g.Set(g.X, g.Z, GoliathRestY);
            Run(GoliathLoop(g));
        }
        forklifts = new SiteForkliftRunner(rig.Forklifts, () => dtIn);   // 공장 안 → 비 와도 일함 (v1.2)   // 강재·부재 운반 (지게차 2대)
        foreach (var r in forklifts.Routines()) Run(r);
        Ready = true;
    }

    /// <summary>
    /// 칸 고르기 규칙을 바꾸고 처음부터 다시 돌린다. 지금 결과는 비교 표에 남긴다 (10분 넘게 돌았을 때만).
    /// 장면을 다시 불러야 구워 둔 처음 적치장 블록·트랜스포터 위치까지 처음 상태로 돌아간다
    /// </summary>
    public void Restart(Experiment e) { SelectedExperiment = e; Restart(Rule); }

    public void Restart(SlotRule rule)
    {
        if (Ready && SimTime > 600f) History.Add(SiteRunSummary.From(RunLabel, SimTime, Metrics, LiveTempSec));
        SelectedRule = rule;
        keepSpeed = Speed;
        keepSeed = Seed;
#if UNITY_EDITOR
        // 에디터 Play에서는 장면이 빌드 목록에 없어도 되게 경로로 불러온다
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(gameObject.scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        SceneManager.LoadScene(gameObject.scene.buildIndex);
#endif
    }

    /// <summary>모양 번호 → Blender 모델: 1 ~ 30 = RB01_…, 101 ~ 114 = 옛 블록 Blk_01_…</summary>
    GameObject ModelOf(int shapeId)
    {
        string prefix = shapeId > 100 ? $"Blk_{shapeId - 100:00}_" : $"RB{shapeId:00}_";
        foreach (var m in blockModels) if (m != null && m.name.StartsWith(prefix)) return m;
        return null;
    }

    /// <summary>
    /// 적치장에 처음부터 있는 블록 (2026-12-13 변경): 칸을 모두 채운다. 크기·모양은 팀 크기 카탈로그(BlockCatalog)대로.
    /// 모양을 섞은 순서로 하나씩 뽑고(크기 코드는 그 모양에 허용된 것 중에서, 모양 44종 > 칸 31개라 일부만), 큰 블록 → 동쪽 2 · 작은 블록 → 서쪽 위주로 칸을 정한다. 시드 고정.
    /// 굽기(편집 모드)에서도 부른다 → 블록이 장면에 저장됨. 블록마다 SiteBlockInfo.Slot에 칸 번호를 적어 두어 Play 때 다시 알아본다.
    /// 처음 블록도 다른 블록처럼 반출된다 (꽉 찬 동안 새 블록은 반출로 칸이 빌 때까지 기다림)
    /// </summary>
    public void SpawnInitialYard(ShipyardSiteBuilder.SiteRig r)
    {
        if (!startWithBlocks) return;   // 2026-12-14 사용자 요청: 모든 야적장을 빈 채로 시작
        if (blockModels == null || blockModels.Length == 0) return;
        int ny = SiteRoutes.YardSlots.Count;
        var pick = new System.Random((randomSeed ? new System.Random().Next(1, 1000000) : seed) + 101);
        var slots = new List<int>();
        for (int i = 0; i < ny; i++) slots.Add(i);
        for (int k = slots.Count - 1; k > 0; k--) { int x = pick.Next(k + 1); (slots[k], slots[x]) = (slots[x], slots[k]); }
        var shapes = new List<int>();
        foreach (var sh in BlockCatalog.Shapes) shapes.Add(sh.Id);
        for (int k = shapes.Count - 1; k > 0; k--) { int x = pick.Next(k + 1); (shapes[k], shapes[x]) = (shapes[x], shapes[k]); }
        // 1) 블록 뽑기 (모양을 섞은 순서로 하나씩, 남으면 카탈로그 비율)
        var picks = new List<BlockCatalog.Pick>();
        int nReg = 0;   // 정규 야적장 칸 수 (임시 야적장은 처음에 비워 둠)
        foreach (var st0 in SiteRoutes.YardSlots) if (ShipyardSiteLayout.YardCodeOfSlot(st0.Name) != ShipyardSiteLayout.TempYardCode) nReg++;
        for (int n = 0; n < nReg; n++) picks.Add(n < shapes.Count ? BlockCatalog.SampleForShape(shapes[n], pick) : BlockCatalog.Sample(pick));
        // 2) 칸 정하기: 큰 블록부터, 크기 등급이 맞는 야적장(서쪽 = 큰, 동쪽 2 = 작은)의 빈 칸 → 없으면 등급 차이가 가장 작은 칸
        var order = new List<int>();
        for (int n = 0; n < picks.Count; n++) order.Add(n);
        order.Sort((a, c) => picks[c].Type.Area.CompareTo(picks[a].Type.Area));
        var taken = new bool[ny];
        foreach (int n in order)
        {
            var p = picks[n];
            int have = BlockCatalog.SizeClass(p.Type), best = -1, bestD = int.MaxValue;
            foreach (int i in slots)   // 섞인 순서
            {
                if (taken[i] || ShipyardSiteLayout.YardCodeOfSlot(SiteRoutes.YardSlots[i].Name) == ShipyardSiteLayout.TempYardCode) continue;   // 임시 야적장은 처음에 비워 둠
                int d = Mathf.Abs(have - ShipyardSiteLayout.YardSizeClass(ShipyardSiteLayout.YardCodeOfSlot(SiteRoutes.YardSlots[i].Name)));
                if (d < bestD) { bestD = d; best = i; if (d == 0) break; }
            }
            if (best < 0) break;
            taken[best] = true;
            var model = ModelOf(p.Shape.Id);
            if (model == null) continue;
            var st = SiteRoutes.YardSlots[best];
            var b = SiteBlock.Create(r.Dynamic, $"B-{best + 1:000}", model, p);
            b.SetPaint(1f);
            b.T.SetPositionAndRotation(st.Pos + Vector3.up * st.Top, Quaternion.Euler(0f, st.Yaw, 0f));
            b.Go.GetComponent<SiteBlockInfo>().Slot = best;
        }
    }

    /// <summary>
    /// 새 블록 (조립 칸에서 시작): 팀 크기 카탈로그(BlockCatalog)로 크기 코드·모양을 뽑아 Blender 모델을 그 크기로 늘인다 (평·곡블록 생성기는 쓰지 않음).
    /// 계획이 있으면 번호·반출 시각·지정 칸을 계획에서
    /// </summary>
    SiteBlock NewBlock(SiteStand at, SitePlanBlockDto pb, BlockCatalog.Pick p)
    {
        string id = pb != null && !string.IsNullOrEmpty(pb.block_id) ? pb.block_id : $"B-{nextId++:000}";
        var b = SiteBlock.Create(rig.Dynamic, id, ModelOf(p.Shape.Id) ?? blockModels[0], p);
        if (pb != null)
        {
            b.Due = pb.ship_out_min * 60f;
            b.PlanSlot = string.IsNullOrEmpty(pb.yard_slot) ? null : pb.yard_slot;
            b.PaintHours = pb.paint_hours;
            b.AllowedYards = string.IsNullOrEmpty(pb.allowed_yards) ? null : pb.allowed_yards;
            b.Phase = pb.load_phase;
        }
        var info = b.Go.GetComponent<SiteBlockInfo>();
        if (info != null)
        {
            SiteSupports.CountYard(info, bottomProfiles, out int k, out int j, out int sh);
            b.SupportT = SiteSupports.WeightT(k, j, sh);
        }
        b.T.SetPositionAndRotation(at.Pos + Vector3.up * SiteRoutes.StandTop, Quaternion.Euler(0f, at.Yaw, 0f));
        b.SetPaint(0f);   // 조립 중: 강재(철판) 색
        b.BornTime = SimTime;
        Blocks.Add(b);
        return b;
    }

    // ── 자체 코루틴 돌리기 (2026-12-16, 1800 · 3600배속): Unity 코루틴은 한 프레임에 한 번만 돌아서, 배속이 크면 한 걸음이 수십 m가 되어
    //    겹침 검사 · 회전이 깨짐. 시뮬레이션 루틴은 여기서 돌리고, 한 프레임의 시간을 maxSubStep초 이하로 나눠 여러 번 계산한다.
    //    300배속 · 60 fps는 한 프레임 5초라 예전과 같음
    sealed class Routine { public readonly Stack<IEnumerator> S = new(); public bool Dead; }
    readonly List<Routine> routines = new();
    [Tooltip("한 번 계산하는 시뮬레이션 시간 최대 (초). 배속이 커도 이 단위로 나눠 계산 (차 한 걸음 = 적재 4 km/h × 이 값)")]
    [SerializeField] float maxSubStep = 5f;

    Routine Run(IEnumerator e)
    {
        var r = new Routine();
        r.S.Push(e);
        routines.Add(r);
        Advance(r);   // Unity StartCoroutine처럼 처음 한 번은 바로
        return r;
    }

    static void Stop(Routine r) { if (r == null) return; r.Dead = true; r.S.Clear(); }

    /// <summary>yield return null까지 한 걸음. IEnumerator를 내면 그 자리에서 안으로 들어가고, 안쪽이 끝나면 바깥은 다음 걸음에 이어 감</summary>
    static void Advance(Routine r)
    {
        while (!r.Dead && r.S.Count > 0)
        {
            var top = r.S.Peek();
            if (!top.MoveNext()) { r.S.Pop(); if (r.S.Count == 0) r.Dead = true; return; }
            if (top.Current is IEnumerator child) { r.S.Push(child); continue; }
            return;
        }
    }

    void Update()
    {
        if (!Ready) return;
        if (Metrics == null) { Tick(0f); return; }
        float total = Time.deltaTime * Speed;
        int n = Mathf.Max(1, Mathf.CeilToInt(total / Mathf.Max(0.5f, maxSubStep) - 0.001f));
        float sub = total / n;
        for (int k = 0; k < n && Ready; k++) Tick(sub);
    }

    void Tick(float step)
    {
        if (Metrics == null)   // Play 중 스크립트가 다시 컴파일되면 직렬화 안 되는 상태가 지워짐 → 오류를 쏟지 않고 멈춤
        {
            Ready = false;
            Debug.LogWarning("ShipyardSim: Play 중 스크립트가 다시 컴파일되어 시뮬레이션 상태가 지워졌습니다. Play를 다시 시작하세요.");
            return;
        }
        if (weather == null) weather = GetComponent<SiteWeather>();
        SimTime += step;
        // v1.2 (2026-12-15 지시문 · v1.2 그림): 비 오는 날 조립 · 의장 · 도장은 계속 → 공장 안은 dtIn, 야외 장비만 dt = 0으로 멈춤.
        //   TODO(팀 확정): 눈도 비와 같게 봄, 야외(트랜스포터 · 골리앗 · 드론)는 멈춘다고 가정
        dt = WorkStop ? 0f : step;
        dtIn = step;
        if (WorkStop) WorkStopTime += step;
        for (int i = 0; i < rig.Transporters.Count; i++)
            if (onTask.Contains(rig.Transporters[i])) Metrics.TaskTime[i] += dt;
        Metrics.Sample(SimTime, AreaMode ? YardFill : YardCount / (float)Mathf.Max(1, slotBlock.Count));
        Assembly();
        foreach (var j in rig.Jigs) if (j.Cell < asmBlock.Length) j.Step(asmBlock[j.Cell], bottomProfiles, dtIn);
        Painting();
        PreErection();
        MakeTasks();
        AssignTasks();
        CheckOverlaps();
        for (int i = 0, n = routines.Count; i < n; i++) if (!routines[i].Dead) Advance(routines[i]);
        routines.RemoveAll(r => r.Dead);
    }

    // ───────────────────────── 조립 ─────────────────────────

    /// <summary>곡블록(세우지 않는 것)은 핀 지그 칸에서만 조립한다</summary>
    static bool NeedsPinJig(BlockCatalog.Pick p) => p.Shape.Curved && !p.Shape.Standing;

    // ── 조립 자리 48개 (v1.2, 2026-12-15 지시문 · v1.2 그림 「계획 일정 유지」, 사용자 선택 「논리 48」) ──
    //  공장에 48칸을 다 그리면 안 들어가서, 동시에 조립하는 블록 수(자리)로만 센다. 조립이 끝난 블록은 화면의 칸 2개
    //  (평블록 정반 · 곡블록 핀 지그)에 나타나 천장 크레인을 기다린다. 처음에는 공장이 돌고 있던 상태로 시작 (진행률을 엇갈려 채움)
    class AsmJob { public BlockCatalog.Pick Pick; public SitePlanBlockDto Pb; public float Progress, Born, Need; }
    /// <summary>지금 조립을 시작한 블록들의 시기 (생산 일정 load_phase: normal · peak)</summary>
    public string CurrentPhase { get; private set; }
    readonly List<AsmJob> asmPool = new();
    bool asmPoolStarted;
    [Tooltip("조립 자리 하나에서 블록 하나를 조립하는 시간 (시뮬레이션 초). 48자리라 블록이 나오는 간격 = 이 값 / 48. TODO(팀 확정)")]
    [SerializeField] float assemblyTimePerPosition = 8f * 3600f;   // 8시간 / 48자리 → 10분에 하나꼴 (mock 계획 Tools/Shipyard Site/Generate Mock Plan과 같은 값)
    public int AsmInProgress { get { int n = 0; foreach (var j in asmPool) if (j.Progress < 1f) n++; return n; } }
    public int AsmDoneWaiting => asmPool.Count - AsmInProgress;

    /// <summary>다음에 조립할 블록 하나 뽑기 (계획이 있으면 계획 순서 · 조립 시작 가능 시각). 없으면 false</summary>
    bool DrawBlock(out BlockCatalog.Pick pick, out SitePlanBlockDto pb)
    {
        pick = default; pb = null;
        if (Plan != null)
        {
            // 계획 순서대로, 조립 시작 가능 시각이 된 블록만. 계획이 끝나면 더 만들지 않음
            if (PlanStarted >= planNew.Count || SimTime < planNew[PlanStarted].release_min * 60f) return false;
            pb = planNew[PlanStarted++];
            if (!string.IsNullOrEmpty(pb.load_phase)) CurrentPhase = pb.load_phase;
            if (!string.IsNullOrEmpty(pb.size_code) && pb.shape > 0)
            {
                // 생산 일정 v0.3: 크기 코드 · 모양 · 높이 · 무게를 일정 값 그대로
                pick = new BlockCatalog.Pick { Type = BlockCatalog.TypeOf(pb.size_code), Shape = BlockCatalog.ShapeOf(pb.shape), Height = pb.height_m, WeightT = pb.weight_t };
                return true;
            }
        }
        pick = BlockCatalog.Sample(rng);   // 크기 코드 → 모양 → 높이·중량 (팀 크기 카탈로그)
        return true;
    }

    void Assembly()
    {
        // 1) 빈 조립 자리에 새 블록
        while (asmPool.Count < ShipyardSiteLayout.AssemblyPositions && DrawBlock(out var pick, out var pb))
        {
            // 계획이 있으면 조립 시작 가능 시각부터 진행한 것으로 (계획 일정 유지: 0 전에 시작한 블록은 그만큼 진행된 채로).
            //   계획이 없으면 처음 채울 때만 엇갈려 → 공장이 이미 돌던 상태
            // 생산 일정 v0.3: 블록마다 조립 시간 (처음부터 조립 중인 블록은 남은 시간), 자리가 난 때부터 0으로 시작
            bool sched = pb != null && pb.asm_hours > 0f;
            float need = sched ? pb.asm_hours * 3600f : assemblyTimePerPosition;
            float start = sched ? 0f
                : pb != null ? Mathf.Clamp01((SimTime - pb.release_min * 60f) / assemblyTimePerPosition)
                : asmPoolStarted ? 0f : asmPool.Count / (float)ShipyardSiteLayout.AssemblyPositions;
            asmPool.Add(new AsmJob { Pick = pick, Pb = pb, Progress = start, Born = SimTime, Need = need });
            Made++;
        }
        asmPoolStarted = true;
        // 2) 조립 (공장 안 → 비 와도 계속)
        foreach (var j in asmPool) if (j.Progress < 1f) j.Progress = Mathf.Min(1f, j.Progress + dtIn / j.Need);
        // 3) 끝난 블록 → 비어 있는 화면 칸 (곡블록은 핀 지그 칸만, 평블록은 정반 먼저 · 핀 지그 칸이 비면 거기도)
        for (int i = 0; i < asmBlock.Length; i++)
        {
            if (SiteRoutes.AssemblyShop[i] == peBuilding || asmBlock[i] != null) continue;
            var st = SiteRoutes.Assembly[i];
            int k = asmPool.FindIndex(j => j.Progress >= 1f && (st.PinJig || !NeedsPinJig(j.Pick)));
            if (k < 0) continue;
            var job = asmPool[k];
            asmPool.RemoveAt(k);
            var b = NewBlock(st, job.Pb, job.Pick);
            b.BornTime = job.Born;
            b.SetGrowth(1f);
            asmBlock[i] = b;
            asmProgress[i] = 1f;
        }
        for (int i = 0; i < asmBlock.Length; i++)
            if (asmBlock[i] != null && SiteRoutes.AssemblyShop[i] != peBuilding) asmBlock[i].State = "조립 끝 · 크레인 대기";
    }

    /// <summary>천장 크레인 (조립 공장 shop): 그 공장에서 조립 끝난 블록을 반출대가 비면 옮긴다 (한 번에 하나)</summary>
    IEnumerator CraneLoop(int shop)
    {
        const float carryHook = 14f;   // 들고 다닐 때 훅 높이: 블록 밑면이 비계(6 m) 위로
        var crane = cranes[shop];
        var tr = SiteRoutes.Shops[shop].Transfer;
        while (true)
        {
            int i = -1;
            for (int k = 0; k < asmBlock.Length; k++)
                if (SiteRoutes.AssemblyShop[k] == shop && asmBlock[k] != null && asmProgress[k] >= 1f) { i = k; break; }
            if (i < 0 || transferBlock[shop] != null || transferIncoming[shop]) { crane.State = "대기"; yield return null; continue; }

            transferIncoming[shop] = true;
            var b = asmBlock[i];
            crane.State = $"{b.Id} 집으러 감";
            yield return CraneMove(crane, b.T.position.x, b.T.position.z);
            yield return Hoist(crane, b.T.position.y + b.Height + 0.6f);
            crane.Load = b;
            asmBlock[i] = null;
            b.State = "크레인으로 운반 중";
            crane.State = $"{b.Id} → 반출대";
            yield return Hoist(crane, carryHook);
            yield return CraneMove(crane, tr.Pos.x, tr.Pos.z);
            yield return Hoist(crane, SiteRoutes.StandTop + b.Height + 0.6f);
            crane.Load = null;
            transferBlock[shop] = b;
            b.WaitSince = SimTime;
            transferIncoming[shop] = false;
            transferTaken[shop] = false;
            b.State = "반출대 · 운반 대기";
            crane.State = "복귀";
            yield return Hoist(crane, carryHook);
        }
    }

    IEnumerator CraneMove(BridgeCrane crane, float x, float z)
    {
        while (true)
        {
            float cx = Mathf.MoveTowards(crane.X, x, bridgeSpeed * dtIn);
            float cz = Mathf.MoveTowards(crane.Z, z, trolleySpeed * dtIn);
            crane.Set(cx, cz, crane.HookY);
            if (Mathf.Abs(cx - Mathf.Clamp(x, crane.XMin, crane.XMax)) < 0.01f && Mathf.Abs(cz - Mathf.Clamp(z, crane.ZMin, crane.ZMax)) < 0.01f) yield break;
            yield return null;
        }
    }

    IEnumerator Hoist(BridgeCrane crane, float y)
    {
        while (Mathf.Abs(crane.HookY - y) > 0.005f)
        {
            crane.Set(crane.X, crane.Z, Mathf.MoveTowards(crane.HookY, y, hoistSpeed * dtIn));
            yield return null;
        }
    }

    // ───────────────────────── 야적장 골리앗 (2026-12-15 팀 답) ─────────────────────────
    //  트랜스포터는 칸 앞 통로에 서고, 골리앗이 칸 ↔ 짐칸 사이를 들어 옮긴다 (싣기 · 내리기 둘 다, 사용자 선택).
    //  야적장마다 1대 → 한 번에 한 일. 통로에 먼저 와서 기다리는 차부터
    //  인양 무게 = 블록 + 인양 장구 8 t (와이어 3 + 스프레더 빔 5) ≤ 800 t

    class GJob
    {
        public bool Pick;               // true = 칸 → 짐칸 (싣기), false = 짐칸 → 칸 (내리기)
        public SiteStand Slot;
        public SiteBlock Block;
        public SiteTransporter Car;
        public System.Action OnPicked, OnDropped;
        public bool Released, Done;     // 내리기: 짐칸에서 들어 올림 (차가 떠나도 됨) / 끝
        public bool Erect;              // 도크 탑재: 짐칸에서 들어 도크 안 선체 위에 내림 (Slot 없음)
        public bool Shift, Skipped;     // 면적 배치: 바닥 블록을 Slot 자리로 옮김 (앞 블록 빼기 · 다시 놓기, 차 없음). 블록이 이미 없으면 건너뜀
        public float Queued, Started;   // 부른 시각 · 골리앗이 시작한 시각 (차례 기다림은 비교 지표에서 뺌)
    }
    public const string DockGoliathCode = "DOCK";
    readonly Dictionary<string, YardGoliath> goliaths = new();
    readonly Dictionary<YardGoliath, List<GJob>> goliathJobs = new();
    public int GoliathOverloads;
    [Tooltip("골리앗 주행(z) · 트롤리(x) · 감아올림 속도 m/s (시뮬레이션 시간). 실제 주행 20 ~ 30 m/분 · 감기 약 10 m/분")]
    [SerializeField] float goliathTravel = 0.45f, goliathTrolley = 0.5f, goliathHoist = 0.17f;
    const float GoliathCarryBottom = 8f;   // 들고 옮길 때 블록 밑면 높이 m (반목 1 + 가장 높은 블록 5 + 여유)
    float GoliathRestY => GoliathCarryBottom + BlockCatalog.HeightMax + YardGoliath.HookGap;
    const float DockHullTopY = -0.5f;      // 도크 안 짓는 중인 선체 윗면 (바닥 −12 + 반목 1.5 + 선체 10, ShipyardSiteBuilder.Dock)
    public IEnumerable<YardGoliath> Goliaths => goliaths.Values;

    YardGoliath GoliathOf(SiteStand slot) =>
        goliaths.TryGetValue(ShipyardSiteLayout.YardCodeOfSlot(slot.Name), out var g) ? g : null;

    /// <summary>cur에 가까운 쪽으로 target 또는 target + 180 (블록은 앞뒤가 같아 반 바퀴 덜 돌림)</summary>
    static float NearYaw(float cur, float target) =>
        Mathf.Abs(Mathf.DeltaAngle(cur, target)) <= 90f ? target : target + 180f;

    IEnumerator GoliathLoop(YardGoliath g)
    {
        var jobs = goliathJobs[g];
        while (true)
        {
            if (jobs.Count == 0) { g.State = "대기"; yield return null; continue; }
            var job = jobs[0];
            jobs.RemoveAt(0);
            job.Started = SimTime;
            var b = job.Block;
            var car = job.Car;
            if (job.Shift)
            {
                if (b == null || b.Go == null || !slotBlock.Contains(b)) { job.Skipped = job.Done = true; continue; }   // 그 사이 실려 나감
                g.State = $"{b.Id} 옮김 → {job.Slot.Name}";
                yield return GoliathMove(g, b.T.position.x, b.T.position.z, null);
                yield return GoliathHoist(g, b.T.position.y + b.Height + YardGoliath.HookGap);
                b.T.SetParent(rig.Dynamic, true);
                g.Load = b;
                RemoveSupports(b);
                b.State = $"골리앗 → {job.Slot.Name}";
                yield return GoliathHoist(g, GoliathCarryBottom + b.Height + YardGoliath.HookGap);
                yield return GoliathMove(g, job.Slot.Pos.x, job.Slot.Pos.z, NearYaw(b.T.eulerAngles.y, job.Slot.Yaw));
                AddSupports(b, job.Slot);
                yield return GoliathHoist(g, job.Slot.Top + b.Height + YardGoliath.HookGap);
                g.Load = null;
                b.State = $"{job.Slot.Name}에 둠";
                job.Done = true;
                g.Lifts++;
                g.State = "훅 올림";
                yield return GoliathHoist(g, GoliathRestY);
                continue;
            }
            float lift = b.WeightT + g.RiggingT;
            if (lift > g.CapacityT) GoliathOverloads++;
            string w = $"인양 {lift:0} t / {g.CapacityT:0} t";
            if (job.Erect)
            {
                g.State = $"{b.Id} {car.Name} 짐칸에서 들기 (탑재) · {w}";
                yield return GoliathMove(g, car.Root.position.x, car.Root.position.z, null);
                yield return GoliathHoist(g, b.T.position.y + b.Height + YardGoliath.HookGap);
                b.T.SetParent(rig.Dynamic, true);
                car.Load = null;
                g.Load = b;
                b.State = "골리앗 → 도크 (탑재)";
                yield return GoliathHoist(g, GoliathCarryBottom + b.Height + YardGoliath.HookGap);
                job.Released = true;   // 인계 완료: 짐칸에서 떨어짐 → 차는 짐칸을 내리고 떠난다
                g.State = $"{b.Id} → 도크 선체 · {w}";
                var basin = ShipyardSiteLayout.DockBasin;
                yield return GoliathMove(g, basin.center.x, g.Z, NearYaw(b.T.eulerAngles.y, 0f));   // 선체가 남북으로 놓여 있음
                yield return GoliathHoist(g, DockHullTopY + b.Height + YardGoliath.HookGap);
                g.Load = null;
                job.OnDropped?.Invoke();   // 탑재 (블록은 선체에 붙어 장면에서 빠짐)
                job.Done = true;
            }
            else if (job.Pick)
            {
                g.State = $"{b.Id} {job.Slot.Name}에서 들기 · {w}";
                yield return GoliathMove(g, job.Slot.Pos.x, job.Slot.Pos.z, null);
                yield return GoliathHoist(g, b.T.position.y + b.Height + YardGoliath.HookGap);
                g.Load = b;
                RemoveSupports(b);
                job.OnPicked?.Invoke();
                b.State = $"골리앗 → {car.Name}";
                yield return GoliathHoist(g, GoliathCarryBottom + b.Height + YardGoliath.HookGap);
                g.State = $"{b.Id} → {car.Name} 짐칸 · {w}";
                yield return GoliathMove(g, car.Root.position.x, car.Root.position.z, NearYaw(b.T.eulerAngles.y, car.Yaw));
                yield return GoliathHoist(g, car.DeckTop + b.Height + YardGoliath.HookGap);
                g.Load = null;
                b.T.SetParent(car.Deck, true);
                car.Load = b;
                job.Done = true;
            }
            else
            {
                g.State = $"{b.Id} {car.Name} 짐칸에서 들기 · {w}";
                yield return GoliathMove(g, car.Root.position.x, car.Root.position.z, null);
                yield return GoliathHoist(g, b.T.position.y + b.Height + YardGoliath.HookGap);
                b.T.SetParent(rig.Dynamic, true);
                car.Load = null;
                g.Load = b;
                b.State = $"골리앗 → {job.Slot.Name}";
                yield return GoliathHoist(g, GoliathCarryBottom + b.Height + YardGoliath.HookGap);
                job.Released = true;   // 차는 짐칸을 내리고 떠난다
                g.State = $"{b.Id} → {job.Slot.Name} · {w}";
                yield return GoliathMove(g, job.Slot.Pos.x, job.Slot.Pos.z, NearYaw(b.T.eulerAngles.y, job.Slot.Yaw));
                AddSupports(b, job.Slot);   // 반목 · 잭을 깔고 그 위로 내린다
                yield return GoliathHoist(g, job.Slot.Top + b.Height + YardGoliath.HookGap);
                g.Load = null;
                job.OnDropped?.Invoke();
                job.Done = true;
            }
            g.Lifts++;
            g.State = "훅 올림";
            yield return GoliathHoist(g, GoliathRestY);
        }
    }

    /// <summary>훅을 (x, z)로: 본체 주행(z)과 트롤리(x)가 같이 움직이고, 들고 있는 블록은 yaw로 천천히 돈다</summary>
    IEnumerator GoliathMove(YardGoliath g, float x, float z, float? yaw)
    {
        x = Mathf.Clamp(x, g.XMin, g.XMax); z = Mathf.Clamp(z, g.ZMin, g.ZMax);
        while (true)
        {
            float cx = Mathf.MoveTowards(g.X, x, goliathTrolley * dt);
            float cz = Mathf.MoveTowards(g.Z, z, goliathTravel * dt);
            bool turned = true;
            if (yaw.HasValue && g.Load != null)
            {
                float cur = g.Load.T.eulerAngles.y;
                float next = Mathf.MoveTowardsAngle(cur, yaw.Value, 1.5f * dt);   // 1.5°/s (회전 훅)
                g.Load.T.rotation = Quaternion.Euler(0f, next, 0f);
                turned = Mathf.Abs(Mathf.DeltaAngle(next, yaw.Value)) < 0.05f;
            }
            g.Set(cx, cz, g.HookY);
            if (Mathf.Abs(cx - x) < 0.01f && Mathf.Abs(cz - z) < 0.01f && turned) yield break;
            yield return null;
        }
    }

    IEnumerator GoliathHoist(YardGoliath g, float y)
    {
        while (Mathf.Abs(g.HookY - y) > 0.005f)
        {
            g.Set(g.X, g.Z, Mathf.MoveTowards(g.HookY, y, goliathHoist * dt));
            yield return null;
        }
    }

    /// <summary>트랜스포터가 칸 앞 통로에 섰다 → 그 야적장 골리앗에게 일을 맡기고 job이 끝날(또는 짐칸에서 들릴) 때까지 기다린다</summary>
    GJob CallGoliath(GJob job)
    {
        YardGoliath g = job.Erect ? (goliaths.TryGetValue(DockGoliathCode, out var dg) ? dg : null) : GoliathOf(job.Slot);
        if (g == null)
        {
            Debug.LogWarning($"골리앗 없음: {(job.Erect ? "도크" : job.Slot.Name)}");
            if (job.Erect && job.Car != null) job.Car.Load = null;
            job.OnDropped?.Invoke();
            job.Done = job.Released = true; return job;
        }
        job.Queued = SimTime;
        goliathJobs[g].Add(job);
        return job;
    }

    // ───────────────────────── 도장 ─────────────────────────

    // ── 도장 셀 13개 (2026-12-16 마스터 명세 1장 「논리 13」, 화면에는 4개) ──
    //  paintPool = 도장 중이거나 끝나고 운반을 기다리는 블록 (13개까지). 화면 셀 4개(cellBlock)에는 그중 일부만 보인다.
    //  - 들어올 때: 화면 셀에 내려놓는다. 그 셀에 보이던 블록은 숨김 (그리지 않은 셀로 들어간 셈, 도장은 계속)
    //  - 나갈 때 (운반을 시작할 때): 숨은 블록이면 빈 화면 셀(없으면 도장 중인 블록을 숨긴 셀)에 나타난다
    //  화면 셀 수가 도장 처리량을 막지 않는다
    class PaintJob { public SiteBlock B; public float Progress, Need; public int Cell = -1, LastCell = -1, FailVer = -1; public bool Taken; }
    readonly List<PaintJob> paintPool = new();
    int paintIncoming;
    public int PaintInProgress { get { int n = 0; foreach (var j in paintPool) if (j.Progress < 1f) n++; return n; } }
    public int PaintDoneWaiting => paintPool.Count - PaintInProgress;

    float PaintTimeOf(SiteBlock b)
    {
        if (b.PaintHours > 0f) return b.PaintHours * 3600f;   // 생산 일정 v0.3의 블록별 도장 시간
        var info = b.Go != null ? b.Go.GetComponent<SiteBlockInfo>() : null;
        int cls = 1;
        if (info != null && !string.IsNullOrEmpty(info.SizeCode) && info.SizeCode != "GRAND") cls = BlockCatalog.SizeClass(BlockCatalog.TypeOf(info.SizeCode));
        float h = ShipyardSiteLayout.PaintHoursByClass[cls] * (1f + ShipyardSiteLayout.PaintJitter * (2f * (float)rng.NextDouble() - 1f));
        return h * 3600f;   // TODO(팀 확정): 생산 일정 데이터가 오면 블록마다 그 값
    }

    PaintJob JobOf(SiteBlock b) => paintPool.Find(j => j.B == b);

    void HideAt(int v)
    {
        var b = cellBlock[v];
        if (b == null) return;
        var j = JobOf(b);
        if (j != null) { j.LastCell = v; j.Cell = -1; }
        b.Go.SetActive(false);
        cellBlock[v] = null;
    }

    void ShowAt(PaintJob j, int v)
    {
        var b = j.B;
        int from = j.LastCell >= 0 ? j.LastCell : v;
        Vector3 d = SiteRoutes.PaintCells[v].Pos - SiteRoutes.PaintCells[from].Pos; d.y = 0f;
        b.T.position += d;
        b.Go.SetActive(true);
        j.Cell = j.LastCell = v;
        cellBlock[v] = b;
    }

    /// <summary>쓸 수 있는 화면 셀: 들어오거나 나가는 운반이 없는 셀. 빈 셀 먼저, 없으면 도장 중인 블록이 보이는 셀 (숨길 수 있음)</summary>
    int FreeVisualCell()
    {
        for (int v = 0; v < cellBlock.Length; v++) if (!cellReserved[v] && !cellTaken[v] && cellBlock[v] == null) return v;
        for (int v = 0; v < cellBlock.Length; v++)
        {
            if (cellReserved[v] || cellTaken[v] || cellBlock[v] == null) continue;
            var j = JobOf(cellBlock[v]);
            if (j == null || j.Progress < 1f) return v;
        }
        for (int v = 0; v < cellBlock.Length; v++) if (!cellReserved[v] && !cellTaken[v]) return v;   // 끝나고 기다리는 블록도 숨길 수 있음
        return -1;
    }

    void Painting()
    {
        foreach (var j in paintPool)
        {
            var b = j.B;
            if (j.Progress < 1f)
            {
                j.Progress = Mathf.Min(1f, j.Progress + dtIn / j.Need);
                b.SetPaint(j.Progress);
                b.State = $"도장 중 {j.Progress:P0}" + (j.Cell < 0 ? " (그리지 않은 셀)" : "");
                if (j.Progress >= 1f) { PaintedCount++; b.WaitSince = SimTime; }
            }
            else if (!j.Taken) b.State = "도장 끝 · 운반 대기" + (j.Cell < 0 ? " (그리지 않은 셀)" : "");
        }
        for (int i = 0; i < cellBlock.Length; i++)
        {
            var b = cellBlock[i];
            if (b == null) { SetLamp(i, cellReserved[i] ? LampIncoming : LampOff); continue; }
            var j = JobOf(b);
            SetLamp(i, j != null && j.Progress < 1f ? LampWork : LampDone);
        }
    }

    void SetLamp(int i, Color c)
    {
        var r = rig.CellLamps[i];
        if (r == null) return;
        var mpb = new MaterialPropertyBlock();
        mpb.SetColor("_BaseColor", c);
        mpb.SetColor("_EmissionColor", c);
        r.SetPropertyBlock(mpb);
    }

    // ───────────────────────── 운반 일감 ─────────────────────────

    /// <summary>자리 상태를 보고 운반 일감을 만든다. 도착할 자리는 일감을 만들 때 예약한다</summary>
    void MakeTasks()
    {
        // 반출대(공장마다) → 빈 도장 셀. 오래 기다린 반출대부터
        for (int pass = 0; pass < transferBlock.Length; pass++)
        {
            int shop = -1;
            for (int k = 0; k < transferBlock.Length; k++)
                if (k != peBuilding && transferBlock[k] != null && !transferTaken[k] && (shop < 0 || transferBlock[k].WaitSince < transferBlock[shop].WaitSince)) shop = k;
            if (shop < 0) break;
            if (paintPool.Count + paintIncoming >= ShipyardSiteLayout.PaintCellsLogical) break;   // 논리 셀 13개가 다 참
            int c = FreeVisualCell();
            if (c < 0) break;
            var b = transferBlock[shop];
            int cell = c, sh = shop;
            transferTaken[sh] = true;
            HideAt(cell);   // 보이던 블록은 그리지 않은 셀로 (도장은 계속)
            cellReserved[cell] = true;
            paintIncoming++;
            pending.Add(new Task
            {
                Block = b, From = SiteRoutes.Shops[sh].Transfer, To = SiteRoutes.PaintCells[cell],
                OnPicked = () => { transferBlock[sh] = null; Metrics.PickedFromTransfer(SimTime - b.WaitSince); },
                OnDropped = () =>
                {
                    cellReserved[cell] = false; paintIncoming--;
                    if (cellBlock[cell] != null) HideAt(cell);
                    paintPool.Add(new PaintJob { B = b, Need = PaintTimeOf(b), Cell = cell, LastCell = cell });
                    cellBlock[cell] = b;
                },
            });
        }

        // 도장 끝난 셀 → 적치장 빈 칸 (계획이 정한 칸, 없으면 규칙)
        paintPool.Sort((x, y) => x.B.WaitSince.CompareTo(y.B.WaitSince));
        foreach (var j in paintPool.ToArray())
        {
            if (j.Progress < 1f || j.Taken) continue;
            var b = j.B;
            int v = j.Cell >= 0 ? j.Cell : FreeVisualCell();
            if (v < 0) break;
            // 자리가 없어 셀에서 기다림 (벌점, dt = 비로 운반이 멈추면 0). 야적장이 그대로면 다시 찾지 않음 (면적 배치 계산이 무거움)
            if (j.FailVer == yardVersion) { Metrics.PaintNoSlotSec += dt; continue; }
            int slot = ChooseSlot(SiteRoutes.PaintCells[v], b);
            if (slot < 0) { j.FailVer = yardVersion; Metrics.PaintNoSlotSec += dt; continue; }
            if (j.Cell < 0) { HideAt(v); ShowAt(j, v); }   // 운반을 시작할 때 화면 셀에 나타남
            int cell = v;
            var job = j;
            job.Taken = true;
            cellTaken[cell] = true;
            slotReserved[slot] = true;
            pending.Add(new Task
            {
                Block = b, From = SiteRoutes.PaintCells[cell], To = spots[slot],
                OnPicked = () => { cellBlock[cell] = null; cellTaken[cell] = false; paintPool.Remove(job); Metrics.PickedFromCell(SimTime - b.WaitSince); },
                OnDropped = () =>
                {
                    PlaceSpot(slot, b);
                    b.YardTime = SimTime; b.State = $"적치 {spots[slot].Name}";
                    Metrics.BlockToYard(SimTime - b.BornTime);
                },
            });
        }

        if (peShop >= 0) { SendToPreErection(); GrandToDock(); return; }
        if (peBuilding >= 0 && shipToPeStand) { SendToPeStand(); return; }
        // 반출: 계획이 있으면 반출 시각이 된 블록(이른 것부터, 동시에 maxOutgoing개까지),
        //       없으면 적치율이 shipOutAbove를 넘을 때 가장 오래 둔 블록 (한 번에 하나)
        int outgoing = 0;
        for (int k = 0; k < slotTaken.Count; k++) if (slotTaken[k]) outgoing++;
        while (outgoing < (Plan != null ? maxOutgoing : 1))
        {
            int pick = -1;
            for (int k = 0; k < slotBlock.Count; k++)
            {
                var c = slotBlock[k];
                if (c == null || slotTaken[k]) continue;
                if (Plan != null)
                {
                    // 납기에 도크에 닿도록: 칸 → 도크 운반 시간 + 여유만큼 먼저 출발
                    float leave = c.Due - Dist(spots[k].Node, SiteRoutes.OutNode) / loadedSpeed - shipOutMargin;
                    if (leave <= SimTime && (pick < 0 || c.Due < slotBlock[pick].Due)) pick = k;
                }
                else if (YardFill >= shipOutAbove && (pick < 0 || c.YardTime < slotBlock[pick].YardTime)) pick = k;
            }
            if (pick < 0) break;
            var b = slotBlock[pick];
            int slot = pick;
            slotTaken[slot] = true;
            outgoing++;
            b.State = "반출 대기";
            pending.Add(new Task
            {
                Block = b, From = spots[slot], To = null,
                OnPicked = () => { ReleaseSpot(slot); },
                OnDropped = () => { ShippedOut++; Metrics.ShippedOut(SimTime, b.Due); Blocks.Remove(b); Destroy(b.Go); },
            });
        }
    }

    // ───────────────────────── 선행탑재 (PE) ─────────────────────────

    static float LengthOf(SiteBlock b)
    {
        var info = b.Go != null ? b.Go.GetComponent<SiteBlockInfo>() : null;
        return info != null ? info.LengthM : BlockCatalog.MaxLength;
    }

    static float WidthOf(SiteBlock b)
    {
        var info = b.Go != null ? b.Go.GetComponent<SiteBlockInfo>() : null;
        return info != null ? info.WidthM : BlockCatalog.MaxWidth;
    }

    // ── 선행탑재 결합 (v1.2, 2026-12-15 지시문 · v1.2 그림 「블록 2 ~ 4개 결합」 + 사용자 선택 「그랜드 400 t 이하」) ──
    //  정반 한 면(35 × 26 m)에 블록을 두 줄(폭 방향)로 놓고, 줄마다 길이 방향으로 잇는다.
    //  그랜드 폭은 동문(폭 24 m)을 지나야 해서 22 m까지. 무게(블록 + 받침 합)는 가장 큰 트랜스포터(400 t) 이하 → 한 대가 도크로 옮김
    const float GrandMaxWidth = 22f;
    float GrandWidthLimit => Mathf.Min(ShipyardSiteLayout.PeBayWidth, GrandMaxWidth);
    [Tooltip("선행탑재: 블록이 2개 이상 모인 면은 이만큼(초) 새 블록이 안 오면 닫고 결합 시작. 1개뿐이면 3배 기다린 뒤 혼자 진행 (짝 없는 블록). TODO(팀 확정)")]
    [SerializeField] float peGatherWait = 1800f;
    public int PeSingles;   // 짝을 못 찾아 혼자 선행 의장한 블록 수

    /// <summary>블록 b(길이 L · 폭 B · 무게 w)가 이 면에 더 들어가나. 들어가면 줄 번호(0 · 1), 아니면 −1</summary>
    int FitLane(PeBay bay, float L, float B, float w)
    {
        if (bay.Closed || bay.Grand != null || bay.Parts.Count >= ShipyardSiteLayout.GrandMaxParts) return -1;
        if (bay.WeightT + w > BlockCatalog.MaxCarryT) return -1;
        float bl = ShipyardSiteLayout.PeBayLength, wl = GrandWidthLimit;
        // 줄 0: 줄 1이 비었을 때만 넓힐 수 있음 (줄 1 자리는 이미 정해짐)
        float w0 = Mathf.Max(bay.LaneW[0], B);
        if (bay.LaneL[0] + L <= bl + 0.01f && w0 + bay.LaneW[1] <= wl + 0.01f && (bay.LaneL[1] <= 0f || B <= bay.LaneW[0] + 0.01f)) return 0;
        if (bay.LaneL[0] > 0f && bay.LaneL[1] + L <= bl + 0.01f && bay.LaneW[0] + Mathf.Max(bay.LaneW[1], B) <= wl + 0.01f) return 1;
        return -1;
    }

    /// <summary>면에 블록을 받는다: 줄 lane의 끝 자리를 정해 둔다 (정반 위, 블록 바닥 가운데)</summary>
    void AddToBay(PeBay bay, SiteBlock b, int lane)
    {
        float L = LengthOf(b), B = WidthOf(b);
        float u = -ShipyardSiteLayout.PeBayLength / 2f + bay.LaneL[lane] + L / 2f;
        float v = -GrandWidthLimit / 2f + (lane == 0 ? 0f : bay.LaneW[0]) + B / 2f;
        var q = Quaternion.Euler(0f, bay.St.Yaw, 0f);
        bay.At[b] = bay.Center + q * new Vector3(v, 0f, u);
        bay.LaneL[lane] += L;
        bay.LaneW[lane] = Mathf.Max(bay.LaneW[lane], B);
        bay.WeightT += b.CarryT;
        bay.SumL = Mathf.Max(bay.LaneL[0], bay.LaneL[1]);
        bay.Parts.Add(b);
        bay.LastAdd = SimTime;
        peTarget[b] = bay;
    }

    static void ResetBay(PeBay bay)
    {
        bay.Parts.Clear(); bay.Placed = 0; bay.Closed = false; bay.SumL = 0f; bay.Progress = 0f; bay.Grand = null;
        bay.LaneL[0] = bay.LaneL[1] = bay.LaneW[0] = bay.LaneW[1] = 0f; bay.WeightT = 0f; bay.At.Clear();
    }

    /// <summary>
    /// 야적장 → 선행탑재 반입대 (한 번에 하나). 떠날 때: 계획이 있으면 반출 시각(납기에 반입대 도착), 없으면 적치율이 shipOutAbove 이상일 때.
    /// 블록마다 모으는 중인 면 중 들어가는 곳(블록이 가장 많이 모인 면 먼저), 없으면 빈 면. 면은 4개가 되거나 · 들어갈 블록이 없거나 · 오래 기다리면 닫고 결합
    /// </summary>
    void SendToPreErection()
    {
        int sh = peShop;
        var tr = SiteRoutes.Shops[sh].Transfer;
        // 고를 수 있는 블록 (납기 · 오래 둔 순)
        var ready = new List<int>();
        for (int k = 0; k < slotBlock.Count; k++)
        {
            var c = slotBlock[k];
            if (c == null || slotTaken[k]) continue;
            bool ok = Plan != null
                ? c.Due - Dist(spots[k].Node, tr.Node) / loadedSpeed - shipOutMargin <= SimTime
                : YardFill >= shipOutAbove;
            if (ok) ready.Add(k);
        }
        ready.Sort((a, c) => Plan != null ? slotBlock[a].Due.CompareTo(slotBlock[c].Due) : slotBlock[a].YardTime.CompareTo(slotBlock[c].YardTime));

        // 면 닫기
        foreach (var bay in peBays)
        {
            if (bay.Closed || bay.Parts.Count == 0) continue;
            float idle = SimTime - bay.LastAdd;
            bool anyFits = false;
            foreach (int k in ready) if (FitLane(bay, LengthOf(slotBlock[k]), WidthOf(slotBlock[k]), slotBlock[k].CarryT) >= 0) { anyFits = true; break; }
            int n = bay.Parts.Count;
            if (n >= ShipyardSiteLayout.GrandMaxParts
                || (n >= ShipyardSiteLayout.GrandMinParts && ((ready.Count > 0 && !anyFits) || idle > peGatherWait))
                || (n == 1 && idle > 3f * peGatherWait))
            {
                bay.Closed = true;
                if (n == 1) PeSingles++;
            }
        }

        if (peInbound || grandOnTransfer || transferBlock[sh] != null || transferIncoming[sh]) return;
        foreach (int k in ready)
        {
            var c = slotBlock[k];
            float L = LengthOf(c), B = WidthOf(c), w = c.CarryT;
            PeBay bay = null; int lane = -1;
            foreach (var x in peBays)
            {
                if (x.Parts.Count == 0) continue;
                int l = FitLane(x, L, B, w);
                if (l >= 0 && (bay == null || x.Parts.Count > bay.Parts.Count)) { bay = x; lane = l; }
            }
            if (bay == null)
                foreach (var x in peBays)
                    if (x.Parts.Count == 0 && x.Grand == null && !x.Closed) { bay = x; lane = 0; break; }
            if (bay == null) continue;

            var b = c;
            int slot = k;
            slotTaken[slot] = true;
            peInbound = true;
            AddToBay(bay, b, lane);
            b.State = $"선행탑재 {bay.St.Name}로 반출 대기";
            pending.Add(new Task
            {
                Block = b, From = spots[slot], To = tr,
                OnPicked = () => { ReleaseSpot(slot); },
                OnDropped = () =>
                {
                    transferBlock[sh] = b; peInbound = false; b.WaitSince = SimTime;
                    b.State = "반입대 · 크레인 대기";
                    ShippedOut++; Metrics.ShippedOut(SimTime, b.Due);   // 반출 = 야적장에서 선행탑재로 나감
                },
            });
            return;
        }
    }

    /// <summary>
    /// 마스터 명세 5장 반출: 납기(반출 시각 − 칸 → 반입대 운반 시간 − 여유)가 된 블록을 야적장 → 선행탑재 반입대로, 한 번에 하나.
    /// 계획이 없으면 적치율이 shipOutAbove 이상일 때 가장 오래 둔 블록. 반입대에 짐칸이 내려가 블록이 얹히면(인계 완료) 시뮬레이션 범위 끝
    /// </summary>
    void SendToPeStand()
    {
        if (peInboundCount >= standInboundMax) return;   // 반입대 1 + 대기 자리 1 (그 이상은 길에서 기다리게 되어 막힘)
        int sh = peBuilding;
        var tr = SiteRoutes.Shops[sh].Transfer;
        int pick = -1;
        for (int k = 0; k < slotBlock.Count; k++)
        {
            var c = slotBlock[k];
            if (c == null || slotTaken[k]) continue;
            if (Plan != null)
            {
                float leave = c.Due - Dist(spots[k].Node, tr.Node) / loadedSpeed - shipOutMargin;
                if (leave <= SimTime && (pick < 0 || c.Due < slotBlock[pick].Due)) pick = k;
            }
            else if (YardFill >= shipOutAbove && (pick < 0 || c.YardTime < slotBlock[pick].YardTime)) pick = k;
        }
        if (pick < 0) return;
        var b = slotBlock[pick];
        int slot = pick;
        slotTaken[slot] = true;
        peInboundCount++;
        b.State = "선행탑재 반입대로 반출 대기";
        pending.Add(new Task
        {
            Block = b, From = spots[slot], To = tr,
            OnPicked = () => { ReleaseSpot(slot); },
            OnDropped = () =>
            {
                peInboundCount--;
                if (standHolder != null) standDropped = true;   // 내린 차가 진입로를 빠져나와 앞마당 구간에 들어가면 다음 차 차례
                ShippedOut++; Metrics.ShippedOut(SimTime, b.Due);
                if (b.TempSince >= 0f) { Metrics.TempSec += SimTime - b.TempSince; b.TempSince = -1f; }
                Metrics.CarrySum += b.CarryM; Metrics.CarryN++;
                Blocks.Remove(b); Destroy(b.Go);   // 반입대 인계 = 시뮬레이션 범위 끝 (그랜드 블록은 도크에서 바로 조립된다고 가정)
            },
        });
    }

    /// <summary>반출대의 그랜드 블록 → 도크 (탑재)</summary>
    void GrandToDock()
    {
        int sh = peShop;
        if (!grandOnTransfer || transferTaken[sh] || transferBlock[sh] == null) return;
        var g = transferBlock[sh];
        transferTaken[sh] = true;
        pending.Add(new Task
        {
            Block = g, From = SiteRoutes.Shops[sh].Transfer, To = null,
            OnPicked = () => { transferBlock[sh] = null; transferTaken[sh] = false; grandOnTransfer = false; },
            OnDropped = () => { GrandOut++; Blocks.Remove(g); Destroy(g.Go); },
        });
    }

    /// <summary>다 모인 면은 블록을 결합하고 선행 의장 (peJoinTime, 공장 안이라 비 와도 계속). 시작할 때 블록들을 그랜드 블록 오브젝트 하나로 묶음</summary>
    void PreErection()
    {
        if (peBays == null) return;
        foreach (var bay in peBays)
        {
            if (!bay.Closed || bay.Parts.Count == 0 || bay.Placed < bay.Parts.Count || bay.Progress >= 1f) continue;
            if (bay.Grand == null) bay.Grand = MakeGrand(bay);
            bay.Progress = Mathf.Min(1f, bay.Progress + dtIn / peJoinTime);
            bay.Grand.State = bay.Progress < 1f ? $"결합 · 선행 의장 중 {bay.Progress:P0}" : "선행 의장 끝 · 크레인 대기";
            if (bay.Progress >= 1f) GrandMade++;
        }
    }

    /// <summary>면 위 블록들을 그랜드 블록 오브젝트(G-001 …) 하나로 묶는다. 원점 = 블록들을 감싼 사각형 가운데 바닥, 방향 = 면 방향</summary>
    SiteBlock MakeGrand(PeBay bay)
    {
        var q = Quaternion.Euler(0f, bay.St.Yaw, 0f);
        var inv = Quaternion.Inverse(q);
        float uMin = float.MaxValue, uMax = float.MinValue, vMin = float.MaxValue, vMax = float.MinValue, h = 0f, w = 0f, sup = 0f, due = float.PositiveInfinity, born = float.MaxValue;
        foreach (var p in bay.Parts)
        {
            var d = inv * (p.T.position - bay.Center);
            float L = LengthOf(p) / 2f, B = WidthOf(p) / 2f;
            uMin = Mathf.Min(uMin, d.z - L); uMax = Mathf.Max(uMax, d.z + L);
            vMin = Mathf.Min(vMin, d.x - B); vMax = Mathf.Max(vMax, d.x + B);
            h = Mathf.Max(h, p.Height); w += p.WeightT; sup += p.SupportT; due = Mathf.Min(due, p.Due); born = Mathf.Min(born, p.BornTime);
        }
        string id = $"G-{nextGrand++:000}";
        var go = new GameObject(id);
        go.transform.SetParent(rig.Dynamic, false);
        go.transform.SetPositionAndRotation(bay.Center + q * new Vector3((vMin + vMax) / 2f, 0f, (uMin + uMax) / 2f) + Vector3.up * 0f, q);
        var pos = go.transform.position; go.transform.position = new Vector3(pos.x, SiteRoutes.StandTop, pos.z);
        foreach (var p in bay.Parts) { p.T.SetParent(go.transform, true); p.State = $"그랜드 블록 {id}의 일부"; Blocks.Remove(p); }
        var first = bay.Parts[0].Go.GetComponent<SiteBlockInfo>();
        var info = go.AddComponent<SiteBlockInfo>();
        info.Id = id; info.Height = h; info.HeightM = h;
        info.SizeCode = "GRAND"; info.ShapeId = first != null ? first.ShapeId : 1;
        info.ShapeName = $"그랜드 블록 ({bay.Parts.Count}개: {string.Join(" + ", bay.Parts.ConvertAll(x => x.Id))})";
        info.LengthM = uMax - uMin; info.WidthM = vMax - vMin; info.WeightT = w;
        var g = SiteBlock.From(info);
        g.SupportT = sup; g.Due = due; g.BornTime = born;
        Blocks.Add(g);
        return g;
    }

    /// <summary>
    /// 선행탑재 공정장 천장 크레인: 1) 선행 의장 끝난 블록 → 반출대 (비어 있을 때) 2) 반입대 블록 → 정해진 정반 칸 자리.
    /// 반입대와 반출대는 같은 자리(동문 안) 하나
    /// </summary>
    IEnumerator PeCraneLoop(int shop)
    {
        const float idleHook = 14f;
        var crane = cranes[shop];
        var tr = SiteRoutes.Shops[shop].Transfer;
        while (true)
        {
            PeBay done = null;
            foreach (var x in peBays) if (x.Grand != null && x.Progress >= 1f) { done = x; break; }
            if (done != null && transferBlock[shop] == null && !peInbound)
            {
                transferIncoming[shop] = true;
                var g = done.Grand;
                crane.State = $"{g.Id} 집으러 감";
                yield return CraneMove(crane, g.T.position.x, g.T.position.z);
                yield return Hoist(crane, g.T.position.y + g.Height + 0.6f);
                crane.Load = g;
                ResetBay(done);
                g.State = "크레인으로 운반 중";
                crane.State = $"{g.Id} → 반출대";
                yield return Hoist(crane, Mathf.Max(idleHook, SiteRoutes.StandTop + g.Height + 2f));
                yield return CraneMove(crane, tr.Pos.x, tr.Pos.z);
                yield return Hoist(crane, SiteRoutes.StandTop + g.Height + 0.6f);
                crane.Load = null;
                transferBlock[shop] = g;
                grandOnTransfer = true;
                transferTaken[shop] = false;
                transferIncoming[shop] = false;
                g.WaitSince = SimTime;
                g.State = "반출대 · 도크로 운반 대기";
                crane.State = "복귀";
                yield return Hoist(crane, idleHook);
                continue;
            }
            var b = transferBlock[shop];
            if (b != null && !grandOnTransfer && peTarget.TryGetValue(b, out var bay))
            {
                transferIncoming[shop] = true;
                crane.State = $"{b.Id} 집으러 감";
                yield return CraneMove(crane, tr.Pos.x, tr.Pos.z);
                yield return Hoist(crane, b.T.position.y + b.Height + 0.6f);
                crane.Load = b;
                transferBlock[shop] = null;
                transferIncoming[shop] = false;
                var dst = bay.At.TryGetValue(b, out var at) ? at : bay.Center;   // 받을 때 정한 줄 끝 자리
                b.State = "크레인으로 운반 중";
                crane.State = $"{b.Id} → {bay.St.Name}";
                yield return Hoist(crane, Mathf.Max(idleHook, SiteRoutes.StandTop + b.Height + 2f));
                b.T.rotation = Quaternion.Euler(0f, bay.St.Yaw, 0f);   // 정반 길이 방향으로 맞춤
                yield return CraneMove(crane, dst.x, dst.z);
                yield return Hoist(crane, SiteRoutes.StandTop + b.Height + 0.6f);
                crane.Load = null;
                bay.Placed++;
                peTarget.Remove(b);
                b.State = $"선행탑재 {bay.St.Name} · " + (bay.Closed && bay.Placed == bay.Parts.Count ? "결합 시작" : $"다음 블록 기다림 ({bay.Placed}/{ShipyardSiteLayout.GrandMaxParts}개까지)");
                crane.State = "복귀";
                yield return Hoist(crane, idleHook);
                continue;
            }
            crane.State = "대기";
            yield return null;
        }
    }

    /// <summary>
    /// 적치장 칸 고르기. 1) 계획 JSON이 정한 칸(yard_slot)이 비어 있으면 그 칸 2) 아니면 규칙(Rule)대로.
    /// TODO(팀 확정): 팀 적치 최적화 엔진은 yard_slot으로 칸을 넘겨주면 된다 (탑재 순서·꺼낼 때 치울 블록 수를 반영한 결과).
    /// 지금 적치장은 칸마다 통로에서 바로 들어가므로 "앞 블록 치우기"는 없다
    /// </summary>
    int ChooseSlot(SiteStand from, SiteBlock b)
    {
        if (AreaMode) return ChooseArea(from, b);
        if (Exp == Experiment.SlotOurs) return ChooseSlotOurs(from, b);
        var slots = spots;
        if (b.PlanSlot != null)
        {
            int k = slots.FindIndex(s => s.Name == b.PlanSlot || s.Node == b.PlanSlot);
            if (k >= 0 && SlotFree(k) && FitsAisle(b, k)) { PlanSlotUsed++; return k; }
        }
        var free = new List<(int k, float cost)>();
        for (int k = 0; k < slots.Count; k++)
        {
            if (!SlotFree(k) || !FitsAisle(b, k)) continue;
            float dIn = Dist(from.Node, slots[k].Node);
            if (dIn < 0f) continue;
            float cost = Rule == SlotRule.Nearest ? dIn : dIn + Dist(slots[k].Node, OutboundNode);   // 왕복 = 들어오는 길 + 반출 길 (마스터 명세: 반출 = 선행탑재 반입대)
            cost += SizePenalty(b, k);
            free.Add((k, cost));
        }
        if (free.Count == 0) return -1;
        free.Sort((a, c) => a.cost.CompareTo(c.cost));
        if (Rule != SlotRule.DueAware || float.IsInfinity(b.Due)) return free[0].k;
        // 반출까지 남은 시간이 짧을수록 줄 앞(왕복 거리 짧은 칸), 길수록 뒤 → 좋은 칸을 곧 나갈 블록에게 아껴 둠
        float u = Mathf.Clamp01((b.Due - SimTime) / dueHorizon);
        return free[Mathf.RoundToInt(u * (free.Count - 1))].k;
    }

    bool SlotFree(int k) => spots[k] != null && slotBlock[k] == null && !slotReserved[k];

    // ───────────── 야적장 자리 (칸 · 면적 배치 공통, 2026-12-16) ─────────────

    int AddSpot(SiteStand st, YardArea.Spot sp)
    {
        if (AreaMode)
            for (int k = 0; k < spots.Count; k++)
                if (spots[k] == null && slotBlock[k] == null && !slotReserved[k] && !slotTaken[k]) { spots[k] = st; areaSpot[k] = sp; yardVersion++; return k; }
        spots.Add(st); slotBlock.Add(null); slotReserved.Add(false); slotTaken.Add(false); areaSpot.Add(sp);
        yardVersion++;
        return spots.Count - 1;
    }

    /// <summary>처음부터 적치장에 있는 블록의 자리: 칸 배치 = 그 칸, 면적 배치 = 그 칸 가운데에 직각으로 놓인 자리</summary>
    int InitialSpot(SiteBlockInfo info)
    {
        if (!AreaMode) return info.Slot;
        var slot = SiteRoutes.YardSlots[info.Slot];
        var strip = area.Strips.Find(x => x.Slots.Contains(info.Slot));
        if (strip == null) return -1;
        var size = YardArea.FootSize(Mathf.Max(info.LengthM, info.WidthM), Mathf.Min(info.LengthM, info.WidthM), false);
        var foot = new Rect(slot.Pos.x - size.x / 2f, slot.Pos.z - size.y / 2f, size.x, size.y);
        var sp = new YardArea.Spot { S = strip, Foot = foot };
        strip.Spots.Add(sp);
        return AddSpot(new SiteStand { Name = $"{strip.YardCode}-a{++areaSeq}", Node = slot.Node, Pos = slot.Pos, Yaw = slot.Yaw, Zone = slot.Zone, OnGround = true }, sp);
    }

    bool IsTemp(int k) => spots[k] != null && ShipyardSiteLayout.YardCodeOfSlot(spots[k].Name) == ShipyardSiteLayout.TempYardCode;

    /// <summary>블록이 자리에 놓임 (골리앗이 내려놓음)</summary>
    void PlaceSpot(int k, SiteBlock b)
    {
        slotBlock[k] = b; slotReserved[k] = false; slotTaken[k] = false;
        if (areaSpot[k] != null) { areaSpot[k].Owner = b; areaSpot[k].Due = b.Due; }
        if (IsTemp(k)) { Metrics.TempSent++; b.TempSince = SimTime; }
        else { Metrics.RegularNow++; Metrics.RegularMax = Mathf.Max(Metrics.RegularMax, Metrics.RegularNow); }
        yardVersion++;
    }

    /// <summary>블록이 자리에서 들림 (트랜스포터 짐칸으로). 면적 배치 자리는 없앰</summary>
    void ReleaseSpot(int k)
    {
        if (slotBlock[k] != null && !IsTemp(k)) Metrics.RegularNow--;
        slotBlock[k] = null; slotTaken[k] = false;
        if (areaSpot[k] != null) { areaSpot[k].S.Spots.Remove(areaSpot[k]); areaSpot[k] = null; spots[k] = null; }
        yardVersion++;
    }

    /// <summary>지금 임시 야적장에 있는 블록들이 머문 시간 합 (아직 안 나간 것)</summary>
    public float LiveTempSec
    {
        get { float t = 0f; foreach (var b in Blocks) if (b.TempSince >= 0f) t += SimTime - b.TempSince; return t; }
    }

    static SiteBlockInfo InfoOf(SiteBlock b) => b.Go != null ? b.Go.GetComponent<SiteBlockInfo>() : null;

    int SizeClassOf(SiteBlock b)
    {
        var info = InfoOf(b);
        if (info == null || string.IsNullOrEmpty(info.SizeCode) || info.SizeCode == "GRAND") return 1;
        return BlockCatalog.SizeClass(BlockCatalog.TypeOf(info.SizeCode));
    }

    YardChoiceContext ContextOf(SiteBlock b)
    {
        var info = InfoOf(b);
        float l = info != null ? Mathf.Max(info.LengthM, info.WidthM) : BlockCatalog.MaxLength;
        float w = info != null ? Mathf.Min(info.LengthM, info.WidthM) : BlockCatalog.MaxWidth;
        return new YardChoiceContext { Now = SimTime, Due = b.Due, LengthM = l, WidthM = w, SizeClass = SizeClassOf(b), AreaMode = AreaMode };
    }

    /// <summary>실험 2: 칸 배치 + 우리 알고리즘 (빈 칸 = 후보)</summary>
    int ChooseSlotOurs(SiteStand from, SiteBlock b)
    {
        var ctx = ContextOf(b);
        var cands = new List<YardCandidate>();
        for (int k = 0; k < spots.Count; k++)
        {
            if (!SlotFree(k) || !FitsAisle(b, k)) continue;
            float dIn = Dist(from.Node, spots[k].Node);
            if (dIn < 0f) continue;
            string code = ShipyardSiteLayout.YardCodeOfSlot(spots[k].Name);
            bool temp = code == ShipyardSiteLayout.TempYardCode;
            cands.Add(new YardCandidate
            {
                Slot = k, YardCode = code, Temp = temp, DistIn = dIn, DistOut = Mathf.Max(0f, Dist(spots[k].Node, OutboundNode)),
                SizeMismatch = temp ? 0f : Mathf.Abs(ctx.SizeClass - ShipyardSiteLayout.YardSizeClass(code)),
            });
        }
        if (cands.Count == 0) return -1;
        int i = OurChooser.Choose(ctx, cands);
        return i >= 0 ? cands[i].Slot : -1;
    }

    /// <summary>실험 3 · 4: 면적 배치. 배치 구역마다 놓을 수 있는 자리를 후보로 만들고 고른 자리를 새 자리로 만든다</summary>
    int ChooseArea(SiteStand from, SiteBlock b)
    {
        var ctx = ContextOf(b);
        var cands = new List<YardCandidate>();
        var nodeOf = new List<string>();
        for (int si = 0; si < area.Strips.Count; si++)
        {
            var s = area.Strips[si];
            if (ctx.WidthM >= SiteRoutes.YardAisleW[s.Zone] || !AllowedIn(b, s.YardCode)) continue;   // 블록 폭이 통로 · 출입구 폭보다 작아야 함 · 일정의 allowed_yards
            bool temp = s.YardCode == ShipyardSiteLayout.TempYardCode;
            for (int o = 0; o < 2; o++)
            {
                bool turned = o == 1;
                foreach (var foot in area.Free(s, ctx.LengthM, ctx.WidthM, turned))
                {
                    string node = NodeFor(s, foot.center.x);
                    float dIn = Dist(from.Node, node);
                    if (dIn < 0f) continue;
                    var c = new YardCandidate
                    {
                        Strip = si, Foot = foot, Turned = turned, YardCode = s.YardCode, Temp = temp,
                        DistIn = dIn, DistOut = Mathf.Max(0f, Dist(node, OutboundNode)),
                        Depth = YardArea.Dist(s, foot), Left = foot.xMin,
                        SizeMismatch = temp ? 0f : Mathf.Abs(ctx.SizeClass - ShipyardSiteLayout.YardSizeClass(s.YardCode)),
                    };
                    if (Exp == Experiment.AreaOurs)   // 단순 규칙은 막힘을 보지 않음 (계산도 아낌)
                    {
                        c.BlockedBy = area.Blockers(s, foot, null).Count;
                        foreach (var p in area.WouldBlock(s, foot)) { c.WillBlock++; if (p.Due < b.Due) c.WillBlockEarlier++; }
                    }
                    cands.Add(c); nodeOf.Add(node);
                }
            }
        }
        if (cands.Count == 0) return -1;
        int i = (Exp == Experiment.AreaOurs ? OurChooser : simpleChooser).Choose(ctx, cands);
        if (i < 0) return -1;
        var ch = cands[i];
        var strip = area.Strips[ch.Strip];
        var sp = new YardArea.Spot { S = strip, Foot = ch.Foot, Turned = ch.Turned, Owner = b, Due = b.Due };
        strip.Spots.Add(sp);
        float yaw = ch.Turned ? 90f : strip.AisleNorth ? 180f : 0f;
        var st = new SiteStand
        {
            Name = $"{strip.YardCode}-a{++areaSeq}", Node = nodeOf[i], Pos = new Vector3(ch.Foot.center.x, 0f, ch.Foot.center.y),
            Yaw = yaw, Zone = strip.Zone, OnGround = true,
        };
        return AddSpot(st, sp);
    }

    /// <summary>배치 구역에서 x에 가장 가까운 칸의 노드 (트랜스포터는 그 칸 앞 통로에 섬)</summary>
    static string NodeFor(YardArea.Strip s, float x)
    {
        int best = s.Slots[0];
        foreach (int k in s.Slots)
            if (Mathf.Abs(SiteRoutes.YardSlots[k].Pos.x - x) < Mathf.Abs(SiteRoutes.YardSlots[best].Pos.x - x)) best = k;
        return SiteRoutes.YardSlots[best].Node;
    }

    // ───────────── 막힌 블록 · 통로 잡기 (명세 7장 · 11장 9번) ─────────────
    //  안쪽 블록을 넣거나 꺼낼 때 앞 블록이 통로 길에 있으면: 통로를 잡고 → 앞 블록을 통로 옆으로 비켜 두고 → 안쪽 작업 → 앞 블록을 원래 자리에.
    //  다시 놓을 때까지 다른 차는 그 통로에 들어오지 않고 통로 앞에서 기다림 (그 시간은 4 · 5 · 7 · 8번 시간에 안 셈, 입고 · 출고 시간에는 넣음)

    class Relocation
    {
        public string Lane;
        public SiteTransporter Car;
        public float QueueWait;   // 골리앗 차례 기다림 (비교 지표에서 뺌)
        public readonly List<(SiteBlock b, SiteStand home)> Moved = new();
    }
    readonly Dictionary<string, Relocation> aisleHolds = new();
    readonly Dictionary<SiteTransporter, float> aisleWaitOf = new();
    static HashSet<string> yardCodes;

    /// <summary>야적장 줄 통로 노드(W_L1_3)면 그 통로 이름(W_L1), 아니면 null</summary>
    static string LaneKeyOf(string n)
    {
        if (n == null) return null;
        if (yardCodes == null)
        {
            yardCodes = new HashSet<string>();
            foreach (var st in ShipyardSiteLayout.Stations) if (st.Role == SiteRole.Yard) yardCodes.Add(st.Code);
        }
        int u = n.IndexOf("_L", System.StringComparison.Ordinal);
        if (u <= 0 || !yardCodes.Contains(n.Substring(0, u))) return null;
        int v = n.IndexOf('_', u + 2);
        return v < 0 ? null : n.Substring(0, v);
    }

    static string LaneOfStand(SiteStand st)
    {
        foreach (var n in SiteRoutes.Graph.Neighbors(st.Node)) { var k = LaneKeyOf(n); if (k != null) return k; }
        return null;
    }

    float AisleWaitOf(SiteTransporter t) => aisleWaitOf.TryGetValue(t, out float w) ? w : 0f;

    /// <summary>야적장 자리에서 골리앗 작업 전: (면적 배치) 통로 차례를 기다리고, 막혔으면 앞 블록을 통로 옆으로 뺀다</summary>
    IEnumerator BeforeGround(SiteTransporter t, SiteStand stand, Relocation r)
    {
        if (!AreaMode) yield break;
        int k = spots.IndexOf(stand);
        var sp = k >= 0 ? areaSpot[k] : null;
        if (sp == null) yield break;
        string lane = LaneOfStand(stand);
        if (lane == null) yield break;
        string st0 = t.State;
        float w0 = SimTime;
        while (aisleHolds.TryGetValue(lane, out var h) && h != r) { t.State = st0 + " · 통로 비우는 중 기다림"; yield return null; }
        if (SimTime > w0) { Metrics.AisleWaitSec += SimTime - w0; aisleWaitOf[t] = AisleWaitOf(t) + SimTime - w0; }
        t.State = st0;
        var list = area.Blockers(sp.S, sp.Foot, sp).FindAll(p => p.Owner is SiteBlock pb && slotBlock.Contains(pb));
        if (list.Count == 0) yield break;
        r.Lane = lane; r.Car = t;
        aisleHolds[lane] = r;
        var corridor = YardArea.Corridor(sp.S, sp.Foot);
        var yard = SiteRoutes.YardZones[sp.S.Zone];
        for (int i = 0; i < list.Count; i++)
        {
            var pb = (SiteBlock)list[i].Owner;
            int hk = areaSpot.IndexOf(list[i]);
            if (hk < 0) continue;
            var pos = YardArea.Aside(sp.S, corridor, LengthOf(pb), i, yard);
            var aside = new SiteStand { Name = $"{sp.S.YardCode}-통로{i + 1}", Pos = new Vector3(pos.x, 0f, pos.y), Yaw = 90f, Zone = sp.S.Zone, OnGround = true };
            t.State = st0 + $" · 앞 블록 {pb.Id} 빼는 중 ({i + 1}/{list.Count})";
            var job = CallGoliath(new GJob { Shift = true, Slot = aside, Block = pb });
            while (!job.Done) yield return null;
            r.QueueWait += job.Started - job.Queued;
            if (job.Skipped) continue;
            r.Moved.Add((pb, spots[hk]));
            Metrics.Relocated++;
        }
        t.State = st0;
    }

    /// <summary>안쪽 작업이 끝나면 빼 둔 앞 블록을 원래 자리에 (나중에 뺀 것부터) 놓고 통로를 놓아줌</summary>
    IEnumerator PutBack(Relocation r, GJob main)
    {
        while (!main.Done) yield return null;
        for (int i = r.Moved.Count - 1; i >= 0; i--)
        {
            var (pb, home) = r.Moved[i];
            var job = CallGoliath(new GJob { Shift = true, Slot = home, Block = pb });
            while (!job.Done) yield return null;
            pb.State = $"적치 {home.Name}";
        }
        if (r.Lane != null && aisleHolds.TryGetValue(r.Lane, out var h) && h == r) aisleHolds.Remove(r.Lane);
    }

    /// <summary>반출 목적지 노드: 선행탑재 반입대 (마스터 명세), 끄면 예전 도크</summary>
    string OutboundNode => ShipsToPeStand ? peStandNode ?? SiteRoutes.OutNode : SiteRoutes.OutNode;

    /// <summary>블록 폭(짧은 변)이 그 야적장 출입구 · 통로 폭보다 작은가 (2026-12-15 팀 답: 서쪽 · 동쪽 1은 15 m, 동쪽 2 · 임시는 20 m)</summary>
    bool FitsAisle(SiteBlock b, int slot)
    {
        var info = b.Go != null ? b.Go.GetComponent<SiteBlockInfo>() : null;
        float w = info != null ? Mathf.Min(info.WidthM, info.LengthM) : BlockCatalog.MaxWidth;
        if (!AllowedIn(b, ShipyardSiteLayout.YardCodeOfSlot(spots[slot].Name))) return false;
        return w < SiteRoutes.YardAisleW[spots[slot].Zone];
    }

    /// <summary>생산 일정의 allowed_yards에 그 야적장이 있는가 (없으면 통로 폭으로만 판단)</summary>
    static bool AllowedIn(SiteBlock b, string yardCode)
    {
        if (string.IsNullOrEmpty(b.AllowedYards)) return true;
        foreach (var y in b.AllowedYards.Split('|')) if (y == yardCode) return true;
        return false;
    }

    [Tooltip("크기 등급이 야적장과 한 단계 안 맞을 때 더하는 거리 벌점 m (큰 블록 → 동쪽 2, 작은 블록 → 서쪽 위주)")]
    [SerializeField] float sizeMismatchPenalty = 1000f;
    [Tooltip("임시 야적장 칸 벌점 (거리 m). 아주 크게 → 정규 야적장 3곳이 모두 찼을 때만 씀")]
    [SerializeField] float tempYardPenalty = 100000f;
    [Tooltip("처음부터 야적장에 블록을 채워 둘지 (끄면 모든 야적장이 빈 채로 시작, 2026-12-14). 바꾼 뒤 메뉴 SHI/Shipyard Blocks/Put Blocks In Stockyard")]
    [SerializeField] bool startWithBlocks = false;
    [Tooltip("선행탑재: 그랜드 블록 하나의 결합 · 선행 의장 작업 시간 (시뮬레이션 초, v1.2 블록 2 ~ 4개 결합). TODO(팀 확정)")]
    [SerializeField] float peJoinTime = 900f;

    /// <summary>블록 크기 등급과 칸이 있는 야적장의 등급이 다른 만큼 벌점 (ShipyardSiteLayout.YardSizeClass)</summary>
    float SizePenalty(SiteBlock b, int slot)
    {
        string yard = ShipyardSiteLayout.YardCodeOfSlot(spots[slot].Name);
        if (yard == ShipyardSiteLayout.TempYardCode) return tempYardPenalty;   // 임시 야적장: 크기 구분 없이, 정규 야적장이 다 찼을 때만
        var info = b.Go != null ? b.Go.GetComponent<SiteBlockInfo>() : null;
        if (info == null || string.IsNullOrEmpty(info.SizeCode)) return 0f;
        int have = BlockCatalog.SizeClass(BlockCatalog.TypeOf(info.SizeCode));
        int want = ShipyardSiteLayout.YardSizeClass(ShipyardSiteLayout.YardCodeOfSlot(spots[slot].Name));
        return Mathf.Abs(have - want) * sizeMismatchPenalty;
    }

    /// <summary>길 그래프 위 거리 (캐시). 길이 없으면 −1</summary>
    float Dist(string a, string b)
    {
        if (distCache.TryGetValue((a, b), out float d)) return d;
        var path = SiteRoutes.Graph.Path(a, b);
        d = path == null ? -1f : SiteRoutes.Graph.Length(path);
        distCache[(a, b)] = d;
        return d;
    }

    public float YardFill
    {
        get
        {
            if (slotBlock.Count == 0 && !AreaMode) return 0f;
            if (AreaMode) return area != null && area.TotalArea > 0f ? area.UsedArea / area.TotalArea : 0f;
            int n = 0;
            for (int k = 0; k < slotBlock.Count; k++) if (slotBlock[k] != null || slotReserved[k]) n++;
            return n / (float)slotBlock.Count;
        }
    }

    public int YardCount
    {
        get { int n = 0; if (slotBlock != null) foreach (var b in slotBlock) if (b != null) n++; return n; }
    }

    // ── 트랜스포터 등급 (2026-12-15 팀 요청 · 팀 답) ──
    //  v1.2 (2026-12-15 지시문 · v1.2 그림): 150 t급 3대 · 300 t급 2대 · 400 t급 1대, 1대가 블록 하나를 옮긴다 (합동 운반 없음).
    //  일감마다 블록 + 받침 무게(CarryT) 이상인 차 중 가장 작은 등급, 같으면 출발지까지 가까운 차.
    //  블록은 뽑을 때부터 400 t 이하 (BlockCatalog.MaxCarryT). 그래도 넘으면 가장 큰 차가 옮기고 OverCapacityMoves로 셈
    public int OverCapacityMoves;
    public static float CapacityOf(SiteTransporter t) => t.CapacityT > 0f ? t.CapacityT : BlockCatalog.MaxCarryT;

    /// <summary>
    /// 먼저 생긴 일감부터. 맞는 등급의 빈 차가 없으면 그 일감은 두고 다음 일감으로 (작은 블록이 큰 블록 뒤에서 기다리지 않게).
    /// 일 없는 차는 30초 뒤 대기 자리로
    /// </summary>
    void AssignTasks()
    {
        float maxCap = 0f;
        foreach (var t in rig.Transporters) maxCap = Mathf.Max(maxCap, CapacityOf(t));
        for (int ti = 0; ti < pending.Count; ti++)
        {
            var task = pending[ti];
            float w = Mathf.Min(task.Block.CarryT, maxCap);
            SiteTransporter best = null;
            float bestCap = float.MaxValue, bestD = float.MaxValue;
            foreach (var t in rig.Transporters)
            {
                if (t.Busy || CapacityOf(t) < w) continue;
                var p = SiteRoutes.Graph.Path(t.Node, task.From.Node);
                if (p == null) continue;
                float d = SiteRoutes.Graph.Length(p), cap = CapacityOf(t);
                if (cap < bestCap - 0.1f || (Mathf.Abs(cap - bestCap) < 0.1f && d < bestD)) { bestCap = cap; bestD = d; best = t; }
            }
            if (best == null) continue;
            if (task.Block.CarryT > CapacityOf(best)) OverCapacityMoves++;
            pending.RemoveAt(ti--);
            best.Busy = true;
            Run(RunTask(best, task));
        }
        foreach (var t in rig.Transporters)
        {
            if (t.Busy) { idleSince.Remove(t); continue; }
            if (!idleSince.ContainsKey(t)) idleSince[t] = SimTime;
            if (t.Node != t.Home && SimTime - idleSince[t] > 30f && !CanServeAny(t))
            {
                t.Busy = true;
                Run(GoHome(t));
            }
        }
    }

    bool CanServeAny(SiteTransporter t)
    {
        foreach (var task in pending) if (CapacityOf(t) >= task.Block.CarryT) return true;
        return false;
    }

    readonly HashSet<SiteTransporter> onTask = new();

    // ───────────────────────── 받침 (반목 · 스크류 잭 · 서포트) ─────────────────────────

    readonly Dictionary<SiteBlock, GameObject> supports = new();
    public int SupportCount(out int keels, out int jacks, out int shores)
    {
        keels = jacks = shores = 0;
        foreach (var kv in supportCounts) { keels += kv.Value.x; jacks += kv.Value.y; shores += kv.Value.z; }
        return supports.Count;
    }
    readonly Dictionary<SiteBlock, Vector3Int> supportCounts = new();

    /// <summary>적치장 칸 st에 놓일 블록 b 밑에 받침을 만든다 (블록은 칸 자리에 있음)</summary>
    void AddSupports(SiteBlock b, SiteStand st)
    {
        RemoveSupports(b);
        var info = b.Go != null ? b.Go.GetComponent<SiteBlockInfo>() : null;
        if (info == null || rig.SupportMats == null || rig.SupportMats.Length < 4) return;
        supports[b] = SiteSupports.BuildYard(rig.Dynamic, info, st.Pos, st.Yaw, bottomProfiles, rig.SupportMats, out int k, out int j, out int s);
        supportCounts[b] = new Vector3Int(k, j, s);
    }

    void RemoveSupports(SiteBlock b)
    {
        if (!supports.TryGetValue(b, out var go)) return;
        if (go != null)
        {
            var mf = go.GetComponent<MeshFilter>();
            if (mf != null) Destroy(mf.sharedMesh);
            Destroy(go);
        }
        supports.Remove(b);
        supportCounts.Remove(b);
    }

    IEnumerator RunTask(SiteTransporter t, Task task)
    {
        onTask.Add(t);
        string dest = task.To != null ? task.To.Name : "도크 (탑재)";   // 선행탑재 반입대도 받침대 (짐칸이 내려가 얹히면 인계 완료)
        t.State = $"{task.Block.Id} 가지러 {task.From.Name}";
        var toFrom = SiteRoutes.Graph.Path(t.Node, task.From.Node);
        if (task.From.OnGround && toFrom != null && toFrom.Count >= 2)
        {
            // 야적장 칸 (2026-12-15): 칸 앞 통로에 서서 짐칸을 올려 두면 골리앗이 블록을 들어 실어 준다
            float aw0 = AisleWaitOf(t);
            yield return Drive(t, toFrom.GetRange(0, toFrom.Count - 1));
            float arrive = SimTime;
            yield return Deck(t, up: true, null);
            t.State = $"{task.Block.Id} 골리앗 기다림 (싣기)";
            working.Add(t);
            var reloc = new Relocation();
            yield return BeforeGround(t, task.From, reloc);
            var job = CallGoliath(new GJob { Pick = true, Slot = task.From, Block = task.Block, Car = t, OnPicked = task.OnPicked });
            while (!job.Done) yield return null;
            Metrics.OutSec += SimTime - arrive - reloc.QueueWait - (job.Started - job.Queued) + AisleWaitOf(t) - aw0; Metrics.OutN++;
            if (reloc.Lane != null) Run(PutBack(reloc, job));
            working.Remove(t);
            t.State = $"{task.Block.Id} 싣고 출발";
        }
        else
        {
            yield return Drive(t, toFrom);
            t.State = $"{task.Block.Id} 싣는 중";
            yield return Deck(t, up: true, task.Block);
            task.OnPicked?.Invoke();
        }
        task.Block.State = $"운반 중 → {dest}";
        t.State = $"{task.Block.Id} → {dest}";
        var hand = new Handover { Block = task.Block, Car = t, To = dest };
        if (task.To != null && task.To.OnGround)
        {
            // 야적장 칸: 칸 앞 통로에 서면 골리앗이 짐칸에서 들어 칸에 내려놓는다. 들어 올리면 차는 바로 떠남
            var toSlot = SiteRoutes.Graph.Path(t.Node, task.To.Node);
            float aw0 = AisleWaitOf(t);
            if (toSlot != null && toSlot.Count >= 2) yield return Drive(t, toSlot.GetRange(0, toSlot.Count - 1));
            float arrive = SimTime;
            t.State = $"{task.Block.Id} 골리앗 기다림 (내리기)";
            working.Add(t);
            var reloc = new Relocation();
            yield return BeforeGround(t, task.To, reloc);
            var job = CallGoliath(new GJob { Pick = false, Slot = task.To, Block = task.Block, Car = t, OnDropped = task.OnDropped });
            hand.Since = SimTime;
            while (!job.Released) yield return null;
            Metrics.InSec += SimTime - arrive - reloc.QueueWait - (job.Started - job.Queued) + AisleWaitOf(t) - aw0; Metrics.InN++;
            if (reloc.Lane != null) Run(PutBack(reloc, job));
            HandedOverTo(hand, job.Slot.Name);   // 골리앗이 짐칸에서 들어 올림
            yield return Deck(t, up: false, null);
            working.Remove(t);   // 짐칸까지 내린 뒤 (그 전에 빼면 뒤차가 바로 그냥 지나감)
        }
        else if (task.To != null)
        {
            yield return Drive(t, SiteRoutes.Graph.Path(t.Node, task.To.Node));
            t.State = $"{task.Block.Id} 내리는 중";
            hand.Since = SimTime;
            yield return Deck(t, up: false, task.Block);
            task.OnDropped?.Invoke();
            if (t.Load == null) HandedOverTo(hand, task.To.Name);   // 블록이 받침대에 얹히고 짐칸이 떨어짐
        }
        else
        {
            // 도크 (2026-12-15): OUT(골리앗 밑)에 서서 기다리면 도크 골리앗이 짐칸에서 들어 올림 = 인계 완료 → 그때 해제
            yield return Drive(t, SiteRoutes.Graph.Path(t.Node, SiteRoutes.OutNode));
            t.State = $"{task.Block.Id} 도크 골리앗 기다림 (탑재 인계)";
            task.Block.State = "도크 골리앗 기다림";
            working.Add(t);
            hand.Since = SimTime;
            var job = CallGoliath(new GJob { Erect = true, Block = task.Block, Car = t, OnDropped = task.OnDropped });
            while (!job.Released) yield return null;
            HandedOverTo(hand, "도크");
            t.State = "인계 끝 · 짐칸 내림";
            yield return Deck(t, up: false, null);
            working.Remove(t);
        }
        // 인계 완료 이벤트가 와야 해제 (2026-12-15 팀 요청). 받는 쪽이 아직 안 받았으면 그 자리에서 기다림
        while (!hand.Done) { t.State = $"{task.Block.Id} 인계 기다림 ({dest})"; yield return null; }
        Metrics.Moves++;
        onTask.Remove(t);
        t.State = "대기";
        t.Busy = false;
    }

    // ── 인계 (2026-12-15 팀 요청: 실제 인계 완료 이벤트로 트랜스포터 해제) ──
    //  받침대: 짐칸이 내려가 블록이 받침대에 얹힘 / 야적장 칸 · 도크: 골리앗이 짐칸에서 들어 올림. 그 전에는 다음 일을 받지 않는다

    public class Handover
    {
        public SiteBlock Block;
        public SiteTransporter Car;
        public string To, Receiver;
        public float Since, At;     // 인계 시작(받는 쪽 앞에 섬) · 완료 시각 s
        public bool Done;
        public float Wait => At - Since;
    }

    /// <summary>인계 완료 이벤트. 트랜스포터는 이 이벤트가 온 뒤에만 해제(Busy = false)된다</summary>
    public event System.Action<Handover> HandedOver;
    public int Handovers { get; private set; }
    public float HandoverWaitSum { get; private set; }
    public Handover LastHandover { get; private set; }

    void HandedOverTo(Handover h, string receiver)
    {
        if (h.Done) return;
        h.Done = true; h.Receiver = receiver; h.At = SimTime;
        Handovers++; HandoverWaitSum += h.Wait; LastHandover = h;
        HandedOver?.Invoke(h);
        if (logOverlaps) Debug.Log($"[인계] {SimTime / 3600f:0.00}h {h.Car.Name} {h.Block.Id} → {receiver} (기다림 {h.Wait:0} s)");
    }

    IEnumerator GoHome(SiteTransporter t)
    {
        t.State = "대기 자리로";
        yield return Drive(t, SiteRoutes.Graph.Path(t.Node, t.Home));
        t.State = "대기";
        t.Busy = false;
    }

    readonly Dictionary<SiteBlock, Routine> blockMoves = new();
    const float GroundLiftSpeed = 0.4f;   // 바닥 칸에서 블록이 오르내리는 속도 m/s (시뮬레이션 시간)

    /// <summary>블록 바닥을 높이 y까지 천천히 옮긴다 (바닥 칸 놓기·들기). 같은 블록에 먼저 걸린 이동은 멈춘다</summary>
    Routine MoveBlockY(SiteBlock b, float y)
    {
        if (blockMoves.TryGetValue(b, out var old) && old != null) Stop(old);
        var c = Run(BlockY(b, y));
        blockMoves[b] = c;
        return c;
    }

    IEnumerator BlockY(SiteBlock b, float y)
    {
        while (b.Go != null && !Mathf.Approximately(b.T.position.y, y))
        {
            var p = b.T.position;
            b.T.position = new Vector3(p.x, Mathf.MoveTowards(p.y, y, GroundLiftSpeed * dt), p.z);
            yield return null;
        }
        blockMoves.Remove(b);
    }

    /// <summary>
    /// 짐칸 올리기/내리기. 올릴 때는 짐칸 윗면이 받침대 높이에 닿는 순간 블록을 짐칸에 붙이고,
    /// 내릴 때는 받침대 높이에서 블록을 떼어 받침대 위에 남긴다
    /// </summary>
    IEnumerator Deck(SiteTransporter t, bool up, SiteBlock b)
    {
        float max = SiteRoutes.DeckHigh - SiteRoutes.DeckLow;
        float target = up ? max : 0f;
        while (true)
        {
            t.SetLift(Mathf.MoveTowards(t.Lift, target, liftSpeed * dt));
            if (b != null)
            {
                if (up && t.Load == null && t.DeckTop >= SiteRoutes.StandTop)
                {
                    b.T.SetParent(t.Deck, true);
                    t.Load = b;
                }
                if (!up && t.Load == b && t.DeckTop <= SiteRoutes.StandTop)
                {
                    b.T.SetParent(rig.Dynamic, true);
                    var p = b.T.position;
                    b.T.position = new Vector3(p.x, SiteRoutes.StandTop, p.z);
                    t.Load = null;
                }
            }
            if (Mathf.Approximately(t.Lift, target)) yield break;
            yield return null;
        }
    }

    // ── 교통 (2026-12-15 고침: 트랜스포터가 서로 겹쳐 지나가던 것) ──
    //  1) 도로 노드끼리 잇는 길은 왕복 2차로: 길 가운데에서 오른쪽으로 LaneOffset만큼 비켜 달린다 (맞은편 차와 8 m 떨어짐)
    //  2) 움직이거나 제자리에서 돌면 다른 차와 겹치게 되면 기다림 (WouldHit, 차체 사각형 검사)
    //  3) 같은 방향 앞차와 거리 유지 (Blocked). 1차로(야적장 통로 · 진입로)는 길 찾기 비용 5배 → 지나가는 차는 도로로
    //  4) 서로 막고 기다리면(교차점에서 꺾다가 · 1차로에서 마주침) yieldAfter초 뒤 우선순위 낮은 차가 왔던 길로 물러나 비켜 준다
    //     우선순위: 블록 실은 차 > 빈 차(일하러 가는 중) > 대기 자리로 가는 차, 같으면 이름 순
    //     막은 차가 일하는 중(블록 싣고 내리기 등)이면 끝날 때까지 기다림
    //  5) 그래도 blockTimeout초 넘게 막히면 그냥 간다 (마지막 안전장치, TimeoutPasses로 셈)
    //  (교차점을 한 대씩 잡는 방식은 노드가 촘촘한 곳(대기 자리 14 m 간격)에서 서로 잡고 멈춰 뺌)
    public const float LaneOffset = 5f;   // 맞은편 차로와 10 m (2026-12-15: 도로 20 m로 넓혀 4 → 5. 차로 하나 10 m = 대형 블록 폭까지)
    [SerializeField] float blockTimeout = 60f, yieldAfter = 20f, backOffDist = 26f;
    public int YieldCount;
    readonly HashSet<SiteTransporter> stuck = new(), yielding = new();
    /// <summary>일부러 서 있는 차 (칸 앞 통로에서 골리앗 기다림). 이 차에 막히면 그냥 지나가지 않고 기다리거나 돌아간다</summary>
    readonly HashSet<SiteTransporter> working = new();
    public int Reroutes;
    [Tooltip("앞이 막히고 이만큼(시뮬레이션 초) 지나면 막은 차를 피하는 다른 길을 찾는다")]
    [SerializeField] float rerouteAfter = 12f;
    SiteTransporter hitBy;   // WouldHit · Blocked가 마지막으로 찾은 막는 차
    readonly Dictionary<SiteTransporter, SiteTransporter> blockedBy = new();

    /// <summary>by부터 '막는 차'를 따라가면 me로 돌아오나 (서로 막는 고리 = 교착)</summary>
    bool InCycle(SiteTransporter me, SiteTransporter by)
    {
        var c = by;
        for (int k = 0; k < 6 && c != null; k++)
        {
            if (!stuck.Contains(c) || yielding.Contains(c)) return false;
            if (!blockedBy.TryGetValue(c, out c)) return false;
            if (c == me) return true;
        }
        return false;
    }

    static int Priority(SiteTransporter t) => IsWide(t) ? 3 : t.Load != null ? 2 : t.State != null && t.State.StartsWith("대기") ? 0 : 1;

    // ── 폭 넓은 블록 혼자 통행 (2026-12-15 마스터 명세 4장 · 11장 2번) ──
    //  폭 WideBlockWidth m 넘는 블록을 실은 차는 도로 가운데로 달리고, 구간(교차점 사이)에 들어가기 전에 그 구간을 잡고(wideHold)
    //  구간이 빌 때까지 구간 앞(교차점)에서 기다린다. 다른 차는 잡힌 구간에 들어가지 않고 구간 앞에서 기다린다.
    //  이 기다림은 60초 안전장치 시간에 넣지 않는다 (명세 11장 6번). 서로 막히면 폭 넓은 차가 우선 (다른 차가 물러남)
    public const float WideBlockWidth = 10f;
    [Tooltip("폭 넓은 블록 혼자 통행: 구간 앞에서 이만큼(초) 넘게 기다리면 그냥 들어감 (교착 안전장치, WideGiveUps로 셈)")]
    [SerializeField] float wideWaitCap = 600f;
    readonly Dictionary<string, SiteTransporter> wideHold = new();       // 구간 → 잡은 폭 넓은 차
    string peStandNode;                                                  // 선행탑재 반입대 노드
    readonly HashSet<string> standSegs = new();                          // 반입대 진입로가 갈라지는 앞마당 구간 (여기 들어가기 전에 차례를 잡음)
    SiteTransporter standHolder;                                         // 지금 반입대 차례인 차
    readonly HashSet<SiteTransporter> standQueue = new();                // 반입대 차례를 기다리는 차 (대기 자리가 차 있을 때만 길에서)
    SiteTransporter pocketCar;                                           // 대기 자리(Q_PE)를 쓰는 차
    [Tooltip("반입대로 동시에 가는 차 수 (반입대 1 + 대기 자리 1). 2026-12-16 「줄서기 허용」")]
    [SerializeField] int standInboundMax = 2;
    bool standDropped;                                                   // 그 차가 블록을 내렸음 (진입로를 빠져나오면 다음 차)
    int peInboundCount;                                                  // 반입대로 가는 중인 블록 수
    public int StandWaits;
    public float StandWaitSum;
    readonly Dictionary<SiteTransporter, string> carSeg = new();          // 차 → 지금 달리는 구간
    readonly Dictionary<string, int> segCars = new();                     // 구간 → 달리는 차 수
    public int WideEntries, WideGiveUps, SegmentWaits;
    public float WideWaitSum, SegmentWaitSum;

    static bool IsWide(SiteTransporter t) => t.Load != null && WidthOf(t.Load) > WideBlockWidth;

    void LeaveSegment(SiteTransporter t)
    {
        if (!carSeg.TryGetValue(t, out var old)) return;
        carSeg.Remove(t);
        if (segCars.TryGetValue(old, out int n)) segCars[old] = Mathf.Max(0, n - 1);
        if (wideHold.TryGetValue(old, out var w) && w == t) wideHold.Remove(old);
    }

    SiteTransporter OccupantOf(string seg, SiteTransporter me)
    {
        foreach (var kv in carSeg) if (kv.Value == seg && kv.Key != me) return kv.Key;
        return null;
    }

    /// <summary>간선 (a → b)를 달리기 전: 구간이 바뀌면 옛 구간을 놓고, 새 구간 규칙대로 기다린 뒤 들어간다</summary>
    IEnumerator EnterSegment(SiteTransporter t, string a, string b, string goal)
    {
        string seg = SiteRoutes.SegmentOf(a, b);
        if (carSeg.TryGetValue(t, out var cur) && cur == seg) yield break;
        LeaveSegment(t);
        if (seg == null) yield break;
        float w = 0f;
        string st = t.State;
        // 반입대 차례 (2026-12-16 사용자 선택 「줄서기 허용」): 반입대 진입로는 막다른 1차로라 한 대씩.
        //  반입대로 가는 차는 반입대 옆 앞마당 구간에 들어가기 전에 차례를 잡고, 앞차가 블록을 내리고 진입로를 빠져나올 때까지 구간 앞에서 기다린다.
        //  기다리는 차는 골리앗 기다리는 차처럼 다룬다 (standQueue): 뒤차 · 옆차가 60초 뒤 그냥 지나가지 않고 돌아가거나 기다림.
        //  (야적장 칸에서 기다리게도 해 봤는데 칸 앞 1차로 통로를 막아 겹침이 더 많았음: 26 h에 39번 · 반입 83개)
        if (standHolder == t && standDropped && !standSegs.Contains(seg)) { standHolder = null; standDropped = false; }   // 내리고 반입대 옆 구간까지 빠져나가면 → 다음 차 차례 (옆 구간에서 놓으면 들어오는 차와 마주쳐 겹침)
        if (peStandNode != null && goal == peStandNode && t.Load != null && standSegs.Contains(seg))
        {
            float gw = 0f;
            while (standHolder != null && standHolder != t)
            { standQueue.Add(t); stuck.Add(t); blockedBy[t] = standHolder; t.State = st + " · 반입대 차례 기다림"; gw += dt; yield return null; }
            standQueue.Remove(t);
            if (gw > 0f) { StandWaits++; StandWaitSum += gw; stuck.Remove(t); blockedBy.Remove(t); t.State = st; }
            standHolder = t; standDropped = false;
        }
        if (IsWide(t))
        {
            WideEntries++;
            while (wideHold.TryGetValue(seg, out var other) && other != t && w < wideWaitCap)
            { stuck.Add(t); blockedBy[t] = other; t.State = st + " · 폭 넓은 블록 구간 비기 기다림"; w += dt; yield return null; }
            wideHold[seg] = t;
            SiteTransporter occ;
            while ((occ = OccupantOf(seg, t)) != null && w < wideWaitCap)
            { stuck.Add(t); blockedBy[t] = occ; t.State = st + " · 폭 넓은 블록 구간 비기 기다림"; w += dt; yield return null; }
            if (w >= wideWaitCap) WideGiveUps++;
            WideWaitSum += w;
        }
        else
        {
            while (wideHold.TryGetValue(seg, out var wide) && wide != t && w < wideWaitCap)
            { stuck.Add(t); blockedBy[t] = wide; t.State = st + " · 폭 넓은 블록 지나가기 기다림"; w += dt; yield return null; }
            if (w > 0f) { SegmentWaits++; SegmentWaitSum += w; }
            if (w >= wideWaitCap) WideGiveUps++;
        }
        if (w > 0f) { stuck.Remove(t); blockedBy.Remove(t); t.State = st; }
        carSeg[t] = seg;
        segCars[seg] = (segCars.TryGetValue(seg, out int n) ? n : 0) + 1;
    }
    static bool YieldsTo(SiteTransporter a, SiteTransporter b)
    {
        int pa = Priority(a), pb = Priority(b);
        return pa != pb ? pa < pb : string.CompareOrdinal(a.Name, b.Name) > 0;
    }

    /// <summary>
    /// 60초 막혔을 때 그냥 지나가기 전에 (2026-12-15): 막은 차도 기다리는 중이면 그 차에게 물러나라고 한다 (우선순위와 상관없이).
    /// 두 번까지 부탁하고(부탁마다 yieldAfter초 더 기다림), 그래도 막히면 그냥 간다
    /// </summary>
    /// <summary>
    /// 지금 물러나야 하나: 1) 다른 차가 비켜 달라고 함 2) 서로 막는 고리에서 내가 우선순위가 낮음 (yieldAfter초 뒤)
    /// 3) 60초 막혔는데 막은 차가 비켜 주는 중인데도 못 비킴 (뒤가 막힘) → 내가 물러나 자리를 만듦 (2026-12-15, 두 번까지)
    /// </summary>
    bool MustBackOff(SiteTransporter t, SiteTransporter by, float waited, ref int asked)
    {
        if (by == null) return false;
        if (yieldNow.Remove(t)) return true;
        if (waited > yieldAfter && InCycle(t, by) && YieldsTo(t, by)) return true;
        if (waited >= blockTimeout && yielding.Contains(by) && asked < 2) { asked++; SelfYields++; return true; }
        return false;
    }
    public int SelfYields;

    bool AskToYield(SiteTransporter t, SiteTransporter by, ref float waited, ref int asked)
    {
        if (by == null || asked >= 2 || !stuck.Contains(by) || yielding.Contains(by) || working.Contains(by)) return false;
        asked++;
        yieldNow.Add(by);
        waited = blockTimeout - yieldAfter;
        ForcedYields++;
        if (logOverlaps) Debug.Log($"[비켜 달라] {SimTime / 3600f:0.00}h {t.Name} → {by.Name} ({by.State})");
        return true;
    }
    readonly HashSet<SiteTransporter> yieldNow = new();
    public int ForcedYields;

    /// <summary>물러날 방향: 왔던 길 (지난 경유점 쪽)</summary>
    static Vector3 BackDir(SiteTransporter t, List<Vector3> wp, int i)
    {
        for (int k = i - 1; k >= 0; k--)
        {
            Vector3 v = wp[k] - t.Root.position; v.y = 0f;
            if (v.magnitude > 1f) return v.normalized;
        }
        var f = -t.Root.forward; f.y = 0f;
        return f.normalized;
    }

    /// <summary>막힌 상대가 지나가게 왔던 길로 backOffDist m 물러났다가, 상대가 풀리면(또는 60초) 돌아온다</summary>
    IEnumerator BackOff(SiteTransporter t, SiteTransporter other, Vector3 back)
    {
        yielding.Add(t); stuck.Remove(t); YieldCount++;
        // 물러났는데도 상대가 여전히 나 때문에 막혀 있으면 더 물러남 (2026-12-15: 26 m 한 번으로는 못 비킬 때가 있었음.
        //   1차로 통로에서는 상대가 따라 들어오므로 통로를 빠져나갈 때까지. 8번 = 약 200 m)
        for (int round = 0; round < 8; round++)
        {
            float moved = 0f;
            while (moved < backOffDist)
            {
                float step = Mathf.Min(backOffDist - moved, emptySpeed * dt);
                if (step <= 0f) { yield return null; continue; }
                Vector3 np = t.Root.position + back * step;
                if (WouldHit(t, np, t.Yaw)) break;   // 뒤도 막힘
                t.Root.position = np; moved += step;
                Metrics.Drive(t.Load != null, step);
                yield return null;
            }
            float w = 0f;
            bool more = false;
            while (w < 60f && (stuck.Contains(other) || w < 10f))
            {
                w += dt;
                if (w > 5f && moved > 1f && BlockedByMe(other, t)) { more = true; break; }   // 아직 나 때문 → 더 물러남
                yield return null;
            }
            if (!more) break;
        }
        yielding.Remove(t);
    }

    bool BlockedByMe(SiteTransporter other, SiteTransporter me) =>
        stuck.Contains(other) && blockedBy.TryGetValue(other, out var b) && b == me;

    static Vector3 RightOf(Vector3 a, Vector3 b)
    {
        var d = b - a; d.y = 0f;
        if (d.sqrMagnitude < 1e-6f) return Vector3.zero;
        d.Normalize();
        return new Vector3(d.z, 0f, -d.x);
    }

    /// <summary>경로 노드마다 실제로 갈 점: 2차로 길이면 오른쪽 차로 (꺾는 곳은 두 차로가 만나는 모서리)</summary>
    List<Vector3> Waypoints(SiteTransporter t, List<string> path)
    {
        var w = new List<Vector3> { t.Root.position };
        var G = SiteRoutes.Graph;
        for (int i = 1; i < path.Count; i++)
        {
            Vector3 p = G.World(path[i]);
            bool inRoad = SiteRoutes.IsTwoLane(path[i - 1], path[i]);
            bool outRoad = i + 1 < path.Count && SiteRoutes.IsTwoLane(path[i], path[i + 1]);
            Vector3 rIn = inRoad ? RightOf(G.World(path[i - 1]), p) : Vector3.zero;
            Vector3 rOut = outRoad ? RightOf(p, G.World(path[i + 1])) : Vector3.zero;
            Vector3 off;
            if (inRoad && outRoad)
            {
                float dd = Vector3.Dot(rIn, rOut);
                off = dd < -0.5f ? rIn : (rIn + rOut) / (1f + dd);   // 직진 = 그대로, 90° = 모서리
            }
            else off = inRoad ? rIn : rOut;
            if (IsWide(t)) off = Vector3.zero;   // 폭 10 m 넘는 블록: 도로 가운데 (마스터 명세 11장 2번)
            w.Add(p + off * LaneOffset);
        }
        return w;
    }

    /// <summary>경로를 따라 달린다: 꺾이면 제자리 회전, 반대 방향이면 후진. 앞이 막히면 기다린다</summary>
    IEnumerator Drive(SiteTransporter t, List<string> path)
    {
        if (path == null) yield break;
        var wp = Waypoints(t, path);
        int reroutes = 0;
        float waitCarry = 0f;
        int asked = 0;   // 비켜 달라고 하거나 내가 물러난 횟수 (한 번 달리는 동안)   // 돌아가는 길로 바꿔도 기다린 시간은 이어 감 (2026-12-15: 0으로 되돌려 비켜 줄 차가 못 비키고 상대가 먼저 60초를 채웠음)
        for (int i = 1; i < path.Count; i++)
        {
            // 반입대 차례가 아니면 길 밖 대기 자리(Q_PE)에 들어가 기다린 뒤 다시 나옴 (2026-12-16)
            if (path[i - 1] == SiteRoutes.PeQueueRoad && path[i] == "R_" + peStandNode && t.Load != null && path[path.Count - 1] == peStandNode
                && standHolder != null && standHolder != t && pocketCar == null)
            {
                pocketCar = t;
                yield return Drive(t, new List<string> { SiteRoutes.PeQueueRoad, SiteRoutes.PeQueueNode });
                string st0 = t.State;
                float gw = 0f;
                while (standHolder != null && standHolder != t) { t.State = st0 + " · 반입대 차례 기다림 (대기 자리)"; gw += dt; yield return null; }
                StandWaits++; StandWaitSum += gw; t.State = st0;
                standHolder = t; standDropped = false;   // 차례를 먼저 잡고 나옴 (나오는 사이 다른 차가 잡지 않게)
                yield return Drive(t, new List<string> { SiteRoutes.PeQueueNode, SiteRoutes.PeQueueRoad });
                pocketCar = null;
                wp = Waypoints(t, path);
            }
            if (aisleHolds.Count > 0)
            {
                // 앞 블록을 빼 둔 통로에는 들어가지 않고 통로 앞에서 기다림 (11장 9번, 4 · 5 · 7 · 8번 시간에 안 셈)
                string lk = LaneKeyOf(path[i]);
                if (lk != null && lk != LaneKeyOf(path[i - 1]) && aisleHolds.TryGetValue(lk, out var ah) && ah.Car != t)
                {
                    string st1 = t.State;
                    float w0 = SimTime;
                    while (aisleHolds.TryGetValue(lk, out ah) && ah.Car != t) { t.State = st1 + " · 통로 앞 기다림 (앞 블록 빼 둠)"; yield return null; }
                    t.State = st1;
                    Metrics.AisleWaitSec += SimTime - w0;
                    aisleWaitOf[t] = AisleWaitOf(t) + SimTime - w0;
                }
            }
            yield return EnterSegment(t, path[i - 1], path[i], path[path.Count - 1]);
            Vector3 target = wp[i];
            float waited = waitCarry;
            waitCarry = 0f;
            bool rerouted = false, retrace = false;
            Vector3 d = target - t.Root.position;
            d.y = 0f;
            if (d.magnitude > 0.01f)
            {
                float want = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                if (Mathf.Abs(Mathf.DeltaAngle(t.Yaw, want)) <= 135f)
                    while (Mathf.Abs(Mathf.DeltaAngle(t.Yaw, want)) > 0.3f)
                    {
                        float ny = Mathf.MoveTowardsAngle(t.Yaw, want, Mathf.Max(turnSpeed * dt, 1f));
                        if (waited < blockTimeout && WouldHit(t, t.Root.position, ny))   // 돌면 옆 차와 부딪힘 → 기다림
                        {
                            var by = hitBy;
                            stuck.Add(t); blockedBy[t] = by;
                            if (MustBackOff(t, by, waited, ref asked))
                            {
                                var before = t.Root.position;
                                yield return BackOff(t, by, BackDir(t, wp, i));
                                if ((t.Root.position - before).sqrMagnitude > 1f) { wp.Insert(i, before); path.Insert(i, path[i - 1]); retrace = true; break; }
                                waited = 0f; continue;
                            }
                            if (waited > rerouteAfter && reroutes < 3 && TryReroute(t, ref path, ref wp, i, by)) { reroutes++; rerouted = true; waitCarry = waited; break; }
                            waited += dt;
                            if (by != null && (working.Contains(by) || (standQueue.Contains(by) && t != standHolder))) waited = Mathf.Min(waited, yieldAfter);   // 골리앗 기다리는 차는 곧 떠남 → 그냥 지나가지 않음 (반입대 차례 기다리는 차도)
                            if (by != null && yielding.Contains(by)) waited = Mathf.Min(waited, blockTimeout - yieldAfter);   // 상대가 물러나는 중 → 시간 안 셈 (2026-12-15)
                            if (waited >= blockTimeout && AskToYield(t, by, ref waited, ref asked)) { yield return null; continue; }
                            if (waited >= blockTimeout) { TimeoutPasses++; if (logOverlaps) Debug.Log($"[기다림 끝, 그냥 돔] {SimTime / 3600f:0.00}h {t.Name} {t.Node} (막은 차 {by?.Name} {by?.State}) {Why(t, by)}"); }
                            yield return null; continue;
                        }
                        stuck.Remove(t);
                        t.Yaw = Mathf.MoveTowardsAngle(t.Yaw, want, turnSpeed * dt);
                        yield return null;
                    }
                if (rerouted) { i = 0; continue; }   // 새 길 처음부터 (i++ → 1)
                if (retrace) { i--; continue; }      // 물러나기 전 자리로 먼저 돌아감 (2026-12-15: 물러난 자리에서 다음 점으로 비스듬히 가로질러 대기 자리 차와 겹쳤음)
                while (true)
                {
                    Vector3 rest = target - t.Root.position;
                    rest.y = 0f;
                    float dist = rest.magnitude;
                    if (dist < 0.001f) break;
                    Vector3 dir = rest / dist;
                    float speed = t.Load != null ? loadedSpeed : emptySpeed;
                    float step = Mathf.Min(dist, speed * dt);
                    // 이번 프레임에 실제로 갈 자리로 검사 (배속이 크면 한 프레임에 10 m 넘게 감)
                    bool wait = Blocked(t, dir) || WouldHit(t, t.Root.position + dir * Mathf.Max(step, Mathf.Min(dist, 1.5f)), t.Yaw);
                    if (wait && waited < blockTimeout)
                    {
                        var by = hitBy;
                        stuck.Add(t); blockedBy[t] = by;
                        if (MustBackOff(t, by, waited, ref asked))
                        {
                            var before = t.Root.position;
                            yield return BackOff(t, by, BackDir(t, wp, i));
                            if ((t.Root.position - before).sqrMagnitude > 1f) { wp.Insert(i, before); path.Insert(i, path[i - 1]); retrace = true; break; }
                            waited = 0f; continue;
                        }
                        if (waited > rerouteAfter && reroutes < 3 && TryReroute(t, ref path, ref wp, i, by)) { reroutes++; rerouted = true; waitCarry = waited; break; }
                        waited += dt;
                        if (by != null && (working.Contains(by) || (standQueue.Contains(by) && t != standHolder))) waited = Mathf.Min(waited, yieldAfter);
                        if (by != null && yielding.Contains(by)) waited = Mathf.Min(waited, blockTimeout - yieldAfter);   // 상대가 물러나는 중 → 시간 안 셈 (긴 1차로 통로를 빠져나가는 데 60초 넘게 걸림)
                        if (waited >= blockTimeout && AskToYield(t, by, ref waited, ref asked)) { yield return null; continue; }
                        if (waited >= blockTimeout) { TimeoutPasses++; if (logOverlaps) Debug.Log($"[기다림 끝, 그냥 감] {SimTime / 3600f:0.00}h {t.Name} {t.Node} → {path[i]} (막은 차 {by?.Name} {by?.State}) {Why(t, by)}"); }
                        yield return null; continue;
                    }
                    stuck.Remove(t);
                    t.Root.position += dir * step;
                    Metrics.Drive(t.Load != null, step);
                    if (t.Load != null) t.Load.CarryM += step;
                    yield return null;
                }
                if (rerouted) { i = 0; continue; }
                if (retrace) { i--; continue; }
            }
            t.Node = path[i];
        }
        LeaveSegment(t);
        if (standHolder == t && standDropped && path[path.Count - 1] != peStandNode) { standHolder = null; standDropped = false; }   // 반입대에서 나와 목적지에 닿음 (2차로 구간 없이 끝난 길)
        stuck.Remove(t);
    }

    /// <summary>
    /// 막은 차를 돌아가는 길 (2026-12-15): 막은 차가 서 있는 노드와 지금 가려던 노드를 빼고 목적지까지 다시 찾는다.
    /// 새 길이 지금 남은 길보다 3배 + 400 m 넘게 길면 안 씀. 찾으면 path · wp를 바꾸고 마지막으로 지난 노드로 돌아가는 것부터 시작
    /// </summary>
    /// <summary>디버그: 그냥 지나가기 직전 두 차 상태 (logOverlaps일 때만)</summary>
    string Why(SiteTransporter t, SiteTransporter by)
    {
        if (by == null) return "막은 차 없음";
        string bb = blockedBy.TryGetValue(by, out var x) && x != null ? x.Name : "-";
        return $"[상대 멈춤 {stuck.Contains(by)} · 비켜 주는 중 {yielding.Contains(by)} · 상대를 막은 차 {bb} · 고리 {InCycle(t, by)} · 내가 비킴 {YieldsTo(t, by)} · 상대 골리앗 {working.Contains(by)} · 상대 일 {by.Busy} · 거리 {Vector3.Distance(t.Root.position, by.Root.position):0} m · 내 자리 {t.Root.position.x:0},{t.Root.position.z:0} 상대 {by.Root.position.x:0},{by.Root.position.z:0}]";
    }

    bool TryReroute(SiteTransporter t, ref List<string> path, ref List<Vector3> wp, int i, SiteTransporter by)
    {
        string goal = path[path.Count - 1];
        var avoid = new HashSet<string> { path[i] };
        if (by != null && by.Node != null) avoid.Add(by.Node);
        if (avoid.Contains(goal) || t.Node == null) return false;
        var G = SiteRoutes.Graph;
        var alt = G.Path(t.Node, goal, avoid);
        if (alt == null) return false;
        float left = Vector3.Distance(t.Root.position, wp[i]) + G.Length(path.GetRange(i, path.Count - i));
        if (G.Length(alt) > left * 3f + 400f) return false;
        alt.Insert(0, t.Node);   // 지금 자리 → 마지막으로 지난 노드 → 새 길
        path = alt;
        wp = Waypoints(t, path);
        stuck.Remove(t); blockedBy.Remove(t);
        Reroutes++;
        if (logOverlaps) Debug.Log($"[돌아감] {SimTime / 3600f:0.00}h {t.Name} {t.Node} → {goal} (막은 차 {by?.Name}, 뺀 노드 {string.Join(",", avoid)})");
        return true;
    }

    // ── 트랜스포터 겹침 검사 (2026-12-15): 차체(길이 22 × 폭 6.5 m) 사각형이 겹친 횟수. 지표 · 디버그용 ──
    public const float CarLength = 22f, CarWidth = 6.5f;
    public int OverlapEvents { get; private set; }
    public int TimeoutPasses { get; private set; }
    readonly HashSet<int> overlapping = new();

    static bool CarsOverlap(Transform a, Transform b, float margin = 0f) =>
        CarsOverlap(new Vector2(a.position.x, a.position.z), new Vector2(a.forward.x, a.forward.z), new Vector2(b.position.x, b.position.z), new Vector2(b.forward.x, b.forward.z), margin);

    /// <summary>두 차체 사각형(위에서 본 가운데 p, 앞 방향 f)이 겹치나 (분리축 검사)</summary>
    static bool CarsOverlap(Vector2 pa, Vector2 fa, Vector2 pb, Vector2 fb, float margin)
    {
        fa.Normalize(); fb.Normalize();
        Vector2 ra = new(fa.y, -fa.x), rb = new(fb.y, -fb.x);
        float hl = CarLength / 2f + margin, hw = CarWidth / 2f + margin;
        foreach (var ax in new[] { fa, ra, fb, rb })
        {
            float d = Mathf.Abs(Vector2.Dot(pb - pa, ax));
            float ea = hl * Mathf.Abs(Vector2.Dot(fa, ax)) + hw * Mathf.Abs(Vector2.Dot(ra, ax));
            float eb = hl * Mathf.Abs(Vector2.Dot(fb, ax)) + hw * Mathf.Abs(Vector2.Dot(rb, ax));
            if (d > ea + eb) return false;
        }
        return true;
    }

    void CheckOverlaps()
    {
        var ts = rig.Transporters;
        for (int i = 0; i < ts.Count; i++)
            for (int j = i + 1; j < ts.Count; j++)
            {
                int key = i * 16 + j;
                bool now = CarsOverlap(ts[i].Root, ts[j].Root);
                if (now && overlapping.Add(key))
                {
                    OverlapEvents++;
                    if (logOverlaps) Debug.Log($"[겹침] {SimTime / 3600f:0.00}h {ts[i].Name}({ts[i].State}, {ts[i].Node}) ↔ {ts[j].Name}({ts[j].State}, {ts[j].Node})");
                }
                else if (!now) overlapping.Remove(key);
            }
    }
    [SerializeField] bool logOverlaps = false;

    /// <summary>
    /// me가 (pos, yaw) 자세가 되면 다른 차와 새로 겹치나. 이미 겹쳐 있던 차(기다림 끝에 지나가는 중)는 빼서 빠져나올 수 있게 한다.
    /// 제자리 회전(차 길이 22 m가 쓸고 지나감)과 꺾는 곳에서 옆 차로 차와 부딪히는 것을 막는다
    /// </summary>
    bool WouldHit(SiteTransporter me, Vector3 pos, float yaw)
    {
        Vector2 p = new(pos.x, pos.z);
        float r = yaw * Mathf.Deg2Rad;
        Vector2 f = new(Mathf.Sin(r), Mathf.Cos(r));
        Vector2 p0 = new(me.Root.position.x, me.Root.position.z), f0 = new(me.Root.forward.x, me.Root.forward.z);
        foreach (var o in rig.Transporters)
        {
            if (o == me) continue;
            Vector2 po = new(o.Root.position.x, o.Root.position.z), fo = new(o.Root.forward.x, o.Root.forward.z);
            if (CarsOverlap(p, f, po, fo, 0.3f) && !CarsOverlap(p0, f0, po, fo, 0.3f)) { hitBy = o; return true; }
        }
        return false;
    }

    bool Blocked(SiteTransporter me, Vector3 dir)
    {
        foreach (var o in rig.Transporters)
        {
            if (o == me) continue;
            Vector3 v = o.Root.position - me.Root.position;
            v.y = 0f;
            float ahead = Vector3.Dot(v, dir);
            Vector3 of = o.Root.forward; of.y = 0f;
            if (Mathf.Abs(Vector3.Dot(of.normalized, dir)) < 0.7f) continue;   // 가로지르는 차는 WouldHit이 맡음 (서로 앞이라 보고 함께 멈추는 것 방지)
            if (Vector3.Dot(of.normalized, dir) < -0.7f && Vector3.Cross(dir, v).magnitude > 2f) continue;   // 맞은편 차로로 오는 차
            float side = Vector3.Cross(dir, v).magnitude;
            if (ahead > 0.5f && ahead < 26f && side < 5.5f) { hitBy = o; return true; }   // 같은 차로 앞차 (맞은편 차로는 8 m 옆)
        }
        return false;
    }

    // ───────────────────────── 화면용 ─────────────────────────

    public string Clock
    {
        get
        {
            float t = startHour * 3600f + SimTime;
            int day = Mathf.FloorToInt(t / 86400f) + 1;
            float s = t % 86400f;
            return $"{day}일차 {Mathf.FloorToInt(s / 3600f):00}:{Mathf.FloorToInt(s % 3600f / 60f):00}";
        }
    }

    public int Moving
    {
        get { int n = 0; if (rig != null) foreach (var t in rig.Transporters) if (t.Busy) n++; return n; }
    }

    /// <summary>공정 패널에 보일 실시간 상태 줄</summary>
    public List<string> StationStatus(SiteStation s)
    {
        var lines = new List<string>();
        if (asmBlock == null || s == null) return lines;
        switch (s.Role)
        {
            case SiteRole.Assembly:
            {
                int shop = SiteRoutes.Shops.FindIndex(x => x.Station == s);
                if (shop < 0) break;
                if (shop == peBuilding && peShop < 0)
                {
                    lines.Add(ShipsToPeStand ? "반입대: " + (standHolder != null ? $"{standHolder.Name} 차례" : "비어 있음") + $" · 오는 중 {peInboundCount}대 (최대 {maxOutgoing}) · 차례 기다림 {StandWaits}번 평균 {(StandWaits > 0 ? StandWaitSum / StandWaits : 0f):0} s" : "쓰지 않음");
                    if (ShipsToPeStand) lines.Add($"받은 블록 {ShippedOut}개 · 반입대에 인계되면 시뮬레이션 범위 끝 (그랜드 블록은 도크에서 바로 조립된다고 가정)");
                    break;
                }
                if (shop == peShop && peBays != null)
                {
                    foreach (var bay in peBays)
                    {
                        string parts = bay.Parts.Count == 0 ? "비어 있음" : string.Join(" + ", bay.Parts.ConvertAll(x => x.Id));
                        string st = bay.Grand != null ? $"{bay.Grand.Id} {bay.Grand.State}"
                            : bay.Parts.Count == 0 ? "" : bay.Closed ? $"블록 오는 중 ({bay.Placed}/{bay.Parts.Count})" : $"모으는 중 ({bay.Placed}개 놓음)";
                        lines.Add($"{bay.St.Name} (정반): {parts}" + (st != "" ? $" · {st}" : ""));
                    }
                    if (shop < cranes.Count) lines.Add($"천장 크레인: {cranes[shop].State}");
                    var pt = transferBlock[shop];
                    lines.Add("반입·반출대: " + (pt != null ? $"{pt.Id} {pt.State}" : peInbound ? "야적장 블록 들어오는 중" : "비어 있음"));
                    lines.Add($"선행 의장 끝 {GrandMade} · 도크로 {GrandOut} · 야적장에서 받은 블록 {ShippedOut}");
                    break;
                }
                for (int i = 0; i < asmBlock.Length; i++)
                    if (SiteRoutes.AssemblyShop[i] == shop)
                        lines.Add($"{SiteRoutes.Assembly[i].Name} ({(SiteRoutes.Assembly[i].PinJig ? "핀 지그 · 곡블록" : "정반 · 평블록")}): "
                            + (asmBlock[i] != null ? $"{asmBlock[i].Id} {asmBlock[i].State}" : "비어 있음 (다음 블록 준비)"));
                lines.Add($"조립 자리 {ShipyardSiteLayout.AssemblyPositions}개: 조립 중 {AsmInProgress} · 끝나고 칸 기다림 {AsmDoneWaiting}");
                if (shop < cranes.Count) lines.Add($"천장 크레인: {cranes[shop].State}");
                var tb = transferBlock[shop];
                lines.Add("반출대: " + (tb != null ? $"{tb.Id} {tb.State}" : transferIncoming[shop] ? "블록 들어오는 중" : "비어 있음"));
                lines.Add($"조립 시작 누계 {Made} (화면의 칸 = 조립 끝난 블록이 크레인을 기다리는 자리)");
                if (s.Fabrication)
                {
                    if (rig.Forklifts != null)
                        foreach (var f in rig.Forklifts) lines.Add($"지게차 {f.Name}: {f.State}");
                    if (forklifts != null)
                        lines.Add($"강판 {forklifts.SteelDelivered} · 부재 {forklifts.PartsDelivered} · 패널 {forklifts.PanelsDelivered}회 운반");
                }
                break;
            }
            case SiteRole.Paint:
                lines.Add($"도장 셀 {ShipyardSiteLayout.PaintCellsLogical}개 (화면 4개): 도장 중 {PaintInProgress} · 끝나고 운반 기다림 {PaintDoneWaiting} · 들어오는 중 {paintIncoming} · 블록당 작은 80 · 중간 120 · 큰 160시간 ±10 %");
                for (int i = 0; i < cellBlock.Length; i++)
                    lines.Add($"{SiteRoutes.PaintCells[i].Name}: " + (cellBlock[i] != null ? $"{cellBlock[i].Id} {cellBlock[i].State}" : cellReserved[i] ? "블록 들어오는 중" : "비어 있음"));
                if (Metrics.PaintNoSlotSec > 0f) lines.Add($"자리가 없어 셀에서 기다림 누계 {Metrics.PaintWaitDays:0.00}일 (벌점 하루당 10점)");
                lines.Add($"도장 끝 누계 {PaintedCount}");
                break;
            case SiteRole.Yard:
            {
                int zone = SiteRoutes.YardZones.IndexOf(s.Area), n = 0, used = 0;
                for (int k = 0; k < slotBlock.Count; k++)
                    if (spots[k] != null && spots[k].Zone == zone) { n++; if (slotBlock[k] != null) used++; }
                if (AreaMode) lines.Add($"면적 배치 · 이 야적장 블록 {used}개 · 배치 구역 {area.AreaOf(s.Code):N0} m² · 전체 쓴 넓이 {YardFill:P0}");
                else lines.Add($"이 야적장 {used} / {n}칸 · 전체 {YardCount} / {slotBlock.Count}칸 ({YardCount / (float)slotBlock.Count:P0})");
                lines.Add(Plan != null ? "반출은 계획 시각대로" : $"반출 기준 전체 적치율 {shipOutAbove:P0}");
                lines.Add($"실험 {RunLabel}" + (PlanSlotUsed > 0 ? $" (계획 지정 칸 {PlanSlotUsed})" : ""));
                foreach (var h in aisleHolds.Values) if (h.Lane.StartsWith(s.Code + "_")) lines.Add($"통로 {h.Lane}: 앞 블록 {h.Moved.Count}개 빼 둠 ({h.Car.Name}) → 다른 차는 통로 앞에서 기다림");
                lines.Add($"통로 · 출입구 폭 {s.YardAisleWidth:0} m → 폭 {s.YardMaxBlockWidth:0} m 이하 블록만");
                if (goliaths.TryGetValue(s.Code, out var gl))
                    lines.Add($"골리앗 800 t급: {gl.State} · 들기 {gl.Lifts}번 · 기다리는 차 {goliathJobs[gl].Count}대");
                break;
            }
            case SiteRole.Dock:
                if (ShipsToPeStand)
                {
                    lines.Add("선행탑재가 끝난 그랜드 블록이 바로 조립된다고 가정하는 곳 (도크까지 운반 · 도크 골리앗 움직임은 다루지 않음)");
                    lines.Add($"폭 10 m 넘는 블록 혼자 통행: {WideEntries}번 구간 · 평균 기다림 {(WideEntries > 0 ? WideWaitSum / WideEntries : 0f):0} s · 다른 차 기다림 {SegmentWaits}번 · 안전장치 {WideGiveUps}번");
                    lines.Add($"인계 완료 {Handovers}번 · 평균 기다림 {(Handovers > 0 ? HandoverWaitSum / Handovers : 0f):0} s (짐칸에서 떨어져야 차 해제)");
                    foreach (var t in rig.Transporters) lines.Add($"트랜스포터 {t.Name}: {t.State}");
                    break;
                }
                lines.Add(peShop >= 0 ? $"탑재 누계 {GrandOut}개" : $"탑재(반출) 누계 {ShippedOut}");
                if (goliaths.TryGetValue(DockGoliathCode, out var dgl))
                    lines.Add($"도크 골리앗: {dgl.State} · 탑재 {dgl.Lifts}번 · 기다리는 차 {goliathJobs[dgl].Count}대");
                lines.Add($"인계 완료 {Handovers}번 · 평균 기다림 {(Handovers > 0 ? HandoverWaitSum / Handovers : 0f):0} s (짐칸에서 떨어져야 차 해제)");
                foreach (var t in rig.Transporters) lines.Add($"트랜스포터 {t.Name}: {t.State}");
                break;
        }
        return lines;
    }
}
