using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Shipyard.V05;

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
public partial class ShipyardSim : MonoBehaviour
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
    [Tooltip("반출 출발 여유(초): 빈 차가 칸까지 오고 · 골리앗이 싣고 · 도크 골리앗이 들 때까지. 칸 → 도크 운반 시간에 더해 그만큼 납기보다 먼저 출발. 마스터 명세 5장 확정: 여유 2시간 = 7200 s, 모든 실험에 똑같이 (예전 2400)")]
    [SerializeField] float shipOutMargin = 7200f;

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
    // 이름 = 배치 방식(고정 칸 40개 / 야적장 면적에 자유 배치) + 자리 고르는 방법 (2026-12-16 사용자 요청: 「칸·기존」처럼 줄이지 말 것)
    public static readonly string[] ExperimentNames = { "1 고정 칸 · 기존 규칙", "2 고정 칸 · 점수 배치(개발안)", "3 자유 면적 · 모서리 우선 규칙", "4 자유 면적 · 점수 배치(개발안)" };
    public static readonly string[] ExperimentDescs =
    {
        "고정 칸 40개 + 칸 고르기 규칙 하나 (거리 · 반출일 중 한 가지 기준, 비교 기준)",
        "고정 칸 40개 + 칸마다 점수를 매겨 가장 낮은 칸 (임시 점수: 운반 거리 · 반출 시각 · 크기 등급)",
        "야적장 면적에 자유 배치 + 모서리 우선: 가까운 야적장 → 직각 → 통로에서 먼 안쪽 → 왼쪽 (비교 기준)",
        "야적장 면적에 자유 배치 + 자리마다 점수 (임시 점수: 운반 거리 · 앞 블록 막힘 · 반출 시각 · 크기 등급)",
    };
    /// <summary>실험 버튼에 마우스를 올리면 보이는 설명 (2026-12-16 사용자 요청). 점수식은 SiteYardArea.TempScoreChooser와 같게 고칠 것</summary>
    public static readonly string[] ExperimentTips =
    {
        "<b>1 고정 칸 · 기존 규칙</b>\n" +
        "야적장에 미리 정한 칸 40개(서 · 동1 · 동2 · 임시)에만\n블록을 놓습니다.\n" +
        "빈 칸 중에서 아래 「칸 고르기」 규칙 하나로 고릅니다.\n" +
        "· 가까운 칸: 도장 셀에서 길 따라 가장 가까운 빈 칸\n" +
        "· 왕복 최단: 도장 셀 → 칸 + 칸 → 반출 거리 합이\n  가장 짧은 칸\n" +
        "· 반출일 고려: 곧 나갈 블록일수록 왕복이 짧은 칸\n" +
        "앞 블록 막힘과 크기 등급은 보지 않습니다.\n개발안과 비교하는 기준입니다.",

        "<b>2 고정 칸 · 점수 배치(개발안)</b>\n" +
        "실험 1과 같은 고정 칸 40개에서,\n빈 칸마다 점수를 매겨 가장 낮은 칸을 고릅니다.\n" +
        "점수(m 환산) = 들어오는 거리 + 반출 거리 × (1.5 − u)\n" +
        "              + 크기 등급 차이 × 300 + (임시 야적장이면 100,000)\n" +
        "· u = 반출까지 남은 시간 ÷ 3일 (0 ~ 1)\n  곧 나갈 블록일수록 반출 길이 짧은 칸\n" +
        "· 크기 등급: 작은 블록 = 서, 중간 = 동1, 큰 블록 = 동2\n" +
        "· 임시는 정규 칸이 없을 때만\n" +
        "팀 알고리즘이 오면 바꿀 임시 점수입니다.\n「동2 보호」를 켜면 후보를 먼저 거릅니다.",

        "<b>3 자유 면적 · 모서리 우선 규칙</b>\n" +
        "칸 대신 야적장 면적 안에 블록 크기대로\n(사방 0.5 m 여유) 겹치지 않게 놓습니다.\n" +
        "놓을 수 있는 자리 중 이 순서로 고릅니다.\n" +
        "1) 정규 야적장 먼저 (임시는 자리가 없을 때만)\n" +
        "2) 왕복 거리가 짧은 야적장\n" +
        "3) 통로와 직각인 방향 먼저 (안 되면 90° 돌림)\n" +
        "4) 통로에서 가장 먼 안쪽\n" +
        "5) 왼쪽\n" +
        "반출 시각과 앞 블록 막힘은 보지 않습니다.\n개발안과 비교하는 기준입니다.",

        "<b>4 자유 면적 · 점수 배치(개발안)</b>\n" +
        "실험 3처럼 면적에 자유 배치하고,\n놓을 수 있는 자리마다 점수를 매겨 가장 낮은 자리를 고릅니다.\n" +
        "점수(m 환산) = 들어오는 거리 + 반출 거리 × (1.5 − u)\n" +
        "              + 넣을 때 빼야 할 앞 블록 × 400\n" +
        "              + 막게 되는 안쪽 블록 × 600 (그 블록 반출이 더 이름)\n" +
        "                 또는 × 60 (그 블록 반출이 더 늦음)\n" +
        "              + 크기 등급 차이 × 300 + (임시면 100,000)\n" +
        "              − (u − 0.5) × 안쪽 깊이 × 4\n" +
        "· u = 반출까지 남은 시간 ÷ 3일 (0 ~ 1)\n  오래 둘 블록은 안쪽, 곧 나갈 블록은 통로 쪽\n" +
        "팀 알고리즘이 오면 바꿀 임시 점수입니다.\n「동2 보호」를 켜면 후보를 먼저 거릅니다.",
    };
    public static Experiment SelectedExperiment = Experiment.SlotRules;
    public Experiment Exp { get; private set; }
    public bool AreaMode => Exp == Experiment.AreaSimple || Exp == Experiment.AreaOurs;
    /// <summary>「우리 알고리즘」 자리. TODO(팀 확정): 팀 알고리즘이 오면 IYardSpotChooser를 구현해 여기에 넣는다</summary>
    public static IYardSpotChooser OurChooser = new TempScoreChooser();
    static readonly IYardSpotChooser simpleChooser = new CornerFirstChooser();
    public string RunLabel => Exp == Experiment.SlotRules ? $"{ExperimentNames[0]}({RuleNames[(int)Rule]})" : ExperimentNames[(int)Exp];
    public SitePlanDto Plan { get; private set; }
    public int PlanStarted, PlanTotal, PlanSlotUsed;

    // ── 중간 시점에서 시작 (2026-12-16 사용자 요청, 방법 C) ──
    /// <summary>
    /// 일정의 몇 %(마지막 반출 시각 기준) 시점에서 시작할지. 0 = 처음부터. static이라 다시 시작해도 남는다.
    /// 그 시점에 일정상 도장이 끝나고 반출 전인 블록(조립 시작 + 조립 시간 + 도장 시간 ≤ 시작 시각 < 반출 시각)을 도장 끝 순서대로
    /// 지금 실험의 자리 고르기 규칙으로 바로 놓는다. 이미 반출된 블록은 건너뛰고, 조립 중인 블록은 진행률을 채워 조립장에서 이어 감.
    /// 도장 중이던 블록은 도장을 처음부터 다시 한다. 대기 · 운반 시간은 보지 않으므로 같은 시점의 실제 시뮬레이션 결과와는 다르다 (시연용)
    /// </summary>
    public static float StartPercent;
    public static readonly float[] StartPercents = { 0f, 25f, 50f, 75f };
    /// <summary>시작 일차를 직접 고른 값 (2026-12-21 사용자 요청: 드래그바). 0 = StartPercent 버튼을 씀, 1 = 처음부터, n = n일차 08:00</summary>
    public static int StartDay;
    /// <summary>시작 시점 설명 (HUD · 로그): 「25%」 또는 「210일차」</summary>
    public static string StartLabel => StartDay > 0 ? $"{StartDay}일차" : $"{StartPercent:0}%";
    /// <summary>일정 마지막 날 (마지막 반출 시각이 든 날, 1일차부터)</summary>
    public int PlanLastDay
    {
        get
        {
            float last = 0f;
            foreach (var pb in planNew) last = Mathf.Max(last, pb.ship_out_min);
            return Mathf.Max(1, Mathf.FloorToInt(last * 60f / 86400f) + 1);
        }
    }
    /// <summary>n일차의 날짜 (일정 시작일 기준). 시작일을 모르면 빈 문자열</summary>
    public string DateOfDay(int day)
    {
        if (Plan == null || !System.DateTime.TryParse(Plan.start_date, out var d0)) return "";
        return d0.AddDays(day - 1).ToString("yyyy-MM-dd");
    }
    /// <summary>시작할 때 채운 결과: 야적장에 놓음 · 반출 끝(건너뜀) · 자리가 없어 못 놓음(건너뜀) · 조립 진행 채움</summary>
    public int WarmYard, WarmShipped, WarmOverflow, WarmAsm;
    public float WarmStartSec { get; private set; }
    public int PlanDoneAtStart => WarmYard + WarmShipped + WarmOverflow;
    readonly Dictionary<SitePlanBlockDto, float> warmAsm = new();
    public SiteMetrics Metrics { get; private set; }
    public bool Ready { get; private set; }
    readonly List<SitePlanBlockDto> planNew = new();
    readonly Dictionary<(string, string), float> distCache = new();

    /// <summary>화면 속도: 1초에 시뮬레이션 몇 초가 흐르는지 (0 = 멈춤)</summary>
    public float Speed = 5f;
    /// <summary>시뮬레이션 시각(초). 속에서는 double로 셈 (Round3: float에 1/60초씩 더하면 약 100만 초부터 시각이 멈췄음).
    /// 밖으로는 float로 보여 줌 (100만 초 근처에서 0.125초 단위, 사건 기록에는 충분)</summary>
    public float SimTime => (float)clock;
    public double SimTimeD => clock;
    double clock;
    public int Made, PaintedCount, ShippedOut;
    /// <summary>비·눈 오는 날은 야외 작업 정지 (2026-12-13, v1.2에서 바뀜): 시계·납기는 흐르고, 트랜스포터·골리앗은 그 자리에서 멈춘다. 공장 안 조립·의장·도장·천장 크레인·지게차는 계속</summary>
    public bool WorkStop => Batch ? BatchStopNow : weather != null && SiteWeather.StopsWork(weather.Current);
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
        public float Queued = float.NaN;   // 처음 배차를 기다리기 시작한 시각 (기록용)
        public string NoCarWhy;            // 마지막으로 배차가 안 된 까닭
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
        TryBeginBatch();   // 팀 v0.5 일괄 실행 (독립 Player + -yardRun일 때만)
        Rule = SelectedRule;
        Exp = SelectedExperiment;
        if (BatchMethod != null) { Exp = BatchMethod.StartsWith("area_") ? Experiment.AreaSimple : Experiment.SlotRules; Rule = SlotRule.Nearest; }
        if (keepSpeed >= 0f) Speed = keepSpeed;
        if (Batch)
        {
            try { Plan = LoadCsvPlan(YardBatchV05.Current.input); }
            catch (System.Exception e) { Debug.LogError("[v05] 일정 CSV 읽기 실패: " + e.Message); YardBatchV05.Complete(0, 0); return; }
            shipOutMargin = YardBatchV05.Current.margin_s;
        }
        else Plan = string.IsNullOrEmpty(planFile) ? null : await SitePlan.Load(planFile);
        if (this == null) return;   // 읽는 동안 장면이 바뀜

        rig = builder.Rig;
        Metrics = new SiteMetrics(rig.Transporters.Count);
        cranes = rig.Cranes;
        foreach (var c in cranes) { c.Load = null; c.State = "대기"; }
        int ns = SiteRoutes.Shops.Count;
        transferBlock = new SiteBlock[ns]; transferIncoming = new bool[ns]; transferTaken = new bool[ns];
        foreach (var t in rig.Transporters) t.Reset();
        Seed = SeedOverride >= 0 ? SeedOverride : keepSeed >= 0 ? keepSeed : randomSeed ? new System.Random().Next(1, 1000000) : seed;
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
        if (Batch)   // 팀 v0.5: 초기 야적장은 비움 (구워 둔 장면 블록을 지움)
        {
            foreach (var i0 in infos) Destroy(i0.gameObject);
            infos = new SiteBlockInfo[0];
        }
        else if (infos.Length == 0)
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
        WarmStart();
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
        BeginLog();
        if (Batch) { BatchOpen(); Speed = 1e7f; }   // 계산이 되는 만큼 빨리 (한 프레임 0.25초까지, 고정 걸음이라 결과는 같음)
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
        keepSpeed = RestartSpeed > 0f ? RestartSpeed : Speed;
        keepSeed = Seed;
        if (Ready && EndReason == "") { EndReason = "restart"; FlushLog("restart"); }
        Ready = false;   // 장면이 바뀔 때까지 이 프레임의 남은 걸음을 돌리지 않음 (2026-12-16: 이어 돌린 실행이 옛 장면 걸음에 멈춤 조건을 뺏겼음)
#if UNITY_EDITOR
        // 에디터 Play에서는 장면이 빌드 목록에 없어도 되게 경로로 불러온다
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(gameObject.scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        SceneManager.LoadScene(gameObject.scene.buildIndex);
#endif
    }

    /// <summary>모양 번호 → Blender 모델: 1 ~ 30 = RB01_…, 101 ~ 114 = 옛 블록 Blk_01_…</summary>
    GameObject boxModel;
    /// <summary>
    /// 직육면체 블록 틀 (마스터 명세 6 · 8장: 모든 블록이 밑면이 평평한 직육면체): 1 × 1 × 1 m 상자 하나, 도장 재질(이름에 Paint)은 RB 모델의 것을 빌려 씀 → SetPaint가 강재색 → 도장색으로 칠함.
    /// SiteBlock.Create가 L × 높이 × B로 늘림. 꺼 둔 채로 두고 복제할 때 켬
    /// </summary>
    GameObject BoxModel()
    {
        if (boxModel != null) return boxModel;
        boxModel = GameObject.CreatePrimitive(PrimitiveType.Cube);
        boxModel.name = "BlockBox";
        Destroy(boxModel.GetComponent<Collider>());
        boxModel.SetActive(false);
        boxModel.transform.SetParent(transform, false);
        Material paint = null;
        if (blockModels != null)
            foreach (var m in blockModels)
            {
                if (m == null || paint != null) continue;
                foreach (var r in m.GetComponentsInChildren<Renderer>(true))
                    foreach (var mat in r.sharedMaterials)
                        if (paint == null && mat != null && mat.name.Contains("Paint")) paint = mat;
            }
        var mr = boxModel.GetComponent<MeshRenderer>();
        if (paint != null) mr.sharedMaterial = new Material(paint) { name = "Block_Paint" };
        else
        {
            var mat = new Material(mr.sharedMaterial) { name = "Block_Paint" };
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.62f, 0.28f, 0.22f));
            mr.sharedMaterial = mat;
        }
        return boxModel;
    }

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
        foreach (var sh in BlockCatalog.VisualShapes) shapes.Add(sh.Id);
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
        var b = SiteBlock.Create(rig.Dynamic, id, p.Shape.Id == 0 ? BoxModel() : ModelOf(p.Shape.Id) ?? BoxModel(), p);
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
        LogNewBlock(b);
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
        if (Batch) { YardBatchV05.Pulse(); if (YardBatchV05.Finished) return; }
        if (!Ready) return;
        if (Metrics == null) { Tick(0f); return; }
        float fs = StepS;
        if (fs > 0f)
        {
            // 고정 간격 (2026-12-16 Round2): 걸음 크기가 늘 같아 배속 · 프레임 시간과 상관없이 같은 결과. 한 프레임 0.25초까지만 계산하고 남은 시간은 버림
            if (Speed <= 0f) { bank = 0f; return; }
            bank += Time.deltaTime * Speed;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (bank >= fs && Ready && Speed > 0f && sw.ElapsedMilliseconds < 250)
            {
                Tick(fs); bank -= fs;
                if (Batch) { YardBatchV05.Pulse(); if (YardBatchV05.Finished) return; }
                if (StepS != fs) { bank = 0f; break; }   // 걸음 · 배속이 바뀜 (SwitchStepAt): 이 프레임에 모인 시간을 옛 걸음으로 쓰지 않음
            }
            if (bank > fs * 4f) bank = fs * 4f;
            return;
        }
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
        long p0 = Prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        if (weather == null) weather = GetComponent<SiteWeather>();
        clock += step;
        if (weather != null) weather.SyncDay();
        // v1.2 (2026-12-15 지시문 · v1.2 그림): 비 오는 날 조립 · 의장 · 도장은 계속 → 공장 안은 dtIn, 야외 장비만 dt = 0으로 멈춤.
        //   TODO(팀 확정): 눈도 비와 같게 봄, 야외(트랜스포터 · 골리앗 · 드론)는 멈춘다고 가정
        dt = WorkStop ? 0f : step;
        dtIn = step;
        if (WorkStop) WorkStopTime += step;
        for (int i = 0; i < rig.Transporters.Count; i++)
            if (onTask.Contains(rig.Transporters[i])) Metrics.TaskTime[i] += dt;
        Metrics.Sample(SimTime, AreaMode ? YardFill : YardCount / (float)Mathf.Max(1, slotBlock.Count));
        ProfMark(0, ref p0);
        Assembly();
        foreach (var j in rig.Jigs) if (j.Cell < asmBlock.Length) j.Step(asmBlock[j.Cell], bottomProfiles, dtIn);
        ProfMark(1, ref p0);
        Painting();
        PreErection();
        ProfMark(2, ref p0);
        MakeTasks();
        AssignTasks();
        ProfMark(3, ref p0);
        CheckOverlaps();
        ProfMark(4, ref p0);
        for (int i = 0, n = routines.Count; i < n; i++) if (!routines[i].Dead) Advance(routines[i]);
        routines.RemoveAll(r => r.Dead);
        ProfMark(5, ref p0);
        WatchProgress();
        JamWatch();
        LogTick();
        ProfMark(6, ref p0);
    }

    // ── 실행 시간 측정 (2026-12-22 팀 검증 요청 4절): 일괄 실행에서만 구간별 누적 시간 · 호출 수. 동작은 바꾸지 않음 ──
    public static readonly string[] ProfNames = { "time_weather_sample", "assembly_jigs", "painting_pre_erection", "make_assign_tasks", "check_overlaps", "vehicle_routines", "watch_logtick", "would_hit", "hits_parked" };
    public readonly long[] ProfTicks = new long[9];
    public readonly long[] ProfCalls = new long[9];
    static bool Prof => Batch;
    void ProfMark(int k, ref long t0)
    {
        if (!Prof) return;
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        ProfTicks[k] += t1 - t0; ProfCalls[k]++; t0 = t1;
    }


    // ───────────── 실행 기록 CSV (2026-12-16 팀 답변 「Unity_F1_v2」 3절) ─────────────
    //  runs · blocks · fleet · events · layout · zones_unity (SiteRunLog). 시각 = 시뮬레이션 경과 초 (2023-01-01 08:00 = 0)

    [Tooltip("실행 기록 CSV를 저장소 exports/runs/<run_id>/에 쓴다 (에디터 · 데스크톱만, WebGL은 안 씀)")]
    [SerializeField] bool writeRunLog = true;
    [Tooltip("차체(22 × 6.5 m)에 더해 실린 블록 외곽까지 충돌 검사 (팀 답 4 · 5절). 끄면 예전처럼 차체만")]
    [SerializeField] bool loadAwareCollision = true;
    public SiteRunLog Log { get; private set; }

    // ── 2차 요청 (2026-12-16 Unity_Round2): 검증 모드 · 고정 시간 간격 · 동2 보호 ──
    [Tooltip("검증 모드: 강제 통과(60초) · 폭 넓은 블록 구간 강제 진입(600초)을 하지 않고, 골리앗 기다리는 차 · 물러나는 차 · 반입대 차례 차에 막힌 시간은 세지 않음 (명세 11장 6번). 풀리지 않으면 교착으로 기록하고 멈춤")]
    [SerializeField] bool verifyMode = false;
    [Tooltip("검증 모드에서 이만큼(초) 넘게 막히면 미해결 교착으로 보고 실행을 멈춤")]
    [SerializeField] float deadlockSec = 1800f;
    [Tooltip("시뮬레이션 한 걸음을 이 값(초)으로 고정 (0 = 예전처럼 프레임 시간 × 배속을 5초 이하로 나눔). 고정하면 배속과 상관없이 같은 시드 = 같은 결과")]
    [SerializeField] float fixedStep = 0f;
    [Tooltip("동2 보호 (Round2 2절 6번, 개발안 = 실험 2 · 4만): 폭 14 m 이하 블록은 서 · 동1에 자리가 있으면 동2를 후보에서 뺌. 임시는 정규 자리가 하나도 없을 때만")]
    [SerializeField] bool e2Protect = false;
    [Tooltip("검증 시험: 차체 · 실린 블록이 적치장에 놓인 블록과 겹칠 자세면 그 전에 멈추고 돌아갈 길을 찾음 (Round2 2번). 끄면 기록만")]
    [SerializeField] bool staticStop = false;
    [Tooltip("Round3 개선 (2026-12-16): 통로·진입로의 빈 차 바로 비키기, 대피 자리에서 서 있는 차 빼기, 진입로 앞 회전, 도로 가운데 회전. 끄면 Round2와 같음")]
    [SerializeField] bool round3Fixes = false;
    [Tooltip("v0.5 교착 수정 (2026-12-21 팀 요청): 혼자 통행 구간의 끝 노드에서 기다리는 차도 구간을 쓰는 차로 보고, 폭 넓은 블록 차를 막고 기다리는 차는 뒤로 물러남. 끄면 v0.5 42회와 같음")]
    [SerializeField] bool segmentYieldFix = false;
    public static int SegFixOverride = -1;
    [Tooltip("2026-12-22 팀 검증 요청: 재배치 때 앞 블록을 빼 둘 자리가 서 있는 차와 그 차가 지나갈 통로 줄을 막으면 다른 후보를 찾음 (Round3 AsideClear를 따로 켬 · 놓인 블록과도 안 겹치게). 끄면 지금과 같음")]
    [SerializeField] bool asideClearFix = false;
    [Tooltip("2026-12-22 팀 검증 요청: 물러날 때(후진) 차체 · 실린 블록이 놓인 블록과 높이까지 겹칠 자세면 그 전에 멈추고 기존 양보 절차로 넘김. 끄면 지금과 같음")]
    [SerializeField] bool backoffBlockCheck = false;
    [Tooltip("2026-12-22 v0.6 검토 요청: 제자리 회전 · 주행 전에 차체 · 실린 블록이 놓인 블록과 새로 겹칠지 미리 봄(회전 범위 · 주행 경로). 겹치면 반대쪽으로 돌기 · 차 방향 뒤집기 · 기다림 · 다른 길. 뒤로 갈 때도 차 축을 길 방향에 맞춤(비스듬한 후진 없앰). 물러난 자리에서 되돌아갈 때는 돌지 않고 왔던 그대로. 끄면 지금과 같음")]
    [SerializeField] bool staticGuard = false;
    public static int AsideFixOverride = -1, BackCheckOverride = -1, StaticGuardOverride = -1;
    public bool AsideFix => AsideFixOverride >= 0 ? AsideFixOverride == 1 : asideClearFix;
    public bool BackCheck => BackCheckOverride >= 0 ? BackCheckOverride == 1 : backoffBlockCheck;
    public bool StaticGuard => StaticGuardOverride >= 0 ? StaticGuardOverride == 1 : staticGuard;
    public int AsideShifts, AsideKept, BackBlockStops, GuardStops, GuardTurnAlts, GuardNoTurn, GuardSkews;
    public float GuardWaitSec;
    /// <summary>MCP · 스크립트에서 바꾸는 값 (−1 = 장면 설정). 도메인 다시 읽기를 끈 Play에서는 Play를 다시 해도 남음</summary>
    public static int FixesOverride = -1;
    public static int VerifyOverride = -1, E2ProtectOverride = -1, StaticStopOverride = -1, SeedOverride = -1;
    public static float FixedStepOverride = -1f;
    /// <summary>이 시각(초)에 고정 시간 간격을 SwitchStepTo로 바꿈 (배속별 표본: 같은 앞부분에서 나눠 비교)</summary>
    public static float SwitchStepAt = -1f, SwitchStepTo = -1f;
    /// <summary>SwitchStepAt 때 배속도 바꿈 (실시간 1배 확인: 앞부분은 빨리, 볼 구간은 1/60초 걸음 · 1배)</summary>
    public static float SwitchSpeedTo = -1f;
    /// <summary>Restart 때 쓸 배속 (0 = 지금 배속)</summary>
    public static float RestartSpeed;
    /// <summary>StopAtDays로 멈추거나 교착으로 멈춘 뒤 부를 일 (다음 실행 준비). 하나씩 꺼냄</summary>
    public static readonly Queue<System.Action<ShipyardSim>> AfterStop = new();
    public bool Verify => VerifyOverride >= 0 ? VerifyOverride == 1 : verifyMode;
    public bool E2Protect => (E2ProtectOverride >= 0 ? E2ProtectOverride == 1 : e2Protect) && (Exp == Experiment.AreaOurs || Exp == Experiment.SlotOurs);
    public bool Fixes => FixesOverride >= 0 ? FixesOverride == 1 : round3Fixes;
    public bool SegFix => SegFixOverride >= 0 ? SegFixOverride == 1 : segmentYieldFix;
    bool StaticStop => StaticStopOverride >= 0 ? StaticStopOverride == 1 : staticStop;
    public float StepS => FixedStepOverride >= 0f ? FixedStepOverride : fixedStep;
    public string EndReason { get; private set; } = "";
    public int DeadlockCount { get; private set; }
    public int HeldPasses { get; private set; }
    string stopRequest;
    float bank;
    readonly HashSet<SiteTransporter> holdLogged = new();
    /// <summary>검증용 (MCP · 스크립트): 0보다 크면 경과 일수가 이 값이 될 때 기록을 쓰고 멈춘다 (Speed = 0). 한 번 쓰면 0</summary>
    public static float StopAtDays;
    float nextFlush, maxSpeedSeen;
    bool wasStopped;
    YardArea layoutArea;   // 칸 배치에서도 구역 번호 · 지역 좌표(u, v)를 쓰기 위한 배치도
    readonly Dictionary<SiteTransporter, Vector2> carM = new();   // 차마다 주행 거리 m (x 빈 차, y 적재)
    readonly HashSet<SiteBlock> waitLogged = new();

    string ModeTag => BatchMethod != null ? BatchMethod : AreaMode ? (Exp == Experiment.AreaOurs ? "area_temp_score" : "area_corner_first")
        : Exp == Experiment.SlotOurs ? "slot_temp_score"
        : Rule == SlotRule.Nearest ? "slot_nearest" : Rule == SlotRule.RoundTrip ? "slot_round_trip" : "slot_due_aware";

    /// <summary>검증 · 비교 실행: 시작할 때 날씨를 실측 달력으로 되돌림 (손으로 바꾼 날씨가 다음 실행에 남지 않게, 2026-12-16)</summary>
    public static bool ForceWeatherCalendar = true;

    void BeginLog()
    {
        if (weather == null) weather = GetComponent<SiteWeather>();
        if (weather != null)
        {
            if (ForceWeatherCalendar && !weather.Calendar) weather.SetCalendar();
            weather.ManualSet += k => Log?.Event(SimTime, "weather_manual", reason: $"user set {SiteWeather.Names[(int)k]} (calendar off)");
        }
        Log = null;
        layoutArea = area ?? YardArea.Build();
        if (!writeRunLog || !SiteRunLog.CanWrite) return;
        string id = $"U_{System.DateTime.Now:yyyyMMdd_HHmmss}_{ModeTag}";
        string wx = weather == null ? "none" : weather.Calendar ? "geoje_record" : "random";
        maxSpeedSeen = Speed;
        Log = new SiteRunLog(id, new[]
        {
            id, SiteRunLog.Build(), Seed.ToString(), planFile, SiteRunLog.Algorithm, ModeTag, wx, SiteRunLog.F(Speed), SiteRunLog.F(shipOutMargin), "true",
            RunLabel, (loadAwareCollision ? "car+load,margin0.3,swept" : "car_only,margin0.3") + (StaticStop ? ",static_stop" : "") + (Fixes ? ",fixes:aisle_clear|aside_clear|pre_turn|center_turn" : "") + (SegFix ? ",seg_fix:end_node|wait_backoff|backoff_swap" : "") + (AsideFix ? ",aside_fix" : "") + (BackCheck ? ",backoff_block_check" : "") + (StaticGuard ? ",static_guard" : "") + (JamClear ? ",jam_clear" : ""), Plan != null ? Plan.start_date : "",
            SiteRunLog.Dirty(), Verify ? "on" : "off",
            E2Protect ? "on (filter; score mismatch_cost=300 kept)" : Exp == Experiment.AreaOurs || Exp == Experiment.SlotOurs ? "off (score mismatch_cost=300)" : "n/a (baseline rule)",
            StepS > 0f ? SiteRunLog.F(StepS) : "variable<=5", Verify ? "goliath|yielding|stand_queue paused; segment & aisle waits separate" : "capped (legacy)",
        });
        Log.Run[9] = Verify ? "false" : "true";
        if (Plan != null)
            foreach (var pb in Plan.blocks)
            {
                var r = Log.B(pb.block_id);
                r.Due = pb.ship_out_min * 60f; r.Phase = pb.load_phase ?? "";
                r.SizeCode = pb.length_m > 0f ? BlockCatalog.SizeType.Of(pb.length_m, pb.breadth_m).Code : pb.size_code ?? "";
            }
        Log.WriteLayout(layoutArea, SiteRoutes.PaintCells[0].Node, OutboundNode);
        if (WarmStartSec > 0f)
            Log.Event(SimTime, "warm_start", reason: $"start {(StartDay > 0 ? "day" + StartDay : StartPercent.ToString("0") + "%")} (day {WarmStartSec / 86400f + 1f:0}) filled from schedule: yard {WarmYard}, shipped skipped {WarmShipped}, no spot skipped {WarmOverflow}, assembly progress {WarmAsm}");
        nextFlush = 0f;
        Debug.Log($"ShipyardSim: 실행 기록 → {Log.Folder}");
    }

    void LogTick()
    {
        if (Speed > maxSpeedSeen) maxSpeedSeen = Speed;
        bool stop = WorkStop;
        if (stop != wasStopped) { Log?.Event(SimTime, stop ? "weather_stop" : "weather_resume", reason: weather != null ? SiteWeather.Names[(int)weather.Current] : ""); wasStopped = stop; }
        if (Log != null && SimTime >= nextFlush) { nextFlush = SimTime + (Batch ? 30f * 86400f : 21600f); FlushLog(""); }
        BatchTick();
        if (SwitchStepAt >= 0f && SimTime >= SwitchStepAt)
        {
            Log?.Event(SimTime, "step_switch", reason: $"{StepS} -> {SwitchStepTo}");
            FixedStepOverride = SwitchStepTo; SwitchStepAt = -1f;
            if (SwitchSpeedTo > 0f) { Speed = SwitchSpeedTo; SwitchSpeedTo = -1f; Log?.Event(SimTime, "speed_switch", reason: $"speed {Speed}"); }
        }
        if (stopRequest != null)
        {
            EndReason = stopRequest; stopRequest = null;
            FlushLog(EndReason);
            Speed = 0f;
            Debug.Log($"ShipyardSim: {SimTime:0}초 ({SimTime / 86400f:0.00}일)에 멈춤: {EndReason}, 기록 {Log?.Folder}");
            NextQueued();
            return;
        }
        if (StopAtDays > 0f && SimTime >= StopAtDays * 86400f - 1e-3f)
        {
            StopAtDays = 0f;
            EndReason = "stop_at";
            FlushLog("stop_at");
            Speed = 0f;
            Debug.Log($"ShipyardSim: {SimTime / 86400f:0.00}일에 멈춤 (StopAtDays), 기록 {Log?.Folder}");
            NextQueued();
        }
    }

    public void FlushLog(string note)
    {
        if (Log == null) return;
        Log.Run[7] = SiteRunLog.F(maxSpeedSeen);
        Log.Flush(SimTime, note);
    }

    void OnDestroy() { if (Ready && EndReason == "") FlushLog("end"); }

    void NextQueued()
    {
        if (AfterStop.Count == 0) return;
        var a = AfterStop.Dequeue();
        a(this);
    }

    /// <summary>검증 모드: 60초가 넘어도 지나가지 않음. 처음 한 번 기록, deadlockSec 넘으면 미해결 교착으로 멈춤</summary>
    void HoldInsteadOfPass(SiteTransporter t, SiteTransporter by, float waited, string where)
    {
        if (holdLogged.Add(t)) { HeldPasses++; LogEv("forced_pass_held", t, by, where + " " + Why(t, by)); }
        if (waited >= deadlockSec) Deadlock(t, by, where, waited);
    }

    void Deadlock(SiteTransporter t, SiteTransporter by, string where, float waited)
    {
        if (stopRequest != null || EndReason != "") return;
        DeadlockCount++;
        LogEv("deadlock_unresolved", t, by, $"{where} waited {waited:0} s · {t.State} · {Why(t, by)}");
        if (Batch)   // 팀 v0.5: 교착 확정 → 상태를 한 번 남기고 이 실행 끝 (재시도 · 강제 통과 · 재시작 없음)
        {
            foreach (var o in rig.Transporters)
                Log?.Event(SimTime, "deadlock_state", o.Load != null ? o.Load.Id : "", TruckNo(o), "", "", "", o.Root.position.x, o.Root.position.z, o.Yaw,
                    $"{o.State} · node {o.Node} · stuck {stuck.Contains(o)} · yielding {yielding.Contains(o)} · working {working.Contains(o)}");
            BatchDeadlock(t, by, where, waited);
            return;
        }
        if (rig != null)
            foreach (var o in rig.Transporters)
                Log?.Event(SimTime, "deadlock_state", o.Load != null ? o.Load.Id : "", TruckNo(o), stuck.Contains(o) && blockedBy.TryGetValue(o, out var bb) && bb != null ? "truck" + TruckNo(bb) : "",
                    "", "", o.Root.position.x, o.Root.position.z, o.Yaw, $"{o.State} · node {o.Node} · stuck {stuck.Contains(o)} · yielding {yielding.Contains(o)} · working {working.Contains(o)}");
#if UNITY_EDITOR
        if (Log != null && Log.Folder != null)
        {
            System.IO.Directory.CreateDirectory(Log.Folder);
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(Log.Folder, $"deadlock_{SimTime:0}.png"));
        }
#endif
        stopRequest = "deadlock";
    }

    /// <summary>
    /// 막힌 시간 더하기. 예전(검증 모드 끔): 골리앗 차 · 반입대 차례 차에 막히면 yieldAfter로, 물러나는 차에 막히면 blockTimeout − yieldAfter로 깎음.
    /// 검증 모드: 그런 차에 막힌 동안은 시간을 아예 세지 않음 (명세 11장 6번)
    /// </summary>
    float NextWait(SiteTransporter t, SiteTransporter by, float waited)
    {
        bool goliath = by != null && (working.Contains(by) || (standQueue.Contains(by) && t != standHolder));
        bool back = by != null && yielding.Contains(by);
        if (Verify) return goliath || back ? waited : waited + dt;
        waited += dt;
        if (goliath) waited = Mathf.Min(waited, yieldAfter);
        if (back) waited = Mathf.Min(waited, blockTimeout - yieldAfter);
        return waited;
    }

    SiteRunLog.BlockRec LogB(SiteBlock b) => Log != null && b != null ? Log.B(b.Id) : null;
    string TruckNo(SiteTransporter t) => t == null || rig == null ? "" : (rig.Transporters.IndexOf(t) + 1).ToString();

    void LogEv(string ev, SiteTransporter t, SiteTransporter other, string reason = "")
    {
        if (Log == null) return;
        Log.Event(SimTime, ev, t != null && t.Load != null ? t.Load.Id : "", TruckNo(t), other != null ? "truck" + TruckNo(other) : "", "", "",
            t != null ? t.Root.position.x : float.NaN, t != null ? t.Root.position.z : float.NaN, t != null ? t.Yaw : float.NaN, reason);
    }

    void AddCarM(SiteTransporter t, float step)
    {
        carM.TryGetValue(t, out var m);
        if (t.Load != null) m.y += step; else m.x += step;
        carM[t] = m;
    }
    Vector2 CarM(SiteTransporter t) => carM.TryGetValue(t, out var m) ? m : Vector2.zero;

    static string LegOf(Task task) =>
        task.From != null && task.From.OnGround ? "OUT" : task.To != null && task.To.OnGround ? "IN" : "ASM";

    // SegFix 진행 감시 (2026-12-22): 일하는 차가 있는데 운반이 12시간(야외 작업 시간) 동안 하나도 안 끝나면 교착으로 보고 건너뜀.
    //   서로 비켜 주기만 주고받는 경우(livelock)는 기다린 시간이 계속 0으로 돌아가 1800 s 교착 판정에 안 걸림. 정상 완료 실험에서 가장 긴 공백 0.8 h
    float noProgress;
    const float noProgressSec = 12f * 3600f;
    void WatchProgress()
    {
        if (!SegFix || !Batch || !Verify) return;
        if (onTask.Count == 0) { noProgress = 0f; return; }
        noProgress += dt;
        if (noProgress < noProgressSec) return;
        SiteTransporter t = null;
        foreach (var o in stuck) { t = o; break; }
        if (t == null) foreach (var o in onTask) { t = o; break; }
        blockedBy.TryGetValue(t, out var by);
        noProgress = 0f;
        Deadlock(t, by, "no_progress (livelock)", noProgressSec);
    }

    void LogFleet(SiteTransporter t, Task task, string leg, float start, float loaded, float finish, Vector2 m0, float aw0)
    {
        noProgress = 0f;
        if (Log == null) return;
        var m = CarM(t) - m0;
        Log.Fleet(1, task.Block.Id, leg, rig.Transporters.IndexOf(t) + 1, CapacityOf(t), task.Block.CarryT, start, loaded, finish,
            m.x, m.y, AisleWaitOf(t) - aw0, task.From != null ? task.From.Name : "", task.To != null ? task.To.Name : "OUT");
    }

    void LogAsmDone(AsmJob j)
    {
        if (Log == null || j.Pb == null || string.IsNullOrEmpty(j.Pb.block_id)) return;
        Log.B(j.Pb.block_id).AsmDone = SimTime;
        Log.Event(SimTime, "asm_done", j.Pb.block_id);
    }

    void LogNewBlock(SiteBlock b)
    {
        var r = LogB(b);
        if (r == null) return;
        var info = InfoOf(b);
        r.Due = float.IsInfinity(b.Due) ? float.NaN : b.Due; r.Phase = b.Phase ?? r.Phase; r.SupportT = b.SupportT; r.CarryT = b.CarryT;
        if (info != null)
        {
            SiteSupports.CountYard(info, bottomProfiles, out int k, out int j, out int sh);
            r.Keels = k; r.Jacks = j; r.Shores = sh; r.SupportRule = SiteSupports.RuleName;
        }
        if (info != null)
        {
            r.LengthM = Mathf.Max(info.LengthM, info.WidthM); r.WidthM = Mathf.Min(info.LengthM, info.WidthM);
            r.Area = r.LengthM * r.WidthM; if (!string.IsNullOrEmpty(info.SizeCode)) r.SizeCode = info.SizeCode;
        }
    }

    void LogStage(SiteBlock b, string ev)
    {
        var r = LogB(b);
        if (r == null) return;
        if (ev == "transfer_wait") r.TransferWait = SimTime; else if (ev == "paint_done") r.PaintDone = SimTime;
        Log.Event(SimTime, ev, b.Id);
    }

    readonly HashSet<SiteBlock> paintFullLogged = new();
    /// <summary>반출대에서 도장 셀을 못 받아 기다림 (블록마다 처음 한 번)</summary>
    void LogPaintFull(int shop, string why)
    {
        var b = transferBlock[shop];
        if (Log == null || b == null || !paintFullLogged.Add(b)) return;
        var sb = new System.Text.StringBuilder(why).Append(" · in cells:");
        foreach (var j in paintPool) sb.Append(' ').Append(j.B.Id).Append(j.Progress >= 1f ? "(done" + (j.Taken ? ",taken)" : ",no_yard)") : $"({j.Progress * 100f:0}%)");
        Log.Event(SimTime, "paint_wait", b.Id, reason: sb.ToString());
    }

    void LogWait(SiteBlock b, float sec)
    {
        var r = LogB(b);
        if (r != null) r.WaitS += sec;
    }

    /// <summary>정규 야적장마다 이 블록이 못 들어가는 까닭 (W:not_allowed E1:too_wide E2:full(12/12) ...)</summary>
    string RegularReasons(SiteBlock b)
    {
        var parts = new List<string>();
        var ctx = ContextOf(b);
        foreach (var st in ShipyardSiteLayout.Stations)
        {
            if (st.Role != SiteRole.Yard || st.Code == ShipyardSiteLayout.TempYardCode) continue;
            string why;
            if (!AllowedIn(b, st.Code)) why = "not_allowed";
            else if (!FitsYardWidth(ctx.WidthM, st.YardAisleWidth)) why = "too_wide";
            else if (AreaMode)
            {
                bool any = false;
                foreach (var s in area.Strips)
                    if (s.YardCode == st.Code && (area.Free(s, ctx.LengthM, ctx.WidthM, false).Count > 0 || area.Free(s, ctx.LengthM, ctx.WidthM, true).Count > 0)) { any = true; break; }
                why = any ? "space_but_not_chosen" : $"no_space(used {UsedOf(st.Code):0}/{area.AreaOf(st.Code):0}m2)";
            }
            else
            {
                int all = 0, free = 0;
                for (int k = 0; k < spots.Count; k++)
                    if (spots[k] != null && ShipyardSiteLayout.YardCodeOfSlot(spots[k].Name) == st.Code) { all++; if (SlotFree(k)) free++; }
                why = free > 0 ? $"free{free}_but_not_chosen" : $"full({all - free}/{all})";
            }
            parts.Add(st.Code + ":" + why);
        }
        return string.Join(" ", parts);
    }

    float UsedOf(string code)
    {
        float t = 0f;
        foreach (var s in area.Strips) if (s.YardCode == code) foreach (var p in s.Spots) t += p.Foot.width * p.Foot.height;
        return t;
    }

    void LogReject(SiteBlock b)
    {
        if (Log == null || !waitLogged.Add(b)) return;   // 블록마다 처음 한 번 (기다림 시작)
        Log.Event(SimTime, "reserve_reject", b.Id, reason: "all_allowed_full " + RegularReasons(b) + (AllowedIn(b, ShipyardSiteLayout.TempYardCode) ? " T:full" : " T:not_allowed"));
    }

    void LogReserve(SiteBlock b, int k)
    {
        var r = LogB(b);
        if (r == null) return;
        var st = spots[k];
        string code = ShipyardSiteLayout.YardCodeOfSlot(st.Name);
        var info = InfoOf(b);
        float L = info != null ? Mathf.Max(info.LengthM, info.WidthM) : BlockCatalog.MaxLength, W = info != null ? Mathf.Min(info.LengthM, info.WidthM) : BlockCatalog.MaxWidth;
        YardArea.Strip strip; Rect foot; bool turned;
        if (areaSpot[k] != null) { strip = areaSpot[k].S; foot = areaSpot[k].Foot; turned = areaSpot[k].Turned; }
        else
        {
            int si = SiteRoutes.YardSlots.IndexOf(st);
            strip = layoutArea.Strips.Find(x => x.Slots.Contains(si));
            var size = YardArea.FootSize(L, W, false);
            foot = new Rect(st.Pos.x - size.x / 2f, st.Pos.z - size.y / 2f, size.x, size.y);
            turned = false;
        }
        var A = area ?? layoutArea;
        int zi = strip != null ? A.Strips.IndexOf(strip) : -1;
        if (zi < 0 && strip != null) zi = layoutArea.Strips.FindIndex(x => x.R == strip.R);
        r.Reserve = SimTime; r.Yard = code; r.Zone = zi.ToString();
        r.Slot = areaSpot[k] != null ? "-1" : st.Name;
        r.X = foot.center.x; r.Z = foot.center.y; r.Yaw = turned ? 90f : 0f;
        if (strip != null)
        {
            r.U = foot.xMin - strip.R.xMin;
            r.V = strip.AisleNorth ? foot.yMin - strip.R.yMin : strip.R.yMax - foot.yMax;
        }
        r.W = foot.width; r.H = foot.height;
        r.FrontIn = ""; r.FrontOut = "";
        if (waitLogged.Remove(b)) Log.Event(SimTime, "reserve_after_wait", b.Id, yard: code, zone: r.Zone, x: r.X, z: r.Z, reason: $"wait_s {r.WaitS:0}");
        if (code == ShipyardSiteLayout.TempYardCode)
        {
            r.TempReason = RegularReasons(b);
            Log.Event(SimTime, "temp_reserve", b.Id, yard: code, zone: r.Zone, x: r.X, z: r.Z, yaw: r.Yaw, reason: r.TempReason);
        }
        else
        {
            string why = e2Note.TryGetValue(b, out var en) ? en : "";
            if (code == "E2") why = (why.Length > 0 ? why + " · " : "") + "regular: " + RegularReasons(b);
            Log.Event(SimTime, "reserve", b.Id, yard: code, zone: r.Zone, x: r.X, z: r.Z, yaw: r.Yaw, reason: why);
        }
        e2Note.Remove(b);
    }

    static string MovedIds(Relocation reloc)
    {
        if (reloc == null || reloc.Moved.Count == 0) return "";
        var ids = new List<string>();
        foreach (var (pb, _) in reloc.Moved) ids.Add(pb.Id);
        return string.Join("+", ids);
    }

    void LogHand(SiteBlock b, float inS, Relocation reloc)
    {
        var r = LogB(b);
        if (r == null) return;
        r.Hand = SimTime; r.InS = inS; r.FrontIn = MovedIds(reloc);
        Log.Event(SimTime, "yard_hand", b.Id, yard: r.Yard, zone: r.Zone, x: r.X, z: r.Z);
    }

    void LogPickup(SiteBlock b, float outS, Relocation reloc)
    {
        var r = LogB(b);
        if (r == null) return;
        r.Pickup = SimTime; r.OutS = outS; r.FrontOut = MovedIds(reloc);
        Log.Event(SimTime, "yard_pickup", b.Id, yard: r.Yard, zone: r.Zone, x: r.X, z: r.Z);
    }

    // ───────────────────────── 조립 ─────────────────────────

    /// <summary>곡블록(세우지 않는 것)은 핀 지그 칸에서만 조립한다</summary>
    static bool NeedsPinJig(BlockCatalog.Pick p) => false;   // 명세 2026-12-21판: 곡블록 없음 (모두 평평한 밑면) → 핀 지그 칸을 안 씀

    // ── 조립 자리 48개 (v1.2, 2026-12-15 지시문 · v1.2 그림 「계획 일정 유지」, 사용자 선택 「논리 48」) ──
    //  공장에 48칸을 다 그리면 안 들어가서, 동시에 조립하는 블록 수(자리)로만 센다. 조립이 끝난 블록은 화면의 칸 2개
    //  (평블록 정반 · 곡블록 핀 지그)에 나타나 천장 크레인을 기다린다. 처음에는 공장이 돌고 있던 상태로 시작 (진행률을 엇갈려 채움)
    class AsmJob { public BlockCatalog.Pick Pick; public SitePlanBlockDto Pb; public float Progress, Born, Need; public double Left = -1; }   // Left: 남은 초 (double, 2026-12-22: float 진행률을 매 프레임 더하면 반올림 오차로 조립이 최대 1.5시간 일찍 끝났음)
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
            if (PickOf(pb, out pick)) return true;
        }
        pick = BlockCatalog.Sample(rng);   // 명세 6장 크기 뽑기 규칙 (일정에 크기가 없을 때만)
        return true;
    }

    /// <summary>
    /// 생산 일정 v0.5: 길이 · 폭 · 높이 · 무게를 일정 값 그대로 (겉모습 모델만 BlockCatalog.VisualFor로 고름). 일정에 크기가 없으면 false.
    /// v0.3처럼 옛 크기 코드만 있는 계획은 더 읽지 않는다 (크기 코드 표를 없앰, 명세 2026-12-21판) → 규칙으로 뽑음
    /// </summary>
    static bool PickOf(SitePlanBlockDto pb, out BlockCatalog.Pick pick)
    {
        pick = default;
        if (pb == null || pb.length_m <= 0f || pb.breadth_m <= 0f) return false;
        pick = BlockCatalog.FromSchedule(pb.length_m, pb.breadth_m, pb.height_m, pb.weight_t, StableKey(pb.block_id));
        return true;
    }

    /// <summary>블록 번호로 정해지는 수 (같은 블록은 실행마다 같은 겉모습)</summary>
    static int StableKey(string id)
    {
        unchecked
        {
            int h = 17;
            if (id != null) foreach (char c in id) h = h * 31 + c;
            return h & 0x7fffffff;
        }
    }

    /// <summary>StartPercent 시점에서 시작: 시계를 그날 08:00로 옮기고 일정대로 야적장을 채운다 (방법 C, StartPercent 설명 참고)</summary>
    void WarmStart()
    {
        warmAsm.Clear();
        if (Plan == null || planNew.Count == 0) return;
        if (StartDay > 0 ? StartDay <= 1 : StartPercent <= 0f) return;
        float last = 0f;
        foreach (var pb in planNew) last = Mathf.Max(last, pb.ship_out_min);
        // SimTime 0 = 1일차 08:00 → 하루 단위로 내림 (그날 08:00). 일차를 직접 고르면 그날 08:00
        double t0 = StartDay > 0
            ? System.Math.Min(StartDay - 1, PlanLastDay - 1) * 86400.0
            : System.Math.Floor(last * 60.0 * StartPercent / 100.0 / 86400.0) * 86400.0;
        if (t0 <= 0.0) return;
        clock = t0;
        float now = (float)t0;
        WarmStartSec = now;
        var keep = new List<SitePlanBlockDto>();
        var toYard = new List<(SitePlanBlockDto pb, float end)>();
        foreach (var pb in planNew)
        {
            float rel = pb.release_min * 60f;
            float end = rel + (Mathf.Max(0f, pb.asm_hours) + Mathf.Max(0f, pb.paint_hours)) * 3600f;
            if (pb.ship_out_min * 60f <= now) WarmShipped++;
            else if (end <= now) toYard.Add((pb, end));
            else
            {
                keep.Add(pb);
                if (rel < now && pb.asm_hours > 0f) { warmAsm[pb] = Mathf.Clamp((now - rel) / (pb.asm_hours * 3600f), 0f, 0.95f); WarmAsm++; }
            }
        }
        toYard.Sort((a, c) => a.end != c.end ? a.end.CompareTo(c.end) : string.CompareOrdinal(a.pb.block_id, c.pb.block_id));
        var from = SiteRoutes.PaintCells[0];
        foreach (var (pb, end) in toYard)
        {
            if (!PickOf(pb, out var pick)) pick = BlockCatalog.Sample(rng);
            var b = NewBlock(from, pb, pick);
            int k = ChooseSlot(from, b);
            if (k < 0) { WarmOverflow++; Blocks.Remove(b); Destroy(b.Go); continue; }
            var st = spots[k];
            b.T.SetPositionAndRotation(st.Pos + Vector3.up * st.Top, Quaternion.Euler(0f, st.Yaw, 0f));
            AddSupports(b, st);
            b.SetPaint(1f);
            b.BornTime = pb.release_min * 60f;
            PlaceSpot(k, b);
            b.YardTime = end;
            b.State = $"적치 {st.Name}";
            WarmYard++;
        }
        planNew.Clear();
        planNew.AddRange(keep);
        if (!string.IsNullOrEmpty(planNew.Count > 0 ? planNew[0].load_phase : null)) CurrentPhase = planNew[0].load_phase;
        Debug.Log($"ShipyardSim: {StartLabel} 시점({now / 86400f + 1f:0}일차)에서 시작 · 야적장 {WarmYard} · 반출 끝 {WarmShipped} · 못 놓음 {WarmOverflow} · 조립 중 {WarmAsm}");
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
            float start = sched ? (warmAsm.TryGetValue(pb, out float wp) ? wp : 0f)
                : pb != null ? Mathf.Clamp01((SimTime - pb.release_min * 60f) / assemblyTimePerPosition)
                : asmPoolStarted ? 0f : asmPool.Count / (float)ShipyardSiteLayout.AssemblyPositions;
            asmPool.Add(new AsmJob { Pick = pick, Pb = pb, Progress = start, Born = SimTime, Need = need });
            Made++;
        }
        asmPoolStarted = true;
        // 2) 조립 (공장 안 → 비 와도 계속)
        foreach (var j in asmPool) if (j.Progress < 1f) { j.Progress = StepLeft(ref j.Left, j.Progress, j.Need); if (j.Progress >= 1f) LogAsmDone(j); }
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
            LogStage(b, "transfer_wait");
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
    /// <summary>남은 시간(double)을 dtIn만큼 줄이고 진행률을 돌려줌. 처음 부를 때 지금 진행률로 남은 시간을 정함 (0 이하 = 끝, 1)</summary>
    float StepLeft(ref double left, float progress, float need)
    {
        if (need <= 0f) return 1f;
        if (left < 0) left = (1.0 - progress) * need;
        left -= dtIn;
        if (left <= 1e-6) { left = 0; return 1f; }
        return Mathf.Min(0.9999f, (float)(1.0 - left / need));
    }
    class PaintJob { public SiteBlock B; public float Progress, Need; public double Left = -1; public int Cell = -1, LastCell = -1, FailVer = -1; public bool Taken; }
    readonly List<PaintJob> paintPool = new();
    int paintIncoming;
    public int PaintInProgress { get { int n = 0; foreach (var j in paintPool) if (j.Progress < 1f) n++; return n; } }
    public int PaintDoneWaiting => paintPool.Count - PaintInProgress;

    float PaintTimeOf(SiteBlock b)
    {
        if (b.PaintHours > 0f) return b.PaintHours * 3600f;   // 생산 일정 v0.3의 블록별 도장 시간
        var info = b.Go != null ? b.Go.GetComponent<SiteBlockInfo>() : null;
        int cls = 1;
        if (info != null && info.SizeCode != "GRAND" && info.LengthM > 0f) cls = BlockCatalog.SizeClass(info.LengthM * info.WidthM);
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
                j.Progress = StepLeft(ref j.Left, j.Progress, j.Need);
                b.SetPaint(j.Progress);
                b.State = $"도장 중 {j.Progress:P0}" + (j.Cell < 0 ? " (그리지 않은 셀)" : "");
                if (j.Progress >= 1f) { PaintedCount++; b.WaitSince = SimTime; LogStage(b, "paint_done"); }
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
            if (paintPool.Count + paintIncoming >= ShipyardSiteLayout.PaintCellsLogical) { LogPaintFull(shop, $"logical cells full {paintPool.Count}+{paintIncoming}/{ShipyardSiteLayout.PaintCellsLogical}"); break; }   // 논리 셀 13개가 다 참
            int c = FreeVisualCell();
            if (c < 0) { LogPaintFull(shop, "no visual cell free"); break; }
            var b = transferBlock[shop];
            { var pr = LogB(b); if (pr != null) { pr.PaintAssign = SimTime; pr.PaintCell = $"L{paintPool.Count + paintIncoming + 1}/V{c + 1}"; } Log?.Event(SimTime, "paint_assign", b.Id, reason: $"visual cell {c + 1} · logical in use {paintPool.Count}+{paintIncoming}/{ShipyardSiteLayout.PaintCellsLogical} · waited {SimTime - b.WaitSince:0} s"); }
            int cell = c, sh = shop;
            transferTaken[sh] = true;
            HideAt(cell);   // 보이던 블록은 그리지 않은 셀로 (도장은 계속)
            cellReserved[cell] = true;
            paintIncoming++;
            pending.Add(new Task
            {
                Block = b, From = SiteRoutes.Shops[sh].Transfer, To = SiteRoutes.PaintCells[cell],
                OnPicked = () => { transferBlock[sh] = null; Metrics.PickedFromTransfer(SimTime - b.WaitSince); var ar = LogB(b); if (ar != null) ar.AsmPick = SimTime; },
                OnDropped = () =>
                {
                    var ir = LogB(b); if (ir != null) ir.PaintIn = SimTime; Log?.Event(SimTime, "paint_in", b.Id, reason: $"visual cell {cell + 1}");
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
            if (j.FailVer == yardVersion) { Metrics.PaintNoSlotSec += dt; LogWait(b, dt); continue; }
            int slot = ChooseSlot(SiteRoutes.PaintCells[v], b);
            if (slot < 0) { j.FailVer = yardVersion; Metrics.PaintNoSlotSec += dt; LogWait(b, dt); LogReject(b); continue; }
            if (j.Cell < 0) { HideAt(v); ShowAt(j, v); }   // 운반을 시작할 때 화면 셀에 나타남
            int cell = v;
            var job = j;
            job.Taken = true;
            cellTaken[cell] = true;
            slotReserved[slot] = true;
            LogReserve(b, slot);
            pending.Add(new Task
            {
                Block = b, From = SiteRoutes.PaintCells[cell], To = spots[slot],
                OnPicked = () => { cellBlock[cell] = null; cellTaken[cell] = false; paintPool.Remove(job); Metrics.PickedFromCell(SimTime - b.WaitSince); var orr = LogB(b); if (orr != null) orr.PaintOut = SimTime; Log?.Event(SimTime, "paint_release", b.Id, reason: $"visual cell {cell + 1} · logical in use {paintPool.Count + paintIncoming}/{ShipyardSiteLayout.PaintCellsLogical}"); },
                OnDropped = () =>
                {
                    PlaceSpot(slot, b);
                    b.YardTime = SimTime; b.State = $"적치 {spots[slot].Name}";
                    var lr = LogB(b); if (lr != null) { lr.Settled = SimTime; Log.Event(SimTime, "yard_settled", b.Id, yard: lr.Yard, zone: lr.Zone, x: lr.X, z: lr.Z); }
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
                var fr = LogB(b); if (fr != null) { fr.Finish = SimTime; Log.Event(SimTime, "pe_finish", b.Id); }
                Blocks.Remove(b); Destroy(b.Go);
                BatchFinished(b);   // 반입대 인계 = 시뮬레이션 범위 끝 (그랜드 블록은 도크에서 바로 조립된다고 가정)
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
        if (BatchMethod != null) return ChooseV05(from, b);   // 팀 v0.5 배치 방식 6종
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

    // ───────────── 웹 서버 전송용 알림 (2026-12-22, Api/ShipyardApiBridge가 받음). 듣는 쪽이 없으면 아무 일도 하지 않는다 ─────────────

    /// <summary>놓인 자리: 야적장 코드(W · E1 · E2 · T), 중심 월드 좌표, X · Z 방향 블록 길이(여유 0.5 m 빼고), 90° 돌림 여부</summary>
    public struct YardPlacement { public string Yard; public float X, Z, SizeX, SizeZ; public bool Turned; }
    public static event System.Action<ShipyardSim, SiteBlock, YardPlacement> YardPlaced;
    public static event System.Action<ShipyardSim, SiteBlock> YardReleased;

    YardPlacement PlacementOf(int k, SiteBlock b)
    {
        bool turned = areaSpot[k] != null && areaSpot[k].Turned;
        float L = LengthOf(b), W = WidthOf(b);
        var c = areaSpot[k] != null ? areaSpot[k].Foot.center : new Vector2(spots[k].Pos.x, spots[k].Pos.z);
        return new YardPlacement
        {
            Yard = ShipyardSiteLayout.YardCodeOfSlot(spots[k].Name), X = c.x, Z = c.y,
            SizeX = turned ? L : W, SizeZ = turned ? W : L, Turned = turned,
        };
    }

    /// <summary>도장이 끝났는데 놓을 자리가 없어 셀에서 기다리는 블록 수 (지금)</summary>
    public int PaintNoSlotNow
    {
        get { int n = 0; foreach (var j in paintPool) if (j.Progress >= 1f && !j.Taken && j.FailVer == yardVersion) n++; return n; }
    }

    /// <summary>블록이 자리에 놓임 (골리앗이 내려놓음)</summary>
    void PlaceSpot(int k, SiteBlock b)
    {
        slotBlock[k] = b; slotReserved[k] = false; slotTaken[k] = false;
        if (areaSpot[k] != null) { areaSpot[k].Owner = b; areaSpot[k].Due = b.Due; }
        if (IsTemp(k)) { Metrics.TempSent++; b.TempSince = SimTime; }
        else { Metrics.RegularNow++; Metrics.RegularMax = Mathf.Max(Metrics.RegularMax, Metrics.RegularNow); }
        yardVersion++;
        YardPlaced?.Invoke(this, b, PlacementOf(k, b));
    }

    /// <summary>블록이 자리에서 들림 (트랜스포터 짐칸으로). 면적 배치 자리는 없앰</summary>
    void ReleaseSpot(int k)
    {
        if (slotBlock[k] != null) YardReleased?.Invoke(this, slotBlock[k]);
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
        if (info == null || info.SizeCode == "GRAND" || info.LengthM <= 0f) return 1;
        return BlockCatalog.SizeClass(info.LengthM * info.WidthM);   // 명세 6장: 바닥 넓이로 등급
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
        cands = E2Filter(b, ctx, cands, null);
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
            if (!FitsYardWidth(ctx.WidthM, SiteRoutes.YardAisleW[s.Zone]) || !AllowedIn(b, s.YardCode)) continue;   // 블록 폭이 통로 · 출입구 폭보다 작아야 함 · 일정의 allowed_yards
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
        cands = E2Filter(b, ctx, cands, nodeOf);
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

    readonly Dictionary<SiteBlock, string> e2Note = new();

    /// <summary>
    /// 동2 보호 (2026-12-16 Round2 2절 6번): 폭 14 m 이하 → 서 · 동1 후보가 있으면 동2 · 임시를 뺌, 없으면 동2 허용.
    /// 폭 14 m 초과 → 동2 먼저 (서 · 동1은 원래 못 감). 임시는 정규 후보가 하나도 없을 때만. 고른 근거는 e2Note → reserve 사건
    /// </summary>
    List<YardCandidate> E2Filter(SiteBlock b, YardChoiceContext ctx, List<YardCandidate> cands, List<string> nodes)
    {
        if (!E2Protect) return cands;
        int we1 = 0, e2 = 0, tmp = 0;
        foreach (var c in cands) { if (c.Temp) tmp++; else if (c.YardCode == "E2") e2++; else we1++; }
        bool narrow = BlockCatalog.FitsNarrowYard(ctx.WidthM);
        System.Predicate<YardCandidate> drop;
        string note;
        if (narrow && we1 > 0) { drop = c => c.Temp || c.YardCode == "E2"; note = $"e2_protect narrow: W/E1 {we1} cand → E2 {e2} · T {tmp} dropped"; }
        else if (we1 + e2 > 0) { drop = c => c.Temp; note = narrow ? $"e2_protect narrow: W/E1 none → E2 {e2} allowed" : $"e2_protect wide: E2 {e2} first"; }
        else { drop = c => false; note = $"e2_protect: no regular cand → T {tmp}"; }
        e2Note[b] = note;
        var keep = new List<YardCandidate>();
        var keepNodes = nodes != null ? new List<string>() : null;
        for (int i = 0; i < cands.Count; i++)
            if (!drop(cands[i])) { keep.Add(cands[i]); keepNodes?.Add(nodes[i]); }
        if (nodes != null) { nodes.Clear(); nodes.AddRange(keepNodes); }
        return keep;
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
    IEnumerator BeforeGround(SiteTransporter t, SiteStand stand, Relocation r, SiteBlock carry = null)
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
        Log?.Event(SimTime, "aisle_lock", r.Car.Load != null ? r.Car.Load.Id : "", TruckNo(t), "", sp.S.YardCode, area.Strips.IndexOf(sp.S).ToString(), stand.Pos.x, stand.Pos.z, reason: lane);
        var corridor = YardArea.Corridor(sp.S, sp.Foot);
        var yard = SiteRoutes.YardZones[sp.S.Zone];
        for (int i = 0; i < list.Count; i++)
        {
            var pb = (SiteBlock)list[i].Owner;
            int hk = areaSpot.IndexOf(list[i]);
            if (hk < 0) continue;
            var pos = YardArea.Aside(sp.S, corridor, LengthOf(pb), i, yard);
            if (AsideFix) pos = AsideClearV2(pb, pos, yard, t, carry);
            else if (Fixes) pos = AsideClear(pb, pos, yard);
            var aside = new SiteStand { Name = $"{sp.S.YardCode}-통로{i + 1}", Pos = new Vector3(pos.x, 0f, pos.y), Yaw = 90f, Zone = sp.S.Zone, OnGround = true };
            t.State = st0 + $" · 앞 블록 {pb.Id} 빼는 중 ({i + 1}/{list.Count})";
            var job = CallGoliath(new GJob { Shift = true, Slot = aside, Block = pb });
            while (!job.Done) yield return null;
            r.QueueWait += job.Started - job.Queued;
            if (job.Skipped) continue;
            r.Moved.Add((pb, spots[hk]));
            Metrics.Relocated++;
            Log?.Event(SimTime, "front_move", pb.Id, TruckNo(t), stand.Name, sp.S.YardCode, area.Strips.IndexOf(sp.S).ToString(), pos.x, pos.y, 90f, "aside " + lane);
        }
        t.State = st0;
    }

    /// <summary>Round3: 빼 둘 자리가 서 있는 차(차체 + 실린 블록)와 겹치면 통로를 따라 2 m씩 옮김 (양쪽, 야적장 안). 못 찾으면 원래 자리</summary>
    Vector2 AsideClear(SiteBlock pb, Vector2 pos, Rect yard)
    {
        float hl = LengthOf(pb) / 2f, hw = WidthOf(pb) / 2f;
        bool Clear(Vector2 c)
        {
            if (c.x - hl < yard.xMin || c.x + hl > yard.xMax) return false;
            var me = new Box { C = c, F = Vector2.right, HL = hl, HW = hw };
            foreach (var t in rig.Transporters)
            {
                BoxesNow(t, boxC);
                foreach (var x in boxC) if (BoxOverlap(me, x, 0.3f)) return false;
            }
            return true;
        }
        if (Clear(pos)) return pos;
        for (float d = 2f; d <= 80f; d += 2f)
            foreach (float sgn in new[] { 1f, -1f })
            {
                var c = new Vector2(pos.x + sgn * d, pos.y);
                if (!Clear(c)) continue;
                Log?.Event(SimTime, "aside_shift", pb.Id, x: c.x, z: c.y, reason: $"from x {pos.x:0.0} · {sgn * d:+0;-0} m · clear of cars");
                return c;
            }
        Log?.Event(SimTime, "aside_shift", pb.Id, x: pos.x, z: pos.y, reason: "no clear spot, kept");
        return pos;
    }

    /// <summary>
    /// 2026-12-22 팀 검증 요청 3절 (AsideFix): 빼 둘 자리 후보 = 원래 자리에서 통로를 따라 2 m씩(양쪽) · 통로 가로로 2 m씩.
    /// 1순위: 모든 차(차체 + 실린 블록, 여유 0.3 m)와 기다리는 차 t가 통로를 따라 나갈 줄(차 폭 + 0.3 m)에서 벗어나고 놓인 블록과 안 겹침.
    /// 2순위: 차와 놓인 블록만 안 겹침 (통로 줄 위). 둘 다 없으면 원래 자리 (기록: aside_kept). 야적장 사각형 안만
    /// </summary>
    Vector2 AsideClearV2(SiteBlock pb, Vector2 pos, Rect yard, SiteTransporter t, SiteBlock carry)
    {
        float hl = LengthOf(pb) / 2f, hw = WidthOf(pb) / 2f;
        // 줄 폭 = 차 폭과 이 차가 싣거나 실은 블록 폭 중 큰 쪽 (2026-12-22: 차 폭만 보면 나중에 실린 넓은 블록이 옆에 빼 둔 블록과 닿았음)
        float carryW = carry != null ? WidthOf(carry) : t.Load != null ? WidthOf(t.Load) : 0f;
        float bandZ = t.Root.position.z, bandHalf = Mathf.Max(CarWidth, carryW) / 2f + 0.3f;
        bool InYard(Vector2 c) => c.x - hl >= yard.xMin && c.x + hl <= yard.xMax && c.y - hw >= yard.yMin && c.y + hw <= yard.yMax;
        bool ClearOfCars(Vector2 c)
        {
            var me = new Box { C = c, F = Vector2.right, HL = hl, HW = hw };
            foreach (var o in rig.Transporters)
            {
                BoxesNow(o, boxC);
                foreach (var x in boxC) if (BoxOverlap(me, x, 0.3f)) return false;
            }
            for (int k = 0; k < slotBlock.Count; k++)
            {
                var q = slotBlock[k];
                if (q == null || q == pb || q.Go == null || slotTaken[k]) continue;
                if (BoxOverlap(me, BlockBox(q), 0.3f)) return false;
            }
            return true;
        }
        bool OffBand(Vector2 c) => Mathf.Abs(c.y - bandZ) >= hw + bandHalf;
        var cands = new List<Vector2> { pos };
        for (float d = 2f; d <= 80f; d += 2f) { cands.Add(new Vector2(pos.x + d, pos.y)); cands.Add(new Vector2(pos.x - d, pos.y)); }
        for (float dz = 2f; dz <= 30f; dz += 2f)
            for (float d = 0f; d <= 40f; d += 2f)
                foreach (float sz in new[] { 1f, -1f }) { cands.Add(new Vector2(pos.x + d, pos.y + sz * dz)); if (d > 0f) cands.Add(new Vector2(pos.x - d, pos.y + sz * dz)); }
        Vector2? second = null;
        foreach (var c in cands)
        {
            if (!InYard(c) || !ClearOfCars(c)) continue;
            if (OffBand(c))
            {
                if (c != pos) { AsideShifts++; Log?.Event(SimTime, "aside_shift", pb.Id, TruckNo(t), x: c.x, z: c.y, reason: $"from ({pos.x:0.0}, {pos.y:0.0}) · clear of cars, blocks and car lane band"); }
                return c;
            }
            if (second == null) second = c;
        }
        if (second != null)
        {
            var c = second.Value;
            if (c != pos) AsideShifts++;
            Log?.Event(SimTime, "aside_shift", pb.Id, TruckNo(t), x: c.x, z: c.y, reason: $"from ({pos.x:0.0}, {pos.y:0.0}) · clear of cars and blocks, on car lane band (no off-band spot)");
            return c;
        }
        AsideKept++;
        Log?.Event(SimTime, "aside_kept", pb.Id, TruckNo(t), x: pos.x, z: pos.y, reason: "no clear spot in yard, kept original aside spot");
        return pos;
    }

    /// <summary>BackCheck: t가 (pos, yaw) 자세가 되면 놓인 블록과 새로 겹치나 (평면 + 높이: 차 짐칸·실린 블록 높이가 블록 높이 범위와 겹칠 때만)</summary>
    bool ParkedBlocks(SiteTransporter t, Vector3 pos, float yaw)
    {
        float r = yaw * Mathf.Deg2Rad;
        BoxesOf(t, new Vector2(pos.x, pos.z), new Vector2(Mathf.Sin(r), Mathf.Cos(r)), boxD);
        BoxesNow(t, boxE);
        float deck = t.DeckTop;   // 2026-12-22 v0.6 검토: 실제 짐칸 윗면 (1.4 ~ 2.0 m)
        var li = t.Load != null ? InfoOf(t.Load) : null;
        float top = t.Load != null ? deck + (li != null ? li.HeightM : 0f) : deck;
        for (int k = 0; k < slotBlock.Count; k++)
        {
            var pb = slotBlock[k];
            if (pb == null || pb == t.Load || pb.Go == null || slotTaken[k] || pb.T.position.y > SiteSupports.KeelTop + 0.3f) continue;
            var pi = InfoOf(pb);
            float bot = pb.T.position.y, ptop = bot + (pi != null ? pi.HeightM : 0f);
            if (!(deck > bot || (t.Load != null && deck < ptop && top > bot))) continue;   // 차체(땅 ~ 짐칸) · 실린 블록 높이
            var c = BlockBox(pb);
            bool next = false, now = false;
            foreach (var x in boxD) if (BoxOverlap(x, c, 0f)) { next = true; break; }
            if (!next) continue;
            foreach (var x in boxE) if (BoxOverlap(x, c, 0f)) { now = true; break; }
            if (!now) { parkedHit = pb; return true; }
        }
        return false;
    }
    readonly List<Box> boxD = new(), boxE = new();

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
        if (r.Lane != null && aisleHolds.TryGetValue(r.Lane, out var h) && h == r) { aisleHolds.Remove(r.Lane); Log?.Event(SimTime, "aisle_unlock", "", TruckNo(r.Car), MovedIds(r), "", "", reason: r.Lane); }
    }

    /// <summary>반출 목적지 노드: 선행탑재 반입대 (마스터 명세), 끄면 예전 도크</summary>
    string OutboundNode => ShipsToPeStand ? peStandNode ?? SiteRoutes.OutNode : SiteRoutes.OutNode;

    /// <summary>블록 폭(짧은 변)이 그 야적장 출입구 · 통로 폭보다 작은가 (2026-12-15 팀 답: 서쪽 · 동쪽 1은 15 m, 동쪽 2 · 임시는 20 m)</summary>
    bool FitsAisle(SiteBlock b, int slot)
    {
        var info = b.Go != null ? b.Go.GetComponent<SiteBlockInfo>() : null;
        float w = info != null ? Mathf.Min(info.WidthM, info.LengthM) : BlockCatalog.MaxWidth;
        if (!AllowedIn(b, ShipyardSiteLayout.YardCodeOfSlot(spots[slot].Name))) return false;
        return FitsYardWidth(w, SiteRoutes.YardAisleW[spots[slot].Zone]);
    }

    /// <summary>
    /// 폭 w 블록을 통로 폭 aisle인 야적장에 둘 수 있나 (마스터 명세 2026-12-21판 7장): 블록 폭 &lt; 통로 폭, 그리고 통로 15 m(서 · 동1)는 폭 14 m 이하만.
    /// 생산 일정의 allowed_yards와 같은 규칙 (일정이 없을 때도 지킴)
    /// </summary>
    public static bool FitsYardWidth(float w, float aisle) => w < aisle && (aisle > 15f + 1e-3f || BlockCatalog.FitsNarrowYard(w));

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
        if (info == null || info.LengthM <= 0f) return 0f;
        int have = BlockCatalog.SizeClass(info.LengthM * info.WidthM);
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
            if (float.IsNaN(task.Queued)) { task.Queued = SimTime; Log?.Event(SimTime, "task_request", task.Block.Id, reason: $"{LegOf(task)} {task.From?.Name} -> {(task.To != null ? task.To.Name : "OUT")} · {task.Block.CarryT:0.###} t"); }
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
            if (best == null)
            {
                string why = NoCarReason(w);
                if (why != task.NoCarWhy) { task.NoCarWhy = why; Log?.Event(SimTime, "dispatch_wait", task.Block.Id, reason: why); }
                continue;
            }
            Log?.Event(SimTime, "dispatch", task.Block.Id, TruckNo(best), reason: $"{LegOf(task)} cap {CapacityOf(best):0} t · mass {task.Block.CarryT:0.###} t · queued {SimTime - task.Queued:0} s");
            var dr = LogB(task.Block); if (dr != null) { dr.CarryT = task.Block.CarryT; dr.Truck = TruckNo(best); dr.TruckCap = CapacityOf(best); }
            if (task.Block.CarryT > CapacityOf(best)) { OverCapacityMoves++; Log?.Event(SimTime, "overload", task.Block.Id, TruckNo(best), reason: $"mass {task.Block.CarryT:0.0} t (block {task.Block.WeightT:0.0} + support {task.Block.SupportT:0.0}) > capacity {CapacityOf(best):0} t"); }
            pending.RemoveAt(ti--);
            best.Busy = true;
            Run(RunTask(best, task));
        }
        foreach (var t in rig.Transporters)
        {
            if (t.Busy) { idleSince.Remove(t); continue; }
            if (!idleSince.ContainsKey(t)) idleSince[t] = SimTime;
            // Round3: 1차로(야드 통로 · 진입로)에 선 빈 차는 바로 비킴 (뒤차가 60초를 다 기다리던 원인)
            float idleWait = Fixes && OnOneLane(t.Node) ? 0f : 30f;
            if (t.Node != t.Home && SimTime - idleSince[t] >= idleWait && !CanServeAny(t))
            {
                t.Busy = true;
                Run(GoHome(t));
            }
        }
    }

    /// <summary>배차가 안 되는 까닭: 맞는 등급 차가 모두 일하는 중 (차마다 상태)</summary>
    string NoCarReason(float mass)
    {
        var parts = new List<string>();
        foreach (var t in rig.Transporters)
            if (CapacityOf(t) >= mass) parts.Add($"T{TruckNo(t)}({CapacityOf(t):0}t):{(t.Busy ? (t.Load != null ? "loaded " + t.Load.Id : "busy") : "free_no_path")}");
        return parts.Count == 0 ? $"no truck >= {mass:0.#} t" : "capable busy " + string.Join(" ", parts);
    }

    /// <summary>노드가 1차로(야드 통로 또는 2차로가 아닌 갈래가 있는 진입로)인지</summary>
    bool OnOneLane(string node)
    {
        if (string.IsNullOrEmpty(node) || System.Array.IndexOf(SiteRoutes.Parking, node) >= 0) return false;
        if (LaneKeyOf(node) != null) return true;
        foreach (var n in SiteRoutes.Graph.Neighbors(node)) if (!SiteRoutes.IsTwoLane(node, n) && !SiteRoutes.IsTwoLane(n, node)) return true;
        return false;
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
        float tStart = SimTime, aw00 = AisleWaitOf(t), tLoaded = float.NaN;
        var m00 = CarM(t);
        string leg = LegOf(task);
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
            yield return BeforeGround(t, task.From, reloc, task.Block);
            var job = CallGoliath(new GJob { Pick = true, Slot = task.From, Block = task.Block, Car = t, OnPicked = task.OnPicked });
            while (!job.Done) yield return null;
            float outS = SimTime - arrive - reloc.QueueWait - (job.Started - job.Queued) + AisleWaitOf(t) - aw0;
            Metrics.OutSec += outS; Metrics.OutN++;
            tLoaded = SimTime; LogPickup(task.Block, outS, reloc);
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
            tLoaded = SimTime;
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
            yield return BeforeGround(t, task.To, reloc, task.Block);
            var job = CallGoliath(new GJob { Pick = false, Slot = task.To, Block = task.Block, Car = t, OnDropped = task.OnDropped });
            hand.Since = SimTime;
            while (!job.Released) yield return null;
            float inS = SimTime - arrive - reloc.QueueWait - (job.Started - job.Queued) + AisleWaitOf(t) - aw0;
            Metrics.InSec += inS; Metrics.InN++;
            LogHand(task.Block, inS, reloc);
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
        LogFleet(t, task, leg, tStart, tLoaded, hand.At, m00, aw00);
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
        if (SegFix) ReleaseWideHolds(t);
    }

    /// <summary>SegFix: t가 잡은 폭 넓은 구간 차례를 모두 놓음 (2026-12-22: 구간 앞에서 기다리다 물러난 차는 구간에 들지 않아 LeaveSegment가 못 지웠음 → 309 m 밖에 주차한 차가 구간을 쥔 채 422일에 교착)</summary>
    void ReleaseWideHolds(SiteTransporter t)
    {
        List<string> drop = null;
        foreach (var kv in wideHold) if (kv.Value == t && (!carSeg.TryGetValue(t, out var cs) || cs != kv.Key)) (drop ??= new List<string>()).Add(kv.Key);
        if (drop != null) foreach (var k in drop) wideHold.Remove(k);
    }

    SiteTransporter OccupantOf(string seg, SiteTransporter me)
    {
        foreach (var kv in carSeg) if (kv.Value == seg && kv.Key != me) return kv.Key;
        if (SegFix) return EndWaiter(seg, me);
        return null;
    }

    // ── v0.5 교착 수정 (SegFix) ──
    //  구간 사이 노드에서 다음 구간을 기다리는 차는 어느 구간에도 들지 않아, 폭 넓은 차가 「빈 구간」으로 보고 들어왔다 (42회 모두 교착).
    //  1) 그 차가 이 구간의 끝 노드 가까이(endNodeR m) 서 있으면 구간을 쓰는 차로 봄
    //  2) 기다리는 동안 폭 넓은 차(또는 구간 차례를 가진 차)가 나 때문에 막히면, 뒤가 비었는지 보고 왔던 길로 물러남 (BackOff)
    const float endNodeR = 15f;
    readonly Dictionary<SiteTransporter, string> nodeWait = new();   // 구간 앞 노드에서 기다리는 차 → 그 노드
    readonly Dictionary<SiteTransporter, Vector3> segBack = new();   // 기다리다 물러난 차 → 물러나기 전 자리 (Drive가 먼저 돌아감)
    public int SegBackOffs, EndNodeHolds;

    SiteTransporter EndWaiter(string seg, SiteTransporter me)
    {
        var ends = seg.Split('~');
        var G = SiteRoutes.Graph;
        foreach (var kv in nodeWait)
        {
            if (kv.Key == me) continue;
            var p = kv.Key.Root.position;
            foreach (var e in ends)
            {
                if (!G.Pos.TryGetValue(e, out var q)) continue;
                if ((new Vector2(p.x, p.z) - q).sqrMagnitude <= endNodeR * endNodeR) return kv.Key;
            }
        }
        return null;
    }

    /// <summary>구간 앞에서 기다리는 동안: 상대가 나 때문에 막혔거나 비켜 달라고 했으면 뒤가 빈 쪽으로 물러남</summary>
    IEnumerator WaitYield(SiteTransporter t, SiteTransporter h, string b)
    {
        if (!SegFix || h == null || !(BlockedByMe(h, t) || yieldNow.Remove(t))) yield break;
        var before = t.Root.position;
        var fb = before - SiteRoutes.Graph.World(b); fb.y = 0f;
        if (fb.sqrMagnitude < 1e-4f) fb = -t.Root.forward;
        fb.y = 0f;
        nodeWait.Remove(t);
        yield return BackOff(t, h, fb.normalized);
        if ((t.Root.position - before).sqrMagnitude > 1f)
        {
            SegBackOffs++;
            if (!segBack.ContainsKey(t)) segBack[t] = before;
            LogEv("segment_backoff", t, h, $"{(t.Root.position - before).magnitude:0.0} m");
        }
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
        if (SegFix) nodeWait[t] = a;
        // 반입대 차례 (2026-12-16 사용자 선택 「줄서기 허용」): 반입대 진입로는 막다른 1차로라 한 대씩.
        //  반입대로 가는 차는 반입대 옆 앞마당 구간에 들어가기 전에 차례를 잡고, 앞차가 블록을 내리고 진입로를 빠져나올 때까지 구간 앞에서 기다린다.
        //  기다리는 차는 골리앗 기다리는 차처럼 다룬다 (standQueue): 뒤차 · 옆차가 60초 뒤 그냥 지나가지 않고 돌아가거나 기다림.
        //  (야적장 칸에서 기다리게도 해 봤는데 칸 앞 1차로 통로를 막아 겹침이 더 많았음: 26 h에 39번 · 반입 83개)
        if (!SegFix && standHolder == t && standDropped && !standSegs.Contains(seg)) { standHolder = null; standDropped = false; }   // 내리고 반입대 옆 구간까지 빠져나가면 → 다음 차 차례 (옆 구간에서 놓으면 들어오는 차와 마주쳐 겹침)
        if (peStandNode != null && goal == peStandNode && t.Load != null && standSegs.Contains(seg))
        {
            float gw = 0f;
            while (standHolder != null && standHolder != t)
            { if (freshPending.Contains(t)) { LeaveWait(t, st); yield break; } if (ClearPending(t)) { yield return RunClear(t); continue; } standQueue.Add(t); stuck.Add(t); blockedBy[t] = standHolder; t.State = st + " · 반입대 차례 기다림"; gw += dt; yield return WaitYield(t, standHolder, b); if (SegFix && standHolder != t) nodeWait[t] = a; yield return null; }
            standQueue.Remove(t);
            if (gw > 0f) { StandWaits++; StandWaitSum += gw; stuck.Remove(t); blockedBy.Remove(t); t.State = st; }
            standHolder = t; standDropped = false;
        }
        if (IsWide(t))
        {
            WideEntries++;
            while (wideHold.TryGetValue(seg, out var other) && other != t && (w < wideWaitCap || Verify))
            { if (freshPending.Contains(t)) { LeaveWait(t, st); yield break; } if (ClearPending(t)) { yield return RunClear(t); continue; } stuck.Add(t); blockedBy[t] = other; t.State = st + " · 폭 넓은 블록 구간 비기 기다림"; w += dt; if (Verify && w >= deadlockSec) Deadlock(t, other, "wide_segment " + seg, w); yield return WaitYield(t, other, b); if (SegFix) nodeWait[t] = a; yield return null; }
            SiteTransporter occ;
            if (SegFix)
            {
                // 끝 노드에서 기다리는 차까지 비었을 때 구간을 잡음 (먼저 잡고 기다리면 그 차가 이 구간을 기다리며 서로 막음)
                bool counted = false;
                while ((occ = OccupantOf(seg, t)) != null && (w < wideWaitCap || Verify))
                {
                    if (freshPending.Contains(t)) { LeaveWait(t, st); yield break; }
                    if (ClearPending(t)) { yield return RunClear(t); continue; }
                    if (!counted && !carSeg.ContainsValue(seg)) { counted = true; EndNodeHolds++; LogEv("end_node_wait", t, occ, seg); }
                    stuck.Add(t); blockedBy[t] = occ; t.State = st + " · 폭 넓은 블록 구간 비기 기다림 (끝 노드)"; w += dt; if (Verify && w >= deadlockSec) Deadlock(t, occ, "wide_segment " + seg, w); yield return null;
                }
            }
            wideHold[seg] = t;
            while ((occ = OccupantOf(seg, t)) != null && (w < wideWaitCap || Verify))
            {
                if (freshPending.Contains(t)) { LeaveWait(t, st); yield break; }
                if (ClearPending(t))
                {
                    yield return RunClear(t);   // 비키는 동안 구간을 놓았음 → 다시 잡음
                    while (wideHold.TryGetValue(seg, out var wh) && wh != t) { if (ClearPending(t)) { yield return RunClear(t); continue; } stuck.Add(t); blockedBy[t] = wh; w += dt; if (Verify && w >= deadlockSec) Deadlock(t, wh, "wide_segment " + seg, w); yield return null; }
                    wideHold[seg] = t; continue;
                }
                stuck.Add(t); blockedBy[t] = occ; t.State = st + " · 폭 넓은 블록 구간 비기 기다림"; w += dt; if (Verify && w >= deadlockSec) Deadlock(t, occ, "wide_segment " + seg, w); yield return null; }
            if (w >= wideWaitCap && !Verify) { WideGiveUps++; LogEv("wide_forced_entry", t, null, seg); }
            WideWaitSum += w;
            if (w > 0f) Log?.Event(SimTime, "wide_segment_wait", t.Load.Id, TruckNo(t), "", "", "", t.Root.position.x, t.Root.position.z, t.Yaw, $"{seg} {w:0} s");
        }
        else
        {
            while (wideHold.TryGetValue(seg, out var wide) && wide != t && (w < wideWaitCap || Verify))
            { if (freshPending.Contains(t)) { LeaveWait(t, st); yield break; } if (ClearPending(t)) { yield return RunClear(t); continue; } stuck.Add(t); blockedBy[t] = wide; t.State = st + " · 폭 넓은 블록 지나가기 기다림"; w += dt; if (Verify && w >= deadlockSec) Deadlock(t, wide, "wide_segment " + seg, w); yield return WaitYield(t, wide, b); if (SegFix) nodeWait[t] = a; yield return null; }
            if (w > 0f) { SegmentWaits++; SegmentWaitSum += w; }
            if (w >= wideWaitCap && !Verify) { WideGiveUps++; LogEv("wide_forced_entry", t, null, seg); }
        }
        if (w > 0f) { stuck.Remove(t); blockedBy.Remove(t); t.State = st; }
        if (SegFix)
        {
            nodeWait.Remove(t);
            if (standHolder == t && standDropped && !standSegs.Contains(seg)) { standHolder = null; standDropped = false; }   // 실제로 옆 구간에 들어갈 때 다음 차 차례 (끝 노드에서 기다리는 동안은 아직 내 차례)
            if (segBack.ContainsKey(t)) { ReleaseWideHolds(t); yield break; }   // 물러났으면 구간에 들지 않음: Drive가 물러나기 전 자리로 돌아간 뒤 다시 들어옴
        }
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
        // SegFix: 뒤가 막혀 두 번 연속 못 물러났으면(0 m) 내가 또 물러나지 않고 상대에게 비켜 달라고 함
        //   같은 길을 가는 동안 10번까지 (2026-12-22: 제한이 없으면 무한히 주고받으며 1500일까지 돌았음 · 3번이면 모자라 교착. 끝없이 돌면 진행 감시가 건너뜀)
        if (SegFix && backFail.TryGetValue(t, out var nf) && nf >= 2 && !yielding.Contains(by) && !working.Contains(by)
            && (swapsOf.TryGetValue(t, out var sw) ? sw : 0) < 10)
        {
            backFail[t] = 0; yieldNow.Remove(t); swapsOf[t] = sw + 1;
            if (yieldNow.Add(by)) { BackoffSwaps++; LogEv("backoff_swap", t, by); }
            if (BackCheck) yieldFor[by] = t;   // 2026-12-22: 대신 비키는 차는 t가 지나갈 때까지 물러나 있음 (예전: 60초 뒤 돌아와 다시 마주침 → 692일 교착)
            return false;
        }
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
        LogEv("yield_request", t, by);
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
        LogEv("deadlock_backoff", t, other);
        Vector3 backStart = t.Root.position;
        if (StaticGuard)
        {
            if (!backLine.TryGetValue(t, out var bl) || Mathf.Abs(Mathf.DeltaAngle(bl.Yaw, t.Yaw)) >= 1f) backLine[t] = bl = new BackLine { Yaw = t.Yaw };
            bl.Pts.Add(backStart);   // 물러나기 전 자리 (돌 데가 없으면 이 줄을 되짚어 감)
        }
        if (Fixes || SegFix) back = BackAlongRoad(t, other, back);
        // 물러났는데도 상대가 여전히 나 때문에 막혀 있으면 더 물러남 (2026-12-15: 26 m 한 번으로는 못 비킬 때가 있었음.
        //   1차로 통로에서는 상대가 따라 들어오므로 통로를 빠져나갈 때까지. 8번 = 약 200 m)
        for (int round = 0; round < 8; round++)
        {
            float moved = 0f;
            while (moved < backOffDist && !ClearPending(t) && !freshPending.Contains(t))
            {
                float step = Mathf.Min(backOffDist - moved, emptySpeed * dt);
                if (step <= 0f) { yield return null; continue; }
                Vector3 np = t.Root.position + back * step;
                if (WouldHit(t, np, t.Yaw)) break;   // 뒤도 막힘
                if (BackCheck && ParkedBlocks(t, np, t.Yaw)) { BackBlockStops++; LogEv("backoff_block_stop", t, other, parkedHit != null ? parkedHit.Id : ""); break; }   // 2026-12-22: 놓인 블록 쪽으로는 안 물러남 → 못 물러나면 양보 넘김
                if (Fixes && drivable != null && drivable.Count > 0 && OutsideDist(new Vector2(np.x, np.z)) > 0f) break;   // Round3: 차 가운데가 길 밖으로 나가면 그만 (비스듬히 물러나다 18 m 나갔음)
                t.Root.position = np; moved += step;
                Metrics.Drive(t.Load != null, step); AddCarM(t, step);
                yield return null;
            }
            float w = 0f;
            bool more = false;
            bool holdFor = BackCheck && yieldFor.TryGetValue(t, out var hf) && hf == other;
            while (!ClearPending(t) && !freshPending.Contains(t) && w < (holdFor ? 600f : 60f) && (stuck.Contains(other) || w < 10f || (holdFor && StillComing(other, t))))
            {
                w += dt;
                if (w > 5f && moved > 1f && BlockedByMe(other, t)) { more = true; break; }   // 아직 나 때문 → 더 물러남
                yield return null;
            }
            if (!more) break;
        }
        yielding.Remove(t);
        yieldFor.Remove(t);
        if (SegFix)
        {
            Vector3 dv = t.Root.position - backStart; dv.y = 0f;
            if (dv.magnitude < 1f) backFail[t] = (backFail.TryGetValue(t, out var c) ? c : 0) + 1; else backFail.Remove(t);
        }
    }
    readonly Dictionary<SiteTransporter, int> backFail = new();
    readonly Dictionary<SiteTransporter, int> swapsOf = new();
    readonly Dictionary<SiteTransporter, SiteTransporter> yieldFor = new();   // 대신 비키는 차 → 지나가길 기다리는 차

    /// <summary>other가 아직 me 쪽으로 오는 중인가 (80 m 안이고 me 쪽을 보고 있음)</summary>
    static bool StillComing(SiteTransporter other, SiteTransporter me)
    {
        Vector3 v = me.Root.position - other.Root.position; v.y = 0f;
        if (v.magnitude > 80f) return false;
        Vector3 f = other.Root.forward; f.y = 0f;
        return Vector3.Dot(f.normalized, v.normalized) > 0.3f;
    }
    public int BackoffSwaps;

    /// <summary>야적장 칸 앞 자리 노드면 그 칸이 붙은 통로 (자리는 통로 노드 옆에 따로 있음)</summary>
    string StandLane(string node)
    {
        foreach (var st in spots) if (st != null && st.Node == node) return LaneOfStand(st);
        return null;
    }

    readonly Dictionary<SiteTransporter, string> laneOf = new();
    readonly Dictionary<SiteTransporter, Vector3> laneDir = new();
    public int LaneWaits { get; private set; }

    /// <summary>path[i]로 들어가는 방향 (통로를 따라가는 방향: 다음 노드도 같은 통로면 그쪽)</summary>
    static Vector3 LaneDirOf(List<string> path, int i)
    {
        var G = SiteRoutes.Graph;
        Vector3 a = G.World(path[i - 1]), b = G.World(path[i]);
        if (i + 1 < path.Count && LaneKeyOf(path[i + 1]) == LaneKeyOf(path[i])) { a = b; b = G.World(path[i + 1]); }
        var d = b - a; d.y = 0f;
        return d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.zero;
    }

    /// <summary>통로 lane 안에 나와 맞은편으로 가는(또는 서서 일하는) 다른 차가 있나</summary>
    bool OppositeInLane(SiteTransporter me, string lane, Vector3 myDir, out SiteTransporter occ)
    {
        occ = null;
        foreach (var kv in laneOf)
        {
            if (kv.Key == me || kv.Value != lane) continue;
            if (!laneDir.TryGetValue(kv.Key, out var od) || Vector3.Dot(od, myDir) < -0.5f) { occ = kv.Key; return true; }
        }
        return false;
    }

    /// <summary>
    /// Round3: 물러날 방향 = 지금 노드에서 나가는 길(이웃 노드 쪽) 중 상대와 가장 멀어지는 쪽 (길 위 · 2 m 앞이 비어 있을 때).
    /// 예전 방향(지난 점 쪽)은 꺾는 중이면 비스듬해 길 밖으로 나가거나 상대 쪽이라 거의 못 물러나 서로 자리만 바꾸며 멈췄음
    /// </summary>
    Vector3 BackAlongRoad(SiteTransporter t, SiteTransporter other, Vector3 fallback)
    {
        Vector3 pos = t.Root.position;
        Vector3 away = other != null ? pos - other.Root.position : -t.Root.forward; away.y = 0f;
        if (away.sqrMagnitude < 1e-4f) return fallback;
        away.Normalize();
        // 후보: 지난 노드와 지금 자리에서 가장 가까운 노드, 그 이웃 노드 쪽 (야적장 칸 자리는 막다른 곳이라 뺌).
        //   지난 노드(t.Node)는 물러난 뒤 낡아 이웃이 모두 상대 쪽일 수 있음
        var G = SiteRoutes.Graph;
        var cands = new List<Vector3> { fallback };
        string near = null; float nd = float.MaxValue;
        foreach (var kv in G.Pos) { float d2 = (kv.Value - new Vector2(pos.x, pos.z)).sqrMagnitude; if (d2 < nd) { nd = d2; near = kv.Key; } }
        foreach (var node in new[] { t.Node, near })
        {
            if (string.IsNullOrEmpty(node)) continue;
            if (StandLane(node) == null) cands.Add(G.World(node) - pos);
            foreach (var n in G.Neighbors(node)) if (StandLane(n) == null) cands.Add(G.World(n) - pos);
        }
        Vector3 best = fallback; float bestDot = 0.2f; bool found = false;
        foreach (var c0 in cands)
        {
            var c = c0; c.y = 0f;
            if (c.magnitude < 1f) continue;
            c.Normalize();
            float d = Vector3.Dot(c, away);
            if (d <= bestDot) continue;
            Vector3 np = pos + c * 2f;
            if (WouldHit(t, np, t.Yaw)) continue;
            if (BackCheck && ParkedBlocks(t, np, t.Yaw)) continue;
            if (drivable != null && drivable.Count > 0 && OutsideDist(new Vector2(np.x, np.z)) > 0f) continue;
            best = c; bestDot = d; found = true;
        }
        return found ? best : fallback;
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
            else if (Fixes && (inRoad || outRoad) && i + 1 < path.Count)
            {
                // Round3: 45° 넘게 꺾는 곳은 도로 가운데(노드)에서 돎. 오른쪽 차로 모서리(5 m 비킴)에서 돌면 22 m 차 모서리가 도로 밖으로 6.4 m 나갔음
                Vector3 di = p - G.World(path[i - 1]), dn = G.World(path[i + 1]) - p; di.y = 0f; dn.y = 0f;
                if (di.sqrMagnitude > 1e-4f && dn.sqrMagnitude > 1e-4f && Vector3.Angle(di, dn) >= 45f && drivable != null && drivable.Count > 0)
                {
                    // 차로 모서리와 도로 가운데 중 제자리 회전 때 덜 나가는 쪽 (오른쪽으로 꺾으면 차로 모서리가 나을 때가 있음)
                    float y0 = Mathf.Atan2(di.x, di.z) * Mathf.Rad2Deg, y1 = Mathf.Atan2(dn.x, dn.z) * Mathf.Rad2Deg;
                    if (TurnOut(t, p, y0, y1) < TurnOut(t, p + off * LaneOffset, y0, y1) - 0.1f) off = Vector3.zero;
                }
            }
            w.Add(p + off * LaneOffset);
        }
        return w;
    }

    /// <summary>경로를 따라 달린다: 꺾이면 제자리 회전, 반대 방향이면 후진. 앞이 막히면 기다린다</summary>
    IEnumerator Drive(SiteTransporter t, List<string> path)
    {
        if (path == null) yield break;
        DriveStarted(t);
        var wp = Waypoints(t, path);
        int reroutes = 0;
        float waitCarry = 0f;
        var retracePts = StaticGuard ? new HashSet<Vector3>() : null;   // 물러나기 전 자리로 되돌아가는 점 (돌지 않고 왔던 그대로)
        int asked = 0;   // 비켜 달라고 하거나 내가 물러난 횟수 (한 번 달리는 동안)   // 돌아가는 길로 바꿔도 기다린 시간은 이어 감 (2026-12-15: 0으로 되돌려 비켜 줄 차가 못 비키고 상대가 먼저 60초를 채웠음)
        for (int i = 1; i < path.Count; i++)
        {
            DriveNote(t, wp, path, i);
            if (FreshPath(t, ref path, ref wp, i)) { reroutes = 3; i = 0; continue; }   // 엉킴 풀기: 옛 우회로를 버리고 지금 자리에서 가장 짧은 길
            if (ClearPending(t)) yield return RunClear(t);   // 엉킴 풀기 (JamClear): 길 밖으로 비켰다가 같은 자리로 돌아와 이어 감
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
                DriveNote(t, wp, path, i);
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
            if (Fixes)
            {
                // Round3: 1차로 야드 통로에는 맞은편으로 가는 차가 있으면 들어가지 않고 앞에서 기다림 (통로 안에서 마주 보고 멈춘 교착)
                string lk2 = LaneKeyOf(path[i]);
                if (lk2 != null && lk2 != LaneKeyOf(path[i - 1]))
                {
                    Vector3 myDir = LaneDirOf(path, i);
                    string st2 = t.State;
                    float lw = 0f; bool logged = false;
                    while (OppositeInLane(t, lk2, myDir, out var occ))
                    {
                        if (!logged) { logged = true; LaneWaits++; LogEv("lane_wait", t, occ, $"{lk2} · {occ.Name} inside going the other way"); }
                        if (freshPending.Contains(t)) break;
                        if (ClearPending(t)) { yield return RunClear(t); continue; }
                        t.State = st2 + " · 1차로 통로 맞은편 차 기다림";
                        SiteTransporter blockedOne = null;
                        foreach (var o in rig.Transporters) if (o != t && BlockedByMe(o, t)) { blockedOne = o; break; }
                        if (blockedOne != null) { var bd = BackDir(t, wp, i); yield return BackOff(t, blockedOne, bd); }   // 나오는 차를 내가 막으면 비켜 줌
                        lw += dt;
                        if (lw > deadlockSec && Verify) { Deadlock(t, occ, "lane_wait", lw); }
                        yield return null;
                    }
                    t.State = st2;
                }
            }
            yield return EnterSegment(t, path[i - 1], path[i], path[path.Count - 1]);
            if (freshPending.Contains(t)) { i--; continue; }
            if (segBack.TryGetValue(t, out var backFrom))
            {
                segBack.Remove(t);
                wp.Insert(i, backFrom); path.Insert(i, path[i - 1]); retracePts?.Add(backFrom);   // 물러나기 전 자리로 먼저 돌아감 (그다음 구간 규칙을 다시 봄)
                i--; continue;
            }
            Vector3 target = wp[i];
            float waited = waitCarry;
            waitCarry = 0f;
            bool rerouted = false, retrace = false;
            Vector3 d = target - t.Root.position;
            d.y = 0f;
            if (d.magnitude > 0.01f)
            {
                float want = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                if (Fixes && t.Load != null) want = PreTurn(t, wp, i, want);
                // StaticGuard: 돌 쪽 · 각도를 미리 정함 (놓인 블록을 쓸지 않는 쪽). 다 막히면 기다리다 다른 길
                bool guardTurn = false, backPt = false; float turnSign = 0f, turnLeft = 0f;
                if (StaticGuard)
                {
                    bool back = backPt = retracePts.Remove(target);
                    float gw = 0f, gr = 0f; bool gl = false, unback = false;
                    while (!PlanTurn(t, target, want, back, out turnSign, out turnLeft))
                    {
                        if (freshPending.Contains(t)) { unback = true; break; }
                        if (ClearPending(t)) { yield return RunClear(t); unback = true; break; }
                        // 옆으로 물러난 자리라 돌 데가 없음 → 물러난 길을 그대로 되짚어 물러나기 전 자리로 (거기서 다시 돎)
                        if (backLine.TryGetValue(t, out var bl) && bl.Pts.Count > 0 && Mathf.Abs(Mathf.DeltaAngle(bl.Yaw, t.Yaw)) < 1f)
                        {
                            var bp = bl.Pts[bl.Pts.Count - 1];
                            if ((bp - t.Root.position).sqrMagnitude <= 1f) { bl.Pts.RemoveAt(bl.Pts.Count - 1); continue; }   // 이미 그 자리 → 더 앞 점
                            else
                            {
                                GuardUnback++; LogEv("static_guard_unback", t, null, $"{(parkedHit != null ? parkedHit.Id : "")} · back to ({bp.x:0.0}, {bp.z:0.0}) along the backoff line");
                                wp.Insert(i, bp); path.Insert(i, path[i - 1]); retracePts.Add(bp); unback = true; break;
                            }
                        }
                        stuck.Add(t); blockedBy[t] = null;
                        if (!gl) { gl = true; GuardStops++; LogEv("static_guard_turn", t, null, parkedHit != null ? parkedHit.Id : ""); }
                        gw += dt; gr += dt; GuardWaitSec += dt;
                        // 다른 길: 처음 3번은 12초마다 (기존 규칙), 그 뒤로는 60초마다 (돌 자리가 날 때까지 서 있지 않게)
                        if ((reroutes < 3 ? gr > rerouteAfter : gr > 60f) && TryReroute(t, ref path, ref wp, i, null)) { reroutes++; rerouted = true; break; }
                        if (gr > 60f) gr = 0f;
                        yield return null;
                    }
                    if (unback) { stuck.Remove(t); i--; continue; }
                    if (rerouted) { stuck.Remove(t); i = 0; continue; }
                    stuck.Remove(t);
                    guardTurn = true;
                }
                if (guardTurn || Mathf.Abs(Mathf.DeltaAngle(t.Yaw, want)) <= 135f)
                    while (guardTurn ? turnLeft > 0.3f : Mathf.Abs(Mathf.DeltaAngle(t.Yaw, want)) > 0.3f)
                    {
                        if (freshPending.Contains(t)) { retrace = true; break; }
                        if (ClearPending(t)) { yield return RunClear(t); if (backPt) retracePts?.Add(target); retrace = true; break; }
                        float ny = guardTurn ? t.Yaw + turnSign * Mathf.Min(turnLeft, Mathf.Max(turnSpeed * dt, 1f)) : Mathf.MoveTowardsAngle(t.Yaw, want, Mathf.Max(turnSpeed * dt, 1f));
                        if ((waited < blockTimeout || Verify) && WouldHitSweep(t, t.Root.position, t.Yaw, t.Root.position, ny))   // 돌면 옆 차와 부딪힘 → 기다림
                        {
                            var by = hitBy;
                            stuck.Add(t); blockedBy[t] = by;
                            if (MustBackOff(t, by, waited, ref asked))
                            {
                                var before = t.Root.position;
                                yield return BackOff(t, by, BackDir(t, wp, i));
                                if ((t.Root.position - before).sqrMagnitude > 1f) { wp.Insert(i, before); path.Insert(i, path[i - 1]); retracePts?.Add(before); retrace = true; break; }
                                waited = 0f; continue;
                            }
                            if (waited > rerouteAfter && reroutes < 3 && TryReroute(t, ref path, ref wp, i, by)) { reroutes++; rerouted = true; waitCarry = waited; break; }
                            waited = NextWait(t, by, waited);   // 골리앗 기다리는 차 · 반입대 차례 차 · 물러나는 차에 막힌 시간 (예전: 깎음, 검증 모드: 안 셈)
                            if (waited >= blockTimeout && AskToYield(t, by, ref waited, ref asked)) { yield return null; continue; }
                            if (waited >= blockTimeout && Verify) HoldInsteadOfPass(t, by, waited, "turn");
                            else if (waited >= blockTimeout) { TimeoutPasses++; LogEv("forced_pass", t, by, Why(t, by)); if (logOverlaps) Debug.Log($"[기다림 끝, 그냥 돔] {SimTime / 3600f:0.00}h {t.Name} {t.Node} (막은 차 {by?.Name} {by?.State}) {Why(t, by)}"); }
                            yield return null; continue;
                        }
                        if (guardTurn && GuardTurnHit(t, t.Root.position, t.Yaw, turnSign, Mathf.Min(turnLeft, turnSpeed * dt)))
                        {
                            // 도는 사이 블록이 놓였거나 지금 자세에서 다시 보니 걸림 → 지금 자세에서 돌 쪽을 다시 고름, 없으면 기다림
                            if (PlanTurn(t, target, want, false, out var s2, out var l2) && !(l2 > 0.3f && GuardTurnHit(t, t.Root.position, t.Yaw, s2, Mathf.Min(l2, turnSpeed * dt)))) { turnSign = s2; turnLeft = l2; continue; }
                            stuck.Add(t); blockedBy[t] = null; GuardWaitSec += dt; yield return null; continue;
                        }
                        stuck.Remove(t); holdLogged.Remove(t);
                        if (guardTurn) { float st = Mathf.Min(turnLeft, turnSpeed * dt); t.Yaw = t.Yaw + turnSign * st; turnLeft -= st; backLine.Remove(t); }
                        else t.Yaw = Mathf.MoveTowardsAngle(t.Yaw, want, turnSpeed * dt);
                        yield return null;
                    }
                if (rerouted) { i = 0; continue; }   // 새 길 처음부터 (i++ → 1)
                if (retrace) { i--; continue; }      // 물러나기 전 자리로 먼저 돌아감 (2026-12-15: 물러난 자리에서 다음 점으로 비스듬히 가로질러 대기 자리 차와 겹쳤음)
                float gWait = 0f; bool gLogged = false;
                while (true)
                {
                    if (freshPending.Contains(t)) { retrace = true; break; }
                        if (ClearPending(t)) { yield return RunClear(t); if (backPt) retracePts?.Add(target); retrace = true; break; }
                    Vector3 rest = target - t.Root.position;
                    rest.y = 0f;
                    float dist = rest.magnitude;
                    if (dist < 0.001f) break;
                    Vector3 dir = rest / dist;
                    float speed = t.Load != null ? loadedSpeed : emptySpeed;
                    float step = Mathf.Min(dist, speed * dt);
                    // 이번 프레임에 실제로 갈 자리로 검사 (배속이 크면 한 프레임에 10 m 넘게 감)
                    bool wait = Blocked(t, dir) || WouldHitSweep(t, t.Root.position, t.Yaw, t.Root.position + dir * Mathf.Max(step, Mathf.Min(dist, 1.5f)), t.Yaw);
                    if (wait && (waited < blockTimeout || Verify))
                    {
                        var by = hitBy;
                        stuck.Add(t); blockedBy[t] = by;
                        if (MustBackOff(t, by, waited, ref asked))
                        {
                            var before = t.Root.position;
                            yield return BackOff(t, by, BackDir(t, wp, i));
                            if ((t.Root.position - before).sqrMagnitude > 1f) { wp.Insert(i, before); path.Insert(i, path[i - 1]); retracePts?.Add(before); retrace = true; break; }
                            waited = 0f; continue;
                        }
                        if (waited > rerouteAfter && reroutes < 3 && TryReroute(t, ref path, ref wp, i, by)) { reroutes++; rerouted = true; waitCarry = waited; break; }
                        waited = NextWait(t, by, waited);
                        if (waited >= blockTimeout && AskToYield(t, by, ref waited, ref asked)) { yield return null; continue; }
                        if (waited >= blockTimeout && Verify) HoldInsteadOfPass(t, by, waited, "move");
                        else if (waited >= blockTimeout) { TimeoutPasses++; LogEv("forced_pass", t, by, Why(t, by)); if (logOverlaps) Debug.Log($"[기다림 끝, 그냥 감] {SimTime / 3600f:0.00}h {t.Name} {t.Node} → {path[i]} (막은 차 {by?.Name} {by?.State}) {Why(t, by)}"); }
                        yield return null; continue;
                    }
                    if (StaticGuard && GuardMoveHit(t, t.Root.position, t.Root.position + dir * step, t.Yaw))
                    {
                        // 주행 경로가 놓인 블록과 겹침 → 그 앞에서 멈춤. 빼 둔 블록이면 제자리로 돌아갈 때까지, 아니면 12초 뒤 다른 길
                        stuck.Add(t); blockedBy[t] = null;
                        if (!gLogged) { gLogged = true; GuardStops++; LogEv("static_guard_stop", t, null, parkedHit != null ? parkedHit.Id : ""); }
                        gWait += dt; GuardWaitSec += dt;
                        if (gWait > rerouteAfter && reroutes < 3 && TryReroute(t, ref path, ref wp, i, null)) { reroutes++; rerouted = true; break; }
                        yield return null; continue;
                    }
                    gWait = 0f; gLogged = false;
                    stuck.Remove(t); holdLogged.Remove(t);
                    t.Root.position += dir * step;
                    Metrics.Drive(t.Load != null, step); AddCarM(t, step);
                    if (t.Load != null) t.Load.CarryM += step;
                    yield return null;
                }
                if (rerouted) { i = 0; continue; }
                if (retrace) { i--; continue; }
            }
            t.Node = path[i];
            { var lk3 = LaneKeyOf(path[i]) ?? StandLane(path[i]); if (lk3 != null) { laneOf[t] = lk3; laneDir[t] = LaneDirOf(path, i); } else { laneOf.Remove(t); laneDir.Remove(t); } }
        }
        LeaveSegment(t);
        DriveEnded(t);
        backLine.Remove(t);
        if (SegFix) swapsOf.Remove(t);   // 길 하나 다 가면 맞바꿔 비키기 횟수 다시
        if (standHolder == t && standDropped && path[path.Count - 1] != peStandNode
            && !(SegFix && (path[path.Count - 1] == "R_" + peStandNode || path[path.Count - 1] == SiteRoutes.PeQueueRoad))) { standHolder = null; standDropped = false; }   // SegFix: 진입로 안(R_TR_PE · R_Q_PE)에서 끝난 길이면 아직 차례를 놓지 않음 (1차로 진입로에서 들어오는 차와 마주침)   // 반입대에서 나와 목적지에 닿음 (2차로 구간 없이 끝난 길)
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
        LogEv("reroute", t, by);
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

    // ── 차체 + 실린 블록 외곽 (2026-12-16 팀 답 4 · 5절): 위에서 본 사각형 여러 개. 블록은 짐칸에 붙어 차와 함께 움직임 ──
    struct Box { public Vector2 C, F; public float HL, HW; }   // 가운데 · 앞 방향(길이 축) · 반 길이 · 반 폭
    readonly List<Box> boxA = new(), boxB = new(), boxC = new();

    /// <summary>차 t가 (p, f) 자세일 때의 사각형들: 차체, 그리고 실린 블록 (짐칸 기준 상대 위치 · 방향 그대로)</summary>
    void BoxesOf(SiteTransporter t, Vector2 p, Vector2 f, List<Box> list)
    {
        list.Clear();
        f.Normalize();
        list.Add(new Box { C = p, F = f, HL = CarLength / 2f, HW = CarWidth / 2f });
        var b = t.Load;
        if (b == null || !loadAwareCollision || b.Go == null) return;
        Vector3 lp = t.Root.InverseTransformPoint(b.T.position), lf = t.Root.InverseTransformDirection(b.T.forward);
        Vector2 r = new(f.y, -f.x);
        Vector2 bf = r * lf.x + f * lf.z;
        if (bf.sqrMagnitude < 1e-6f) bf = f;
        list.Add(new Box { C = p + r * lp.x + f * lp.z, F = bf.normalized, HL = LengthOf(b) / 2f, HW = WidthOf(b) / 2f });   // 블록 길이 = 로컬 z
    }

    void BoxesNow(SiteTransporter t, List<Box> list) =>
        BoxesOf(t, new Vector2(t.Root.position.x, t.Root.position.z), new Vector2(t.Root.forward.x, t.Root.forward.z), list);

    static bool BoxOverlap(in Box a, in Box b, float margin)
    {
        Vector2 ra = new(a.F.y, -a.F.x), rb = new(b.F.y, -b.F.x);
        float al = a.HL + margin, aw = a.HW + margin;   // 여유는 한쪽에만 (두 사각형 사이 margin)
        Vector2 d = b.C - a.C;
        // 2026-12-22 실행 시간: 두 사각형의 외접원 반지름 합(≤ 반길이 + 반폭)보다 멀면 겹칠 수 없음 → 바로 아님 (판정은 같음).
        //   축 4개를 배열로 만들던 것도 없앰 (호출마다 할당 → GC)
        float reach = al + aw + b.HL + b.HW;
        if (d.sqrMagnitude > reach * reach) return false;
        return !SepAxis(a.F, d, a.F, ra, al, aw, b.F, rb, b.HL, b.HW) && !SepAxis(ra, d, a.F, ra, al, aw, b.F, rb, b.HL, b.HW)
            && !SepAxis(b.F, d, a.F, ra, al, aw, b.F, rb, b.HL, b.HW) && !SepAxis(rb, d, a.F, ra, al, aw, b.F, rb, b.HL, b.HW);
    }

    static bool SepAxis(Vector2 ax, Vector2 d, Vector2 af, Vector2 ra, float al, float aw, Vector2 bf, Vector2 rb, float bl, float bw)
    {
        float dist = Mathf.Abs(Vector2.Dot(d, ax));
        float ea = al * Mathf.Abs(Vector2.Dot(af, ax)) + aw * Mathf.Abs(Vector2.Dot(ra, ax));
        float eb = bl * Mathf.Abs(Vector2.Dot(bf, ax)) + bw * Mathf.Abs(Vector2.Dot(rb, ax));
        return dist > ea + eb;
    }

    static bool AnyOverlap(List<Box> a, List<Box> b, float margin)
    {
        foreach (var x in a) foreach (var y in b) if (BoxOverlap(x, y, margin)) return true;
        return false;
    }

    static void Corners(in Box b, List<Vector2> into)
    {
        Vector2 r = new(b.F.y, -b.F.x);
        into.Add(b.C + b.F * b.HL + r * b.HW); into.Add(b.C + b.F * b.HL - r * b.HW);
        into.Add(b.C - b.F * b.HL + r * b.HW); into.Add(b.C - b.F * b.HL - r * b.HW);
    }

    public int StaticHits { get; private set; }
    public int RoadDepartures { get; private set; }
    readonly HashSet<(int, SiteBlock)> staticHit = new();
    readonly HashSet<int> offRoad = new();

    void CheckOverlaps()
    {
        var ts = rig.Transporters;
        for (int i = 0; i < ts.Count; i++)
        {
            BoxesNow(ts[i], boxA);
            for (int j = i + 1; j < ts.Count; j++)
            {
                int key = i * 16 + j;
                BoxesNow(ts[j], boxB);
                bool now = AnyOverlap(boxA, boxB, 0f);
                if (now && overlapping.Add(key))
                {
                    OverlapEvents++;
                    Log?.Event(SimTime, "collision", ts[i].Load != null ? ts[i].Load.Id : "", (i + 1).ToString(), "truck" + (j + 1) + (ts[j].Load != null ? ":" + ts[j].Load.Id : ""),
                        "", "", ts[i].Root.position.x, ts[i].Root.position.z, ts[i].Yaw,
                        $"{ts[i].State} / {ts[j].State} · other at ({ts[j].Root.position.x:0.0}, {ts[j].Root.position.z:0.0}) yaw {ts[j].Yaw:0} · {AreaKindAt(ts[i].Root.position)}");
                    if (logOverlaps) Debug.Log($"[겹침] {SimTime / 3600f:0.00}h {ts[i].Name}({ts[i].State}, {ts[i].Node}) ↔ {ts[j].Name}({ts[j].State}, {ts[j].Node})");
                }
                else if (!now) overlapping.Remove(key);
            }
            if (loadAwareCollision) SweepChecks(i, ts[i]);
        }
    }

    // ── 지난 검사 뒤 자세 → 지금 자세 사이를 2 m · 5°마다 나눠 적치물 · 도로 검사 (2026-12-16 Round2 2 · 3번: 한 걸음에 60°씩 돌아 중간 자세를 건너뛰었음) ──
    readonly Dictionary<int, (Vector2 p, float yaw)> lastPose = new();
    readonly HashSet<SiteBlock> sweepHits = new();

    void SweepChecks(int i, SiteTransporter t)
    {
        Vector2 p1 = new(t.Root.position.x, t.Root.position.z);
        float y1 = t.Yaw;
        if (!lastPose.TryGetValue(i, out var a)) a = (p1, y1);
        lastPose[i] = (p1, y1);
        float dYaw = Mathf.Abs(Mathf.DeltaAngle(a.yaw, y1));
        int n = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(Vector2.Distance(a.p, p1) / 2f, dYaw / 5f)), 1, 64);
        var hits = sweepHits; hits.Clear();   // 2026-12-22: 걸음마다 새로 만들던 것을 다시 씀 (StaticEpisodes는 이번 걸음에만 씀)
        hitDepth.Clear();
        float worst = 0f; Vector2 worstC = default; float worstYaw = y1;
        for (int k = 1; k <= n; k++)
        {
            float s = k / (float)n;
            float yy = Mathf.LerpAngle(a.yaw, y1, s) * Mathf.Deg2Rad;
            BoxesOf(t, Vector2.Lerp(a.p, p1, s), new Vector2(Mathf.Sin(yy), Mathf.Cos(yy)), boxA);
            StaticAt(t, hits);
            float o = OutsideAt(out var c);
            if (o > worst) { worst = o; worstC = c; worstYaw = yy * Mathf.Rad2Deg; }
        }
        BoxesNow(t, boxA);   // 다음 검사(차끼리)는 지금 자세
        StaticEpisodes(i, t, hits, a.p, a.yaw);
        RoadEpisode(i, t, worst, worstC, a.yaw, worstYaw);
    }

    // ── 적치물 겹침: 차마다 · 블록마다 겹치는 동안 한 번 (높이 · 작업 단계 · 장소 함께) ──
    readonly Dictionary<(int, SiteBlock), float> staticSince = new();
    readonly Dictionary<SiteBlock, float> hitDepth = new();

    void StaticAt(SiteTransporter t, HashSet<SiteBlock> hits)
    {
        for (int k = 0; k < slotBlock.Count; k++)
        {
            var pb = slotBlock[k];
            if (pb == null || pb == t.Load || pb.Go == null || slotTaken[k]) continue;
            var bpos = pb.T.position;
            if (bpos.y > SiteSupports.KeelTop + 0.3f) continue;   // 골리앗이 들고 있는 블록 (차 위 높이)
            // 2026-12-22 실행 시간: 차 가운데에서 60 m 밖 블록은 겹칠 수 없음 (차 + 실린 블록 + 놓인 블록 반대각선 합 < 40 m) → 상자 만들기 전에 건너뜀
            if (boxA.Count > 0) { float ddx = bpos.x - boxA[0].C.x, ddz = bpos.z - boxA[0].C.y; if (ddx * ddx + ddz * ddz > 3600f) continue; }
            var c = BlockBox(pb);
            foreach (var x in boxA)
                if (BoxOverlap(x, c, 0f))
                {
                    hits.Add(pb);
                    float d = Penetration(pb);
                    if (!hitDepth.TryGetValue(pb, out var o) || d > o) hitDepth[pb] = d;
                    break;
                }
        }
    }

    Box BlockBox(SiteBlock pb) =>
        new() { C = new Vector2(pb.T.position.x, pb.T.position.z), F = new Vector2(pb.T.forward.x, pb.T.forward.z).normalized, HL = LengthOf(pb) / 2f, HW = WidthOf(pb) / 2f };

    void StaticEpisodes(int i, SiteTransporter t, HashSet<SiteBlock> hits, Vector2 prevP, float prevYaw)
    {
        foreach (var pb in hits)
        {
            var key = (i, pb);
            if (staticSince.ContainsKey(key)) continue;
            staticSince[key] = SimTime;
            StaticHits++;
            int k = slotBlock.IndexOf(pb);
            string yard = k >= 0 && spots[k] != null ? ShipyardSiteLayout.YardCodeOfSlot(spots[k].Name) : "";
            var pi = InfoOf(pb);
            float pbBottom = pb.T.position.y, pbTop = pbBottom + (pi != null ? pi.HeightM : 0f);
            // 2026-12-22 v0.6 검토 3 · 4번: 짐칸 윗면 = DeckTop (명세 9장 1.4 ~ 2.0 m). 예전엔 짐칸 오브젝트 높이(올린 양 0 / 0.6 m)를 적었음
            float deck = t.DeckTop;
            var li = t.Load != null ? InfoOf(t.Load) : null;
            float loadTop = t.Load != null ? deck + (li != null ? li.HeightM : 0f) : deck;
            bool bodyV = deck > pbBottom, loadV = t.Load != null && deck < pbTop && loadTop > pbBottom;
            bool vertical = bodyV || loadV;   // 차체(땅 ~ 짐칸 윗면) 또는 실린 블록(짐칸 윗면 ~ 블록 윗면)이 놓인 블록 높이 범위와 겹침
            bool aside = t.State != null && t.State.Contains("빼는 중");
            string stage = aside ? "relocation_aside" : t.Load != null ? "loaded_drive" : t.State != null && t.State.Contains("골리앗") ? "goliath_wait" : "empty_drive";
            float depth = hitDepth.TryGetValue(pb, out var hd) ? hd : 0f;
            string where = AreaKindAt(t.Root.position);
            // 2026-12-22 팀 검증 요청 3절: 차체·화물 구분, 움직이던 중인지, 직전 자세, 판정 사유
            var pbox = BlockBox(pb);
            bool bodyHit = boxA.Count > 0 && BoxOverlap(boxA[0], pbox, 0f), loadHit = boxA.Count > 1 && BoxOverlap(boxA[1], pbox, 0f);
            string part = bodyHit && loadHit ? "body+load" : bodyHit ? "body" : loadHit ? "load" : "sweep_only";
            bool moving = (prevP - new Vector2(t.Root.position.x, t.Root.position.z)).sqrMagnitude > 1e-4f || Mathf.Abs(Mathf.DeltaAngle(prevYaw, t.Yaw)) > 0.01f;
            string why = loadHit && loadV ? "load_vs_block_height" : bodyHit && bodyV ? $"body_vs_block_height (deck top {deck:0.0} m > block bottom {pbBottom:0.0} m)" : vertical ? "sweep_height_overlap" : "plan_only_under_block (deck below block bottom)";
            Log?.Event(SimTime, "static_hit", t.Load != null ? t.Load.Id : "", (i + 1).ToString(), pb.Id, yard, "",
                t.Root.position.x, t.Root.position.z, t.Yaw, $"{stage} · {where} · depth {depth:0.0} m · vertical {(vertical ? "overlap" : "clear")} · {t.State}");
            Log?.Extra("static_hits.csv", "run_id,time_s,truck,load_id,load_l,load_w,load_h,parked_id,parked_yard,parked_x,parked_z,parked_bottom_y,parked_top_y,deck_y,load_top_y,vertical_overlap,depth_m,stage,area,car_x,car_z,car_yaw,state,hit_part,moving,prev_x,prev_z,prev_yaw,parked_l,parked_w,parked_yaw,parked_seated,reason",
                Log.RunId, SiteRunLog.F(SimTime), (i + 1).ToString(), t.Load != null ? t.Load.Id : "",
                t.Load != null ? SiteRunLog.F(LengthOf(t.Load)) : "", t.Load != null ? SiteRunLog.F(WidthOf(t.Load)) : "", li != null ? SiteRunLog.F(li.HeightM) : "",
                pb.Id, yard, SiteRunLog.F(pb.T.position.x), SiteRunLog.F(pb.T.position.z), SiteRunLog.F(pbBottom), SiteRunLog.F(pbTop),
                SiteRunLog.F(deck), SiteRunLog.F(loadTop), vertical ? "1" : "0", SiteRunLog.F(depth), stage, where,
                SiteRunLog.F(t.Root.position.x), SiteRunLog.F(t.Root.position.z), SiteRunLog.F(t.Yaw), t.State ?? "",
                part, moving ? "1" : "0", SiteRunLog.F(prevP.x), SiteRunLog.F(prevP.y), SiteRunLog.F(prevYaw),
                SiteRunLog.F(LengthOf(pb)), SiteRunLog.F(WidthOf(pb)), SiteRunLog.F(pb.T.eulerAngles.y), k >= 0 ? "1" : "0", why);
        }
        var gone = new List<(int, SiteBlock)>();
        foreach (var kv in staticSince) if (kv.Key.Item1 == i && !hits.Contains(kv.Key.Item2)) gone.Add(kv.Key);
        foreach (var g in gone) staticSince.Remove(g);
    }

    /// <summary>boxA(지금 검사 자세)가 놓인 블록 안으로 들어간 깊이 m (분리축 중 가장 얕은 겹침)</summary>
    float Penetration(SiteBlock pb)
    {
        var c = BlockBox(pb);
        float best = 0f;
        foreach (var a in boxA)
        {
            float m = float.MaxValue;
            Vector2 ra = new(a.F.y, -a.F.x), rc = new(c.F.y, -c.F.x);
            foreach (var ax in new[] { a.F, ra, c.F, rc })
            {
                float dist = Mathf.Abs(Vector2.Dot(c.C - a.C, ax));
                float ea = a.HL * Mathf.Abs(Vector2.Dot(a.F, ax)) + a.HW * Mathf.Abs(Vector2.Dot(ra, ax));
                float ec = c.HL * Mathf.Abs(Vector2.Dot(c.F, ax)) + c.HW * Mathf.Abs(Vector2.Dot(rc, ax));
                m = Mathf.Min(m, ea + ec - dist);
            }
            best = Mathf.Max(best, m);
        }
        return best;
    }

    // 다닐 수 있는 곳 = 길 그래프의 구간마다 폭(도로 20 m · 야적장 통로 15 / 20 m)을 준 띠 + 공장 건물 안 + 대기 자리. 20 m 칸 격자로 찾음
    Dictionary<long, List<Box>> drivable;
    const float DriveCell = 20f;
    static long CellKey(int x, int z) => ((long)x << 32) ^ (uint)z;

    void BuildDrivable()
    {
        drivable = new Dictionary<long, List<Box>>();
        var G = SiteRoutes.Graph;
        var seen = new HashSet<string>();
        foreach (var a in G.Pos.Keys)
            foreach (var b in G.Neighbors(a))
            {
                if (!G.Pos.ContainsKey(b) || !seen.Add(string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a)) continue;
                Vector2 pa = G.Pos[a], pb = G.Pos[b];
                float len = Vector2.Distance(pa, pb);
                if (len < 0.01f) continue;
                string lane = LaneKeyOf(a) ?? LaneKeyOf(b);
                float half = lane != null ? LaneWidthOf(a, b) / 2f : ShipyardSiteLayout.RoadWidth / 2f;
                var box = new Box { C = (pa + pb) / 2f, F = (pb - pa) / len, HL = len / 2f + half, HW = half };   // 끝은 폭 절반만큼 늘려 교차점을 덮음
                AddDrivable(box);
            }
        foreach (var st in ShipyardSiteLayout.Stations)
            if (st.Kind == SiteKind.Building)
                AddDrivable(new Box { C = st.Area.center, F = Vector2.up, HL = st.Area.height / 2f, HW = st.Area.width / 2f });
        foreach (var pk in SiteRoutes.Parking)   // 트랜스포터 대기 자리 (도로 밖 주차 칸): 차 길이 + 여유
            if (G.Pos.TryGetValue(pk, out var pp)) AddDrivable(new Box { C = pp, F = Vector2.up, HL = CarLength / 2f + 2f, HW = CarLength / 2f + 2f });
    }

    float LaneWidthOf(string a, string b)
    {
        var G = SiteRoutes.Graph;
        Vector2 m = (G.Pos[a] + G.Pos[b]) / 2f;
        foreach (var st in ShipyardSiteLayout.Stations) if (st.Role == SiteRole.Yard && st.Area.Contains(m)) return st.YardAisleWidth;
        return ShipyardSiteLayout.RoadWidth;
    }

    void AddDrivable(Box b)
    {
        float ext = b.HL + b.HW;
        int x0 = Mathf.FloorToInt((b.C.x - ext) / DriveCell), x1 = Mathf.FloorToInt((b.C.x + ext) / DriveCell);
        int z0 = Mathf.FloorToInt((b.C.y - ext) / DriveCell), z1 = Mathf.FloorToInt((b.C.y + ext) / DriveCell);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
            {
                long k = CellKey(x, z);
                if (!drivable.TryGetValue(k, out var l)) drivable[k] = l = new List<Box>();
                l.Add(b);
            }
    }

    /// <summary>점 p가 다닐 수 있는 곳 밖으로 나간 거리 m (안이면 0). 가까운 칸 3 × 3만 봄 (그 밖이면 20 m 이상으로 봄)</summary>
    float OutsideDist(Vector2 p)
    {
        int cx = Mathf.FloorToInt(p.x / DriveCell), cz = Mathf.FloorToInt(p.y / DriveCell);
        float best = DriveCell;
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!drivable.TryGetValue(CellKey(cx + dx, cz + dz), out var l)) continue;
                foreach (var b in l)
                {
                    Vector2 d = p - b.C, r = new(b.F.y, -b.F.x);
                    float ox = Mathf.Max(0f, Mathf.Abs(Vector2.Dot(d, b.F)) - b.HL - 0.05f), oz = Mathf.Max(0f, Mathf.Abs(Vector2.Dot(d, r)) - b.HW - 0.05f);
                    float o = Mathf.Sqrt(ox * ox + oz * oz);
                    if (o < best) { best = o; if (o <= 0f) return 0f; }
                }
            }
        return best;
    }

    readonly List<Vector2> corners = new();
    readonly List<Box> turnBoxes = new();
    readonly List<Vector2> turnCorners = new();

    /// <summary>(pos)에서 yaw0 → yaw1로 제자리에서 돌 때 차체 · 실린 블록 모서리가 갈 수 있는 곳 밖으로 가장 멀리 나가는 거리 (5°마다)</summary>
    float TurnOut(SiteTransporter t, Vector3 pos, float yaw0, float yaw1)
    {
        float d = Mathf.DeltaAngle(yaw0, yaw1);
        if (Mathf.Abs(d) > 135f) yaw1 = yaw1 + 180f;   // 반대 방향이면 후진 (돌지 않음)
        int n = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(Mathf.DeltaAngle(yaw0, yaw1)) / 5f));
        float worst = 0f;
        for (int s = 0; s <= n; s++)
        {
            float r = Mathf.LerpAngle(yaw0, yaw1, s / (float)n) * Mathf.Deg2Rad;
            BoxesOf(t, new Vector2(pos.x, pos.z), new Vector2(Mathf.Sin(r), Mathf.Cos(r)), turnBoxes);
            turnCorners.Clear();
            foreach (var b in turnBoxes) Corners(b, turnCorners);
            foreach (var c in turnCorners) worst = Mathf.Max(worst, OutsideDist(c));
        }
        return worst;
    }

    /// <summary>boxA 모서리 중 가장 멀리 나간 거리와 그 모서리</summary>
    float OutsideAt(out Vector2 worstCorner)
    {
        if (drivable == null) BuildDrivable();
        corners.Clear();
        foreach (var b in boxA) Corners(b, corners);
        float worst = 0f; worstCorner = default;
        foreach (var c in corners) { float o = OutsideDist(c); if (o > worst) { worst = o; worstCorner = c; } }
        return worst;
    }

    // ── 도로 이탈 사건 (Round2 3번): 차마다 연속으로 밖에 나가 있는 동안을 한 사건으로 묶음 ──
    class RoadEp { public float Start, Max, Yaw0, YawMax; public Vector2 Corner, Pos0; public bool Loaded, Home; public string Kind, State, Load; public int Samples; }
    readonly Dictionary<int, RoadEp> roadEp = new();
    public int RoadEpisodes { get; private set; }
    public float RoadMaxOut { get; private set; }
    const float RoadTol = 0.1f;   // 이만큼 이하는 무시 (반올림)

    void RoadEpisode(int i, SiteTransporter t, float worst, Vector2 corner, float yawFrom, float yawAtWorst)
    {
        roadEp.TryGetValue(i, out var ep);
        if (worst > RoadTol)
        {
            RoadDepartures++;   // 예전처럼 검사 횟수도 셈
            if (ep == null)
            {
                roadEp[i] = ep = new RoadEp
                {
                    Start = SimTime, Yaw0 = yawFrom, Pos0 = new Vector2(t.Root.position.x, t.Root.position.z), Loaded = t.Load != null, Load = t.Load != null ? t.Load.Id : "",
                    Home = !t.Busy && t.Node == t.Home, Kind = AreaKindAt(t.Root.position), State = t.State,
                };
            }
            ep.Samples++;
            if (t.Load != null) { ep.Loaded = true; ep.Load = t.Load.Id; }
            if (worst > ep.Max) { ep.Max = worst; ep.Corner = corner; ep.YawMax = yawAtWorst; }
            return;
        }
        if (ep == null) return;
        roadEp.Remove(i);
        RoadEpisodes++;
        RoadMaxOut = Mathf.Max(RoadMaxOut, ep.Max);
        string kind = ep.Home ? "parking_before_start" : ep.Kind;
        Log?.Event(SimTime, "road_departure", ep.Load, (i + 1).ToString(), "", "", "", ep.Pos0.x, ep.Pos0.y, ep.Yaw0,
            $"{kind} · {SimTime - ep.Start:0} s · max {ep.Max:0.0} m at ({ep.Corner.x:0.0}, {ep.Corner.y:0.0}) · yaw {ep.Yaw0:0}→{t.Yaw:0} · {(ep.Loaded ? "loaded" : "empty")} · {ep.State}");
        Log?.Extra("road_departures.csv", "run_id,truck,start_s,end_s,duration_s,area_kind,loaded,load_id,max_out_m,corner_x,corner_z,yaw_start,yaw_at_max,yaw_end,start_x,start_z,samples,state",
            Log.RunId, (i + 1).ToString(), SiteRunLog.F(ep.Start), SiteRunLog.F(SimTime), SiteRunLog.F(SimTime - ep.Start), kind, ep.Loaded ? "1" : "0", ep.Load,
            SiteRunLog.F(ep.Max), SiteRunLog.F(ep.Corner.x), SiteRunLog.F(ep.Corner.y), SiteRunLog.F(ep.Yaw0), SiteRunLog.F(ep.YawMax), SiteRunLog.F(t.Yaw),
            SiteRunLog.F(ep.Pos0.x), SiteRunLog.F(ep.Pos0.y), ep.Samples.ToString(), ep.State ?? "");
    }

    /// <summary>
    /// 장소 종류: 가장 가까운 길 노드로 나눔. parking (대기 자리) · yard_aisle (야적장 통로) · intersection (2차로 갈래 3개 이상) ·
    /// access (1차로 진입로: 도장 셀 · 반출대 · 반입대 …) · road (2차로) · building (공장 안). 야적장이면 코드 붙임 (E2 …)
    /// </summary>
    string AreaKindAt(Vector3 w)
    {
        var G = SiteRoutes.Graph;
        Vector2 p = new(w.x, w.z);
        string best = null; float bd = float.MaxValue;
        foreach (var kv in G.Pos) { float d = (kv.Value - p).sqrMagnitude; if (d < bd) { bd = d; best = kv.Key; } }
        string kind;
        if (best == null) kind = "unknown";
        else if (System.Array.IndexOf(SiteRoutes.Parking, best) >= 0) kind = "parking";
        else if (LaneKeyOf(best) != null) kind = "yard_aisle";
        else
        {
            int two = 0, one = 0;
            foreach (var n in G.Neighbors(best)) { if (SiteRoutes.IsTwoLane(best, n) || SiteRoutes.IsTwoLane(n, best)) two++; else one++; }
            kind = two >= 3 ? "intersection" : one > 0 ? "access" : "road";
        }
        foreach (var st in ShipyardSiteLayout.Stations)
            if (st.Area.Contains(p)) { kind += st.Kind == SiteKind.Building ? $"@{st.Code}(building)" : $"@{st.Code}"; break; }
        return kind + (best != null ? $"[{best}]" : "");
    }

    /// <summary>검증 시험 (staticStop): 갈 자세에서 차체 · 실린 블록이 놓인 블록과 겹치면 true (지금 이미 겹친 블록은 뺌)</summary>
    /// <summary>
    /// Round3 (pre_turn): 블록을 실은 차가 제자리에서 돌다가 놓인 블록과 겹치면 돌지 않고 옆으로 감 (트랜스포터 게걸음).
    ///  1) 다음 점(wp[i])에서 돌 때 겹치고, 지금 자리에서 미리 돌면 안 겹치면 → 여기서 다음 방향으로 돌고 wp[i]까지 옆으로
    ///  2) 지금 자리에서 돌 때 겹치면 → 돌지 않고 지금 방향 그대로 옆으로 (가는 길도 안 겹칠 때만)
    /// 돌려줄 값 = 지금 돌 방향 (달리는 방향은 늘 다음 점 쪽)
    /// </summary>
    float PreTurn(SiteTransporter t, List<Vector3> wp, int i, float want)
    {
        Vector3 here = t.Root.position;
        if (i + 1 < wp.Count)
        {
            Vector3 dn = wp[i + 1] - wp[i]; dn.y = 0f;
            if (dn.magnitude > 0.01f)
            {
                float next = Mathf.Atan2(dn.x, dn.z) * Mathf.Rad2Deg;
                if (Mathf.Abs(Mathf.DeltaAngle(want, next)) > 1f && Mathf.Abs(Mathf.DeltaAngle(want, next)) <= 135f
                    && ParkedSweep(t, wp[i], wp[i], want, next) && !ParkedSweep(t, here, here, t.Yaw, next) && !ParkedSweep(t, here, wp[i], next, next))
                {
                    PreTurns++;
                    Log?.Event(SimTime, "pre_turn", t.Load.Id, TruckNo(t), parkedHit?.Id ?? "", x: here.x, z: here.z, yaw: next, reason: $"turn here {t.Yaw:0}→{next:0}, side move to next point ({AreaKindAt(wp[i])}) · turning there would hit {parkedHit?.Id}");
                    return next;
                }
            }
        }
        if (Mathf.Abs(Mathf.DeltaAngle(t.Yaw, want)) > 1f && Mathf.Abs(Mathf.DeltaAngle(t.Yaw, want)) <= 135f && ParkedSweep(t, here, here, t.Yaw, want))
        {
            var hit = parkedHit;
            if (!ParkedSweep(t, here, wp[i], t.Yaw, t.Yaw))
            {
                PreTurns++;
                Log?.Event(SimTime, "pre_turn", t.Load.Id, TruckNo(t), hit?.Id ?? "", x: here.x, z: here.z, yaw: t.Yaw, reason: $"no turn {t.Yaw:0}→{want:0} here ({AreaKindAt(here)}), side move · turning would hit {hit?.Id}");
                return t.Yaw;
            }
        }
        return want;
    }
    public int PreTurns { get; private set; }

    // ── StaticGuard (2026-12-22 v0.6 검토 1 · 2번): 회전 범위 · 주행 경로를 놓인 블록과 미리 대조 ──
    //   차체는 땅 ~ 짐칸 윗면(1.4 ~ 2.0 m)이고 적치장 블록 밑면은 반목 위 1.0 m라, 위에서 본 사각형이 겹치면 실제 간섭 (밑으로 못 지나감).
    //   여유 0.3 m (차끼리와 같음), 회전 2° · 주행 1 m마다. 지금 이미 겹친 블록은 빼서 빠져나올 수 있게
    const float GuardMargin = 0.3f;
    class BackLine { public float Yaw; public readonly List<Vector3> Pts = new(); }
    readonly Dictionary<SiteTransporter, BackLine> backLine = new();
    public int GuardUnback;
    readonly List<Box> boxG0 = new(), boxG1 = new();

    bool GuardPose(SiteTransporter t, Vector3 p, float yaw)
    {
        float r = yaw * Mathf.Deg2Rad;
        BoxesOf(t, new Vector2(p.x, p.z), new Vector2(Mathf.Sin(r), Mathf.Cos(r)), boxG1);
        for (int k = 0; k < slotBlock.Count; k++)
        {
            var pb = slotBlock[k];
            if (pb == null || pb == t.Load || pb.Go == null || slotTaken[k]) continue;
            var bpos = pb.T.position;
            if (bpos.y > SiteSupports.KeelTop + 0.3f) continue;   // 골리앗이 들고 있는 블록
            float ddx = bpos.x - p.x, ddz = bpos.z - p.z; if (ddx * ddx + ddz * ddz > 3600f) continue;
            var c = BlockBox(pb);
            bool hit = false;
            foreach (var x in boxG1) if (BoxOverlap(x, c, GuardMargin)) { hit = true; break; }
            if (!hit) continue;
            bool now = false;
            foreach (var x in boxG0) if (BoxOverlap(x, c, GuardMargin)) { now = true; break; }
            if (!now) { parkedHit = pb; return true; }
        }
        return false;
    }

    /// <summary>지금 자리 p에서 yaw0부터 sign 쪽으로 amount°만큼 돌 때 놓인 블록을 새로 쓸고 지나가나</summary>
    bool GuardTurnHit(SiteTransporter t, Vector3 p, float yaw0, float sign, float amount)
    {
        BoxesNow(t, boxG0);
        int n = Mathf.Max(1, Mathf.CeilToInt(amount / 2f));
        for (int k = 1; k <= n; k++) if (GuardPose(t, p, yaw0 + sign * amount * k / n)) return true;
        return false;
    }

    /// <summary>yaw 그대로 p0 → p1 갈 때 놓인 블록과 새로 겹치나</summary>
    bool GuardMoveHit(SiteTransporter t, Vector3 p0, Vector3 p1, float yaw)
    {
        BoxesNow(t, boxG0);
        int n = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(p0, p1)));
        for (int k = 1; k <= n; k++) if (GuardPose(t, Vector3.Lerp(p0, p1, k / (float)n), yaw)) return true;
        return false;
    }

    /// <summary>
    /// StaticGuard: 다음 점 target으로 가기 전 돌 쪽(sign) · 각도(left)를 고름. 달리는 방향(want)이나 그 반대(뒤로 가기) 중 차 축이 길과 나란한 쪽,
    /// 짧게 도는 쪽부터 반대로 도는 쪽까지 놓인 블록을 쓸지 않는 첫 번째. 되돌아가는 점(back)은 돌지 않음(물러날 때 그대로라 쓸고 온 자리).
    /// 다 막히면 45° 안으로 비스듬한 채 가는 길이 비었을 때만 그대로 감(마지막 수단), 그것도 막히면 false (기다림)
    /// </summary>
    bool PlanTurn(SiteTransporter t, Vector3 target, float want, bool back, out float sign, out float left)
    {
        sign = 0f; left = 0f;
        if (back) { GuardNoTurn++; return true; }
        Vector3 p = t.Root.position; float y = t.Yaw;
        // 옆으로 물러난 줄 위(차 방향 그대로)이고 다음 점이 그 줄과 나란하면 돌지 않고 줄을 따라 감 (물러날 때 쓸고 온 자리)
        if (backLine.TryGetValue(t, out var bl) && bl.Pts.Count > 0 && Mathf.Abs(Mathf.DeltaAngle(bl.Yaw, y)) < 1f)
        {
            Vector3 ln = p - bl.Pts[0], tg = target - p; ln.y = 0f; tg.y = 0f;
            if (ln.magnitude > 1f && tg.magnitude > 0.01f && Mathf.Abs(Vector3.Dot(ln.normalized, tg.normalized)) > 0.98f && !GuardMoveHit(t, p, target, y)) { GuardNoTurn++; return true; }
        }
        float dF = Mathf.DeltaAngle(y, want), dR = Mathf.DeltaAngle(y, want + 180f);
        bool fwdFirst = Mathf.Abs(dF) <= 135f;   // 예전 규칙: 135° 넘게 틀어야 하면 뒤로 감
        float d1 = fwdFirst ? dF : dR, d2 = fwdFirst ? dR : dF;
        if (Mathf.Abs(d1) <= 0.3f) return true;
        // 후보: (방향 1 짧게) (방향 2 짧게) (방향 1 반대로) (방향 2 반대로)
        for (int c = 0; c < 4; c++)
        {
            float d = c % 2 == 0 ? d1 : d2;
            bool longWay = c >= 2;
            float amt = longWay ? 360f - Mathf.Abs(d) : Mathf.Abs(d);
            float sg = Mathf.Sign(d) * (longWay ? -1f : 1f);
            if (Mathf.Abs(d) <= 0.3f) { if (c > 0) GuardTurnAlts++; return true; }
            if (GuardTurnHit(t, p, y, sg, amt)) continue;
            if (c > 0) { GuardTurnAlts++; Log?.Event(SimTime, "static_guard_alt_turn", t.Load != null ? t.Load.Id : "", TruckNo(t), parkedHit != null ? parkedHit.Id : "", x: p.x, z: p.z, yaw: y, reason: $"turn {(sg > 0 ? "+" : "-")}{amt:0}° to {(c % 2 == 0) == fwdFirst} forward · shortest turn would sweep a parked block"); }
            sign = sg; left = amt;
            return true;
        }
        if (Mathf.Min(Mathf.Abs(dF), Mathf.Abs(dR)) <= 45f && !GuardMoveHit(t, p, target, y))
        {
            GuardSkews++;
            Log?.Event(SimTime, "static_guard_skew", t.Load != null ? t.Load.Id : "", TruckNo(t), parkedHit != null ? parkedHit.Id : "", x: p.x, z: p.z, yaw: y, reason: $"every turn sweeps a parked block · go {Mathf.Min(Mathf.Abs(dF), Mathf.Abs(dR)):0}° off axis (path clear)");
            return true;
        }
        return false;
    }

    /// <summary>(p0, yaw0) → (p1, yaw1)을 2 m · 5°마다 보며 차체(바닥 블록만) · 실린 블록(놓인 블록 모두)이 놓인 블록과 새로 겹치나. 지금 이미 겹친 블록은 뺌</summary>
    bool ParkedSweep(SiteTransporter me, Vector3 p0, Vector3 p1, float yaw0, float yaw1)
    {
        BoxesNow(me, boxC);
        float dYaw = Mathf.Abs(Mathf.DeltaAngle(yaw0, yaw1));
        int n = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Vector3.Distance(p0, p1) / 2f, dYaw / 5f)));
        for (int s = 0; s <= n; s++)
        {
            float u = s / (float)n, r = Mathf.LerpAngle(yaw0, yaw1, u) * Mathf.Deg2Rad;
            Vector3 p = Vector3.Lerp(p0, p1, u);
            BoxesOf(me, new Vector2(p.x, p.z), new Vector2(Mathf.Sin(r), Mathf.Cos(r)), boxB);
            for (int k = 0; k < slotBlock.Count; k++)
            {
                var pb = slotBlock[k];
                if (pb == null || pb == me.Load || pb.Go == null || slotTaken[k]) continue;
                bool low = pb.T.position.y <= SiteSupports.KeelTop + 0.3f;   // 차체는 높이 받친 블록 밑으로 지나감
                var c = BlockBox(pb);
                bool hit = false;
                for (int q = 0; q < boxB.Count && !hit; q++) if ((q > 0 || low) && BoxOverlap(boxB[q], c, 0.3f)) hit = true;
                if (!hit) continue;
                bool already = false;
                foreach (var x in boxC) if (BoxOverlap(x, c, 0f)) { already = true; break; }
                if (!already) { parkedHit = pb; return true; }
            }
        }
        return false;
    }

    bool HitsParked(SiteTransporter me, List<Box> next, List<Box> now)
    {
        for (int k = 0; k < slotBlock.Count; k++)
        {
            var pb = slotBlock[k];
            if (pb == null || pb == me.Load || pb.Go == null || slotTaken[k] || pb.T.position.y > SiteSupports.KeelTop + 0.3f) continue;
            var c = BlockBox(pb);
            bool hitNext = false, hitNow = false;
            foreach (var x in next) if (BoxOverlap(x, c, 0f)) { hitNext = true; break; }
            if (!hitNext) continue;
            foreach (var x in now) if (BoxOverlap(x, c, 0f)) { hitNow = true; break; }
            if (!hitNow) { parkedHit = pb; return true; }
        }
        return false;
    }
    SiteBlock parkedHit;
    readonly Dictionary<SiteTransporter, SiteBlock> staticStopOf = new();
    public int StaticStops { get; private set; }
    [SerializeField] bool logOverlaps = false;

    /// <summary>
    /// me가 (pos, yaw) 자세가 되면 다른 차와 새로 겹치나. 이미 겹쳐 있던 차(기다림 끝에 지나가는 중)는 빼서 빠져나올 수 있게 한다.
    /// 제자리 회전(차 길이 22 m가 쓸고 지나감)과 꺾는 곳에서 옆 차로 차와 부딪히는 것을 막는다
    /// </summary>
    bool WouldHit(SiteTransporter me, Vector3 pos, float yaw)
    {
        if (!Prof) return WouldHitCore(me, pos, yaw);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        bool h = WouldHitCore(me, pos, yaw);
        ProfTicks[7] += System.Diagnostics.Stopwatch.GetTimestamp() - t0; ProfCalls[7]++;
        return h;
    }

    bool WouldHitCore(SiteTransporter me, Vector3 pos, float yaw)
    {
        float r = yaw * Mathf.Deg2Rad;
        BoxesOf(me, new Vector2(pos.x, pos.z), new Vector2(Mathf.Sin(r), Mathf.Cos(r)), boxA);
        BoxesNow(me, boxC);
        foreach (var o in rig.Transporters)
        {
            if (o == me) continue;
            BoxesNow(o, boxB);
            // 차체 + 실린 블록끼리 수평 여유 0.3 m (명세 11장). 이미 겹쳐 있던 차(기다림 끝에 지나가는 중)는 빼서 빠져나올 수 있게
            if (AnyOverlap(boxA, boxB, 0.3f) && !AnyOverlap(boxC, boxB, 0.3f)) { hitBy = o; return true; }
        }
        long hp0 = Prof ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        bool parkedHitNow = StaticStop && HitsParked(me, boxA, boxC);
        if (Prof && StaticStop) { ProfTicks[8] += System.Diagnostics.Stopwatch.GetTimestamp() - hp0; ProfCalls[8]++; }
        if (parkedHitNow)
        {
            hitBy = null;
            if (!staticStopOf.TryGetValue(me, out var was) || was != parkedHit)
            {
                staticStopOf[me] = parkedHit;
                StaticStops++;
                Log?.Event(SimTime, "static_stop", me.Load != null ? me.Load.Id : "", TruckNo(me), parkedHit.Id, "", "", me.Root.position.x, me.Root.position.z, me.Root.eulerAngles.y,
                    $"next pose hits parked block · {AreaKindAt(me.Root.position)} · {me.State}");
            }
            return true;
        }
        return false;
    }

    /// <summary>
    /// (p0, yaw0) → (p1, yaw1) 사이 중간 자세도 검사 (2026-12-16 팀 답 4절: 높은 배속에서 한 걸음이 10 m · 60°를 넘어 중간을 건너뜀).
    /// 2 m · 5°마다 하나
    /// </summary>
    bool WouldHitSweep(SiteTransporter me, Vector3 p0, float yaw0, Vector3 p1, float yaw1)
    {
        float dYaw = Mathf.Abs(Mathf.DeltaAngle(yaw0, yaw1));
        int n = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Vector3.Distance(p0, p1) / 2f, dYaw / 5f)));
        for (int k = 1; k <= n; k++)
        {
            float s = k / (float)n;
            if (WouldHit(me, Vector3.Lerp(p0, p1, s), Mathf.LerpAngle(yaw0, yaw1, s))) return true;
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
