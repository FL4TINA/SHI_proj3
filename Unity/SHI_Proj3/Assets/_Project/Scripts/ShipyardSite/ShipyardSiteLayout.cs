using UnityEngine;

/// <summary>조선소 한 공정(장소)의 종류: 지붕 있는 공장 / 야외 작업장</summary>
public enum SiteKind { Building, Open }

/// <summary>공정이 하는 일. 장면을 만드는 쪽·시뮬레이션·화면이 이 값으로 나눈다</summary>
public enum SiteRole { Assembly, Paint, Yard, Dock }

/// <summary>공장 벽에 뚫린 문. Side = 'W' 'E' 'S' 'N' (−x, +x, −z, +z 벽), Center = 벽을 따라 잰 문 가운데 좌표 (W·E 벽이면 z, S·N 벽이면 x)</summary>
public struct SiteDoor
{
    public char Side;
    public float Center, Width, Height;
    public SiteDoor(char side, float center, float width, float height) { Side = side; Center = center; Width = width; Height = height; }
}

/// <summary>공정 안의 작은 구역 이름표 (예: 조립 공장 안의 절단 베이). 위치는 바닥 x, z</summary>
public struct SiteSubArea
{
    public string Name;
    public Vector2 At;
    public SiteSubArea(string name, float x, float z) { Name = name; At = new Vector2(x, z); }
}

/// <summary>도로 하나: 가운데 선 (AlongX면 z = At에서 x From ~ To, 아니면 x = At에서 z From ~ To)과 폭</summary>
public struct SiteRoad
{
    public bool AlongX;
    public float At, From, To, Width;
    public SiteRoad(bool alongX, float at, float from, float to, float width = ShipyardSiteLayout.RoadWidth) { AlongX = alongX; At = at; From = from; To = to; Width = width; }
    public Rect Rect => AlongX ? Rect.MinMaxRect(From, At - Width / 2f, To, At + Width / 2f) : Rect.MinMaxRect(At - Width / 2f, From, At + Width / 2f, To);
}

/// <summary>공정이 아닌 건물 (식당·본관 등): 상자 + 지붕, 이름표만</summary>
public struct SiteFacility
{
    public string Name;
    public Rect Area;
    public float Height;
    public Color Color;
    public SiteFacility(string name, Rect area, float height, Color color) { Name = name; Area = area; Height = height; Color = color; }
}

/// <summary>조선소 공정 하나: 이름·설명·입출력·위치. 장면을 만드는 쪽(ShipyardSiteBuilder)과 화면 쪽(ShipyardSiteHud)이 같이 쓴다</summary>
public class SiteStation
{
    public int No;
    public string Name, Code, Desc, Input, Output;
    public SiteKind Kind;
    public SiteRole Role;
    public Rect Area;            // 위에서 본 영역: x = x, y = z (m)
    public float Height;         // 공장 처마 높이 m (야외는 0)
    public SiteDoor[] Doors = new SiteDoor[0];
    public SiteSubArea[] SubAreas = new SiteSubArea[0];
    public Vector3 WalkPoint;    // 1인칭으로 이 공정에 갈 때 서는 자리
    public float WalkYaw;        // 그때 바라보는 방향 (0 = +z, 90 = +x)

    // 조립 공장 (Role = Assembly)
    public float TransferZ;      // 반출대 z (동쪽 문 안쪽) = 공장 가운데 통로 z
    public float[] AssemblyZ = new float[0];   // 대조립 칸 z
    public float AssemblyX;      // 대조립 칸 x
    public Vector2[] AssemblyAt = new Vector2[0];   // 칸 (x, z)를 하나씩 줄 때 (선행탑재 6면, v1.2). 비어 있으면 AssemblyX × AssemblyZ
    public Rect CraneBay;        // 움직이는 천장 크레인이 다니는 범위 (x, z)
    public bool PreErection;     // 선행탑재 공정장: 블록을 만들지 않고 야적장 블록에 선행 의장 (2026-12-15 그랜드 블록 없음)
    public bool Fabrication;     // 강재 야적·절단·소조립 베이까지 있는 공장 (지게차 2대가 일함)
    public Rect SteelBay, CutBay, SubBay;

    // 야적장 (Role = Yard): 칸 줄 통로는 동서 방향, 양끝 세로 통로가 남·북 도로에 이어짐
    public float YardSouthRoadZ, YardNorthRoadZ;
    public string YardSouthSides = "WE";        // 남쪽 도로로 나가는 세로 통로 ('W' 서쪽 끝 · 'E' 동쪽 끝). 2026-12-15: 남쪽 도로를 지운 야적장은 일부만 / 없음
    public float YardWestRoadX = float.NaN;    // 줄 통로 서쪽 끝을 이 세로 도로에 잇는다 (출입구). NaN = 안 이음
    // 2026-12-15 팀 요청: 야적장 가운데를 비움 (사람 · 트랜스포터가 드나드는 통로) 또는 가운데에 건물
    public bool YardMidAisle;                  // 가운데 남북(세로) 통로, 폭 = 통로 폭. 북쪽 도로로 나감
    public bool YardMidLane;                   // 가운데 동서(가로) 통로, 폭 = 통로 폭. 양끝 세로 통로에 이어짐
    /// <summary>
    /// 출입구 · 통로 폭 m (2026-12-15 팀 답: 임시 · 동쪽 2 = 20 m, 동쪽 1 · 서쪽 = 15 m, 안쪽 통로도 출입구와 같은 폭, 사람 · 트랜스포터 같이 씀).
    /// 이 폭보다 좁은 블록만 이 야적장에 둔다 (블록 짧은 변 &lt; 통로 폭, 실을 때 긴 변을 진행 방향으로)
    /// </summary>
    public float YardAisleWidth = 20f;
    /// <summary>
    /// 이 야적장에 둘 수 있는 가장 넓은 블록 폭 m (마스터 명세 2026-12-21판 7장): 통로 15 m인 서 · 동1 = 14 m, 통로 22 m인 동2 · 임시 = 20 m (블록 폭 상한).
    /// 칸 폭 = 이 값 + 사방 0.5 m (15 · 21 m)
    /// </summary>
    public float YardMaxBlockWidth => YardAisleWidth <= 15f + 1e-3f ? BlockCatalog.NarrowMaxWidth : Mathf.Min(BlockCatalog.BMax, YardAisleWidth - 1f);
    public float YardWestAisleX => Area.xMin + YardAisleWidth / 2f;
    public Vector3 YardCenterBuilding;         // 가운데 건물 크기 (x 폭, y 높이, z 깊이). 0이면 없음. 그 자리 칸은 뺌
    public Rect CenterBuildingRect => YardCenterBuilding.x <= 0f ? default
        : new Rect(Area.center.x - YardCenterBuilding.x / 2f, Area.center.y - YardCenterBuilding.z / 2f, YardCenterBuilding.x, YardCenterBuilding.z);

    public Vector3 Center => new(Area.center.x, 0f, Area.center.y);
}

/// <summary>
/// 가상 조선소 배치 (2026-12-14 다시 짬: 사용자가 실제 야드를 보고 그린 배치도). 단위 m, Unity 좌표: x 동쪽, z 북쪽, y 위.
/// 그림 1 px ≈ 0.4 m로 옮김 (전체 약 700 × 460 m). 북쪽이 바다.
///
///   바다 (z 400 너머): FLNG선 3척(의장 중), 안벽(부두) 하나가 바다 쪽으로 뻗음
///   ── 해안 도로 z 389 ──
///   서쪽 구역 (x −280 ~ −166): 야적장(위) · 조립 공장(아래) · 자전거 주차장
///   도크 (x −124 ~ −68, 길이 180 m): 양옆 도로(차선 구분선)
///   동쪽 구역: 윗줄 야적장 · 도장 공장 / 아랫줄 큰 조립 공장 · 자전거 주차장 / 오른쪽 세로로 긴 야적장 · 자전거 주차장
///   ── 큰길 z 155 ──
///   큰 건물(용도 모름) · 식당 · 본관
///   ── 남쪽 도로 z 7 ── 동쪽 도로 끝 남동쪽 모서리에 검문소(정문)
///
/// 흐름: 조립 공장 2곳 → 도장 공장(셀 4개, 남문으로 들어가 북문으로 나감) → 야적장 3곳 중 한 칸 → 도크(탑재)
/// 블록 크기(12 ~ 20 m)는 팀 크기 카탈로그 그대로. TODO(팀 확정): 그림에 축척이 없어 모든 치수는 추정
/// </summary>
public static class ShipyardSiteLayout
{
    public static readonly Rect Site = R(-310f, -60f, 385f, 400f);   // 땅 전체
    public const float GroundDepth = 6f;                             // 땅 두께 (안벽 높이)
    public const float QuayZ = 400f;                                 // 안벽. 이 너머가 바다
    public const float SeaY = -3f;                                   // 바다 수면 높이

    /// <summary>바깥 도로 폭 m (2026-12-15 팀 요청: 대형 블록 운송 경로 20 m 확보, 14 → 20). 왕복 2차로, 차로 가운데는 도로 가운데에서 ±ShipyardSim.LaneOffset</summary>
    public const float RoadWidth = 20f;
    public const float RoadY = 0.08f, MarkY = 0.14f;   // 2026-12-15: 0.02 · 0.04 → 웹(WebGL) 깊이 정밀도가 낮아 바닥(0 ~ 0.04)과 겹쳐 깨져서 띄움

    // 도로 가운데 선
    public const float SouthZ = 7f, MainZ = 155f, ShoreZ = 389f;
    public const float WestX = -295f, DockEastX = -40f, EastX = 363f;

    public static readonly SiteRoad[] Roads =
    {
        new(true, SouthZ, -302f, 370f),
        new(true, MainZ, -302f, 370f),
        new(true, ShoreZ, -302f, 370f),
        new(false, WestX, 0f, 396f),
        new(false, DockEastX, 0f, 396f),
        new(false, EastX, -60f, 396f),
        // 2026-12-15 사용자 요청으로 뺀 도로: 동쪽 야적장 1 ↔ 도장 공장 사이 남북 도로, 서쪽 안길(서쪽 야적장 ↔ 선행탑재 z 279),
        //   도크 서쪽 길(x −152), 동쪽 안길(동쪽 야적장 1 · 도장 ↔ 조립 공장 z 283), 동쪽 야적장 2 서쪽 길(x 236). 야적장을 그 자리(건물 벽)까지 넓힘
    };

    /// <summary>
    /// 문 앞마당 (2026-12-15): 도로를 지우고 남은, 트랜스포터만 다니는 콘크리트 바닥 (도로 표시 없음).
    /// 선행탑재 공정장 동문 앞(큰길 ↔ 반입·반출대 ↔ 서쪽 야적장 동쪽 통로), 도장 공장 남문 앞(동쪽 야적장 2 서쪽 통로 ↔ 셀 4개)
    /// </summary>
    public static readonly Rect[] Aprons = { R(-166f, MainZ + RoadWidth / 2f, -140f, 268f), R(100f, 272f, 228f, 292f), E2EastGate };
    /// <summary>
    /// 동쪽 야적장 2 가운데 가로 통로(z 271, 명세 7장)의 동쪽 출입구 (2026-12-21 사용자 요청: 자전거·오토바이 주차장이 막고 있던 곳을 뚫음).
    /// 야적장 동쪽 울타리(x 328)에서 동쪽 끝 도로 가장자리(x 353)까지 콘크리트, 폭 = 통로 폭 22 m. 주차장은 그 남 · 북 두 칸으로 나눔
    /// </summary>
    public const float E2MidLaneZ = 271f;
    public static Rect E2EastGate => R(328f, E2MidLaneZ - E2TAisleWidth / 2f, EastX - RoadWidth / 2f, E2MidLaneZ + E2TAisleWidth / 2f);
    public static float E2EastAisleX => 328f - E2TAisleWidth / 2f;   // 동쪽 야적장 2 동쪽 세로 통로
    public const float PeApronX = -144f, PaintApronZ = 282f;
    /// <summary>블록 사이 이격 m (2026-12-15 팀 답: 최소 1 m). 칸 = 그 야적장에 두는 가장 큰 블록 + 사방 절반. 울타리와도 이만큼 떨어지고, 공장 건물 벽에만 붙인다</summary>
    public const float BlockGap = 1f;

    // ── 생산 규모 (v1.2, 2026-12-15 지시문 · v1.2 그림 「계획 일정 유지」) ──
    /// <summary>조립 자리 수. 공장에 다 그리면 안 들어가서(가장 큰 블록 기준 약 2.8만 m², 공장 1.9만 m²) 동시에 조립하는 수로만 센다 (사용자 선택 「논리 48」). 화면의 칸 2개는 조립이 끝난 블록이 크레인을 기다리는 자리</summary>
    public const int AssemblyPositions = 48;
    /// <summary>도장 셀 (마스터 명세 2026-12-16 1장 「논리 13」): 동시에 도장하는 블록 수. 화면에는 셀 4개만 그림 (PaintCells). 근거: 하루 2블록 × 5일 ÷ 가동률 0.8 ≈ 13</summary>
    public const int PaintCellsLogical = 13;
    /// <summary>도장 시간 (마스터 명세 5장 확정): 크기 등급 작은 · 중간 · 큰 = 80 · 120 · 160시간 (평균 5일), 블록마다 ±10 %. 값은 나중에 생산 일정 데이터에서 읽음</summary>
    public static readonly float[] PaintHoursByClass = { 80f, 120f, 160f };
    public const float PaintJitter = 0.1f;
    /// <summary>선행탑재 정반 한 면 (x 길이 · z 폭) m, 6면 가운데 (x, z)</summary>
    public const float PeBayLength = 35f, PeBayWidth = 26f;
    public static readonly Vector2[] PeBays =
    {
        new(-261.5f, 208f), new(-225.5f, 208f), new(-189.5f, 208f),
        new(-261.5f, 254f), new(-225.5f, 254f), new(-189.5f, 254f),
    };
    /// <summary>그랜드 블록 하나를 이루는 블록 수 (v1.2: 2 ~ 4), 무게(블록 + 받침) 상한 = 가장 큰 트랜스포터 (사용자 선택)</summary>
    public const int GrandMinParts = 2, GrandMaxParts = 4;
    /// <summary>트랜스포터 등급별 허용 하중 t (v1.2 (2026-12-15 지시문 · v1.2 그림): 150 t급 3대 · 300 t급 2대 · 400 t급 1대, 예전 250 · 350 t급). 대기 자리 P1 ~ P6 순서</summary>
    public static readonly float[] TransporterCapacityT = { 150f, 150f, 150f, 300f, 300f, 400f };
    /// <summary>동쪽 2 · 임시 야적장 통로 · 출입구 폭 m (마스터 명세 2026-12-21판 7장: 블록 폭 상한 20 m에 맞춰 20 → 22)</summary>
    public const float E2TAisleWidth = 22f;
    public static float E2AisleX => 228f + E2TAisleWidth / 2f;   // 동쪽 야적장 2 통로 폭의 절반   // 동쪽 야적장 2 서쪽 세로 통로 (조립 공장 동문 반출대 · 도장 앞마당이 여기에 이어짐)
    /// <summary>앞마당 안 길 (길 찾기에만 씀, 그리지 않음). 도로와 같이 왕복 2차로</summary>
    public static readonly SiteRoad[] ApronLanes = { new(false, PeApronX, MainZ, 262f, 8f), new(true, PaintApronZ, 100f, E2AisleX, 8f), new(true, E2MidLaneZ, E2EastAisleX, EastX, 8f) };
    public static SiteRoad[] DriveLanes => System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Concat(Roads, ApronLanes));

    /// <summary>차선 구분선을 그리는 도로 (그림의 도크 양옆 점선)</summary>
    public static bool HasLaneMarks(SiteRoad r) => !r.AlongX && r.At == DockEastX;

    // 도크 (건조 도크): 주변 바닥(에이프런) · 파인 바닥(독 안) · 바다 쪽 문(갑문)
    public static readonly Rect DockApron = R(-140f, 180f, -52f, ShoreZ - RoadWidth / 2f);   // 2026-12-15: 북쪽 끝 380 → 379 (도로 20 m)
    public static readonly Rect DockBasin = R(-124f, 190f, -68f, 370f);
    public const float DockDepth = 12f;
    public const float GoliathZ = 270f;               // 도크를 걸치는 골리앗 크레인 자리

    public static readonly Rect[] BikeParking =
    {
        R(-280f, 166f, -166f, 188f), R(-28f, 166f, 228f, 192f),
        R(334f, 166f, 352f, E2MidLaneZ - E2TAisleWidth / 2f), R(334f, E2MidLaneZ + E2TAisleWidth / 2f, 352f, 376f),   // 동쪽 야적장 2 옆: 가운데 통로 출입구 자리를 비우고 두 칸 (2026-12-21)
    };

    public static readonly SiteFacility[] Facilities =
    {
        new("큰 건물 (용도 모름)", R(-285f, 30f, -58f, 135f), 22f, new Color(0.62f, 0.62f, 0.6f)),
        new("식당", R(66f, 56f, 176f, 126f), 10f, new Color(0.78f, 0.74f, 0.66f)),
        new("본관", R(204f, 56f, 316f, 140f), 26f, new Color(0.72f, 0.76f, 0.8f)),
    };

    public static readonly Vector3 GatePos = new(376f, 0f, -48f);   // 검문소 (동쪽 도로 남쪽 끝 옆)

    // 바다: 안벽(부두)과 FLNG선 3척 (가운데 x, 가운데 z, 길이(z), 폭). 2026-12-14 LNG선 → FLNG선 (더 길고 넓음)
    public static readonly Rect Jetty = R(108f, 400f, 130f, 615f);
    /// <summary>안벽(부두) 전부, 서쪽부터. 2026-12-15: 제일 왼쪽(서쪽) 배 바로 오른쪽에 하나 추가 (배 폭 42 m → 선체 x −244 ~ −202, 4 m 띄움)</summary>
    public static readonly Rect[] Jetties = { R(-198f, 400f, -176f, 615f), Jetty };
    public static readonly Vector4[] Ships = { new(-223f, 525f, 210f, 42f), new(162f, 530f, 210f, 42f), new(290f, 530f, 210f, 42f) };

    public static readonly SiteStation[] Stations =
    {
        new SiteStation
        {
            No = 1, Name = "선행탑재 공정장", Code = "PE", Kind = SiteKind.Building, Role = SiteRole.Assembly, PreErection = true, Area = R(-280f, 194f, -166f, 268f), Height = 28f,
            Doors = new[] { new SiteDoor('E', 231f, 24f, 24f), new SiteDoor('S', -223f, 8f, 6f) },
            // v1.2 (2026-12-15 지시문 · v1.2 그림): 정반 6면 = 2줄(남 · 북) × 3열, 가운데 동서 통로(z 222 ~ 240)에 반입·반출대. 면 하나 35 × 26 m
            TransferZ = 231f, AssemblyAt = PeBays, CraneBay = R(-279f, 196f, -172f, 266f),
            SubAreas = new[] { new SiteSubArea("선행탑재 정반 6면 (블록 2 ~ 4개 결합 · 선행 의장)", -225f, 231f) },
            Desc = "선행탑재 공정장 (PE). 마스터 명세 (2026-12-15): 야적장 블록이 들어가는 곳. 납기가 된 블록이 동문 반입대(−178, 231)에 한 번에 하나씩 들어오고, 반입대에 인계되면 시뮬레이션이 다루는 범위가 끝난다. 선행탑재가 끝난 그랜드 블록은 바로 도크에서 조립된다고 가정 (공장 안 작업 · 도크까지 운반은 다루지 않음).",
            Input = "야적장 블록 (동문 반입대)", Output = "— (반입대 인계로 시뮬레이션 범위 끝)",
            WalkPoint = new Vector3(-150f, 0f, 231f), WalkYaw = -90f,
        },
        new SiteStation
        {
            No = 2, Name = "동쪽 조립 공장", Code = "ASM-E", Kind = SiteKind.Building, Role = SiteRole.Assembly, Area = R(-28f, 198f, 228f, 272f), Height = 32f,
            Doors = new[] { new SiteDoor('W', 235f, 18f, 14f), new SiteDoor('E', 235f, 24f, 24f), new SiteDoor('S', 100f, 8f, 6f) },
            TransferZ = 235f, AssemblyX = 172f, AssemblyZ = new[] { 216f, 254f }, CraneBay = R(132f, 202f, 222f, 268f),
            Fabrication = true, SteelBay = R(-25f, 201f, 25f, 269f), CutBay = R(35f, 198f, 82f, 272f), SubBay = R(82f, 198f, 130f, 272f),
            SubAreas = new[] { new SiteSubArea("강재", 0f, 235f), new SiteSubArea("절단·가공", 58f, 235f), new SiteSubArea("소·중조립", 106f, 235f), new SiteSubArea("대조립", 179f, 235f) },
            Desc = "강판을 잘라 부재를 만들고(절단·가공), 부재를 용접해 패널과 작은 블록을 만든 뒤(소·중조립), 합쳐서 블록을 완성한다(대조립). 지게차 2대가 강판·부재를 나르고 천장 크레인이 블록을 옮긴다. 초록 슬레이트 지붕.",
            Input = "강판·형강 (서문)", Output = "블록 (동문 → 도장 공장 옆 길)",
            WalkPoint = new Vector3(-36f, 0f, 235f), WalkYaw = 90f,
        },
        new SiteStation
        {
            No = 3, Name = "도장 공장", Code = "PAINT", Kind = SiteKind.Building, Role = SiteRole.Paint, Area = R(100f, 292f, 228f, 376f), Height = 24f,
            // 셀 4개(동서로 32 m씩). 셀마다 남쪽 안길에서 들어와 북쪽 해안 도로로 나간다
            Doors = new[]
            {
                new SiteDoor('S', 116f, 21f, 18f), new SiteDoor('S', 148f, 21f, 18f), new SiteDoor('S', 180f, 21f, 18f), new SiteDoor('S', 212f, 21f, 18f),
                new SiteDoor('N', 116f, 21f, 18f), new SiteDoor('N', 148f, 21f, 18f), new SiteDoor('N', 180f, 21f, 18f), new SiteDoor('N', 212f, 21f, 18f),
            },
            Desc = "블록 표면을 블라스팅(쇠구슬 분사)으로 다듬고 방청 도료를 칠한다. 셀마다 온도·습도를 맞춰 말린다. 초록 등 = 도장 끝, 주황 등 = 작업 중. 초록 슬레이트 지붕.",
            Input = "블록 (남문)", Output = "도장된 블록 (북문 → 해안 도로)",
            WalkPoint = new Vector3(116f, 0f, 283f), WalkYaw = 0f,
        },
        new SiteStation
        {
            No = 4, Name = "서쪽 야적장", Code = "W", Kind = SiteKind.Open, Role = SiteRole.Yard, Area = R(-280f, 268f, -140f, 376f),   // 2026-12-15: 남쪽은 선행탑재 공정장 벽(z 268), 동쪽은 도크 앞마당(x −140)까지 넓힘
            YardSouthRoadZ = 262f, YardSouthSides = "E", YardNorthRoadZ = ShoreZ,   // 동쪽 통로 남쪽 끝 → 선행탑재 앞마당
            YardMidLane = true,    // 2026-12-15 팀 답: 가운데 통로를 세로 → 가로로
            YardAisleWidth = 15f,  // 2026-12-15 팀 답
            Desc = "탑재 날짜가 올 때까지 블록을 임시로 둔다. 어디에 두느냐에 따라 꺼낼 때 앞 블록을 치워야 하는 비용이 달라진다. 우리 프로젝트의 최적화 대상.",
            Input = "도장된 블록", Output = "탑재 순서에 맞춘 블록 → 도크",
            WalkPoint = new Vector3(-210f, 0f, ShoreZ), WalkYaw = 180f,
        },
        new SiteStation
        {
            No = 5, Name = "동쪽 야적장 1", Code = "E1", Kind = SiteKind.Open, Role = SiteRole.Yard, Area = R(-28f, 272f, 100f, 376f),   // 2026-12-15: 남쪽은 조립 공장 벽(z 272), 동쪽은 도장 공장 벽(x 100)까지 넓힘
            YardSouthSides = "", YardNorthRoadZ = ShoreZ, YardWestRoadX = DockEastX,   // 남쪽 도로 없음 → 줄 통로 서쪽 끝을 도크 동쪽 길에 이음
            YardAisleWidth = 15f,  // 2026-12-15 팀 답
            YardCenterBuilding = new Vector3(16f, 20f, 16f),   // 2026-12-15 팀 요청: 가운데 관측 건물 (16 × 16 m, 높이 20 m). TODO(팀 확정)
            Desc = "도크 바로 옆 야적장. 도크까지 가장 가까워 곧 탑재할 블록을 두기 좋다.",
            Input = "도장된 블록", Output = "탑재 순서에 맞춘 블록 → 도크",
            WalkPoint = new Vector3(36f, 0f, ShoreZ), WalkYaw = 180f,
        },
        new SiteStation
        {
            No = 6, Name = "동쪽 야적장 2", Code = "E2", Kind = SiteKind.Open, Role = SiteRole.Yard, Area = R(228f, 166f, 328f, 376f),   // 2026-12-15: 서쪽은 조립 · 도장 공장 벽(x 228)까지 넓힘
            YardMidLane = true,   // 2026-12-15 팀 요청: 가운데 가로 통로
            YardAisleWidth = E2TAisleWidth,  // 2026-12-21 명세: 20 → 22 m (블록 폭 상한 20 m)
            YardSouthRoadZ = MainZ, YardNorthRoadZ = ShoreZ,
            Desc = "남북으로 긴 가장 큰 야적장. 도크에서 멀어 오래 둘 블록에 알맞다.",
            Input = "도장된 블록", Output = "탑재 순서에 맞춘 블록 → 도크",
            WalkPoint = new Vector3(287f, 0f, 155f), WalkYaw = 0f,
        },
        new SiteStation
        {
            No = 7, Name = "도크", Code = "DOCK", Kind = SiteKind.Open, Role = SiteRole.Dock, Area = DockApron,
            Desc = "건조 도크: 바닥을 판 독 안에서 블록을 이어 붙여 배를 만든다(탑재). 마스터 명세 (2026-12-15): 선행탑재가 끝난 그랜드 블록이 바로 조립된다고 가정하는 곳. 도크까지 운반 · 도크 골리앗(z 270 고정) 움직임은 다루지 않는다. 바다 쪽 끝에 갑문.",
            Input = "그랜드 블록 (바로 조립된다고 가정)", Output = "선체",
            WalkPoint = new Vector3(-40f, 0f, 280f), WalkYaw = -90f,
        },
        // 2026-12-14 사용자 요청: 큰길 남쪽 빈 땅(예전 블록 견본 · 트랜스포터 대기 자리)을 임시 야적장으로. 정규 야적장 3곳이 꽉 찼을 때만 씀
        new SiteStation
        {
            No = 8, Name = "임시 야적장", Code = TempYardCode, Kind = SiteKind.Open, Role = SiteRole.Yard, Area = R(DockEastX + RoadWidth / 2f, SouthZ + RoadWidth / 2f, 64f, 128f),   // 2026-12-15 도로 20 m: 서 −32 → −30, 남 16 → 17
            YardSouthRoadZ = SouthZ, YardNorthRoadZ = MainZ,
            YardAisleWidth = E2TAisleWidth,  // 2026-12-21 명세: 20 → 22 m
            Desc = "넘칠 때만 쓰는 대기장. 서쪽 · 동쪽 야적장이 모두 차면 도장 끝난 블록을 여기에 잠시 둔다. 크기 구분 없음.",
            Input = "도장된 블록 (정규 야적장이 찼을 때)", Output = "탑재 순서에 맞춘 블록 → 도크",
            WalkPoint = new Vector3(16f, 0f, 7f), WalkYaw = 0f,
        },
    };

    public static SiteStation StationByCode(string code) => System.Array.Find(Stations, s => s.Code == code);

    /// <summary>모든 야적장을 덮는 사각형 (드론 촬영 구역)</summary>
    public static Rect YardBounds
    {
        get
        {
            Rect b = default; bool any = false;
            foreach (var s in Stations)
            {
                if (s.Role != SiteRole.Yard || s.Code == TempYardCode) continue;   // 임시 야적장은 드론 촬영 구역에서 뺌
                b = any ? Rect.MinMaxRect(Mathf.Min(b.xMin, s.Area.xMin), Mathf.Min(b.yMin, s.Area.yMin), Mathf.Max(b.xMax, s.Area.xMax), Mathf.Max(b.yMax, s.Area.yMax)) : s.Area;
                any = true;
            }
            return b;
        }
    }

    /// <summary>
    /// 블록이 흐르는 길 (위에서 본 x, z). 조립(동쪽 공장) → 도장 → 야적장 → 선행탑재 공정장(서쪽)
    /// 2026-12-14 사용자 요청: 야적장 → 도크 화살표 뺌, 서쪽 조립 공장 → 도장 화살표 뺌(선행탑재 공정장이 됨), 야적장 → 선행탑재 추가
    /// 2026-12-15 팀 요청: 정문(검문소) → 자재 → 동쪽 조립 공장 서문(강재 야적장) 추가, 동쪽 야적장 1 · 2 → 선행탑재 추가 (세 야적장 모두)
    /// </summary>
    public static readonly Vector2[][] FlowPaths =
    {
        new Vector2[] { new(EastX, -40f), new(EastX, MainZ - 6f), new(DockEastX + 6f, MainZ - 6f), new(DockEastX + 6f, 235f), new(-20f, 235f) },   // 정문 → 자재 → 동쪽 조립 공장
        new Vector2[] { new(30f, 235f), new(E2AisleX, 235f), new(E2AisleX, PaintApronZ), new(212f, PaintApronZ), new(212f, 334f) },   // 조립 동문 → 동쪽 야적장 2 서쪽 통로 → 도장 앞마당 → 남문
        new Vector2[] { new(164f, 334f), new(164f, ShoreZ), new(-276f, ShoreZ), new(-276f, 334f) },
        new Vector2[] { new(-170f, ShoreZ), new(-170f, 334f) },
        new Vector2[] { new(-24f, ShoreZ), new(-24f, 334f) },
        new Vector2[] { new(164f, ShoreZ), new(324f, ShoreZ), new(324f, 300f) },
        // 마스터 명세 (2026-12-15): 야적장 → 선행탑재 반입대 (반입대 인계로 시뮬레이션 끝. 도크까지 운반은 다루지 않음)
        new Vector2[] { new(-150f, 330f), new(-150f, 231f), new(-160f, 231f) },   // 서쪽 야적장 → (동쪽 통로 · 앞마당) → 선행탑재
        new Vector2[] { new(20f, 320f), new(DockEastX, 320f), new(DockEastX, MainZ), new(PeApronX, MainZ), new(PeApronX, 231f), new(-160f, 231f) },   // 동쪽 야적장 1 → (도크 동쪽 길 · 큰길 · 앞마당) → 선행탑재
        new Vector2[] { new(262f, 215f), new(E2AisleX, 215f), new(E2AisleX, MainZ), new(DockEastX, MainZ) },   // 동쪽 야적장 2 → (큰길) → 선행탑재
    };

    /// <summary>
    /// 흐름 단계 이름 · 화살표 색 (2026-12-15 사용자 요청: 겹치면 못 알아보니 단계마다 다른 색). FlowStage[i] = FlowPaths[i]의 단계
    /// </summary>
    public static readonly (string Name, Color Color)[] FlowStages =
    {
        ("자재 반입", new Color(0.24f, 0.56f, 0.94f)),   // 파랑
        ("조립 → 도장", new Color(0.18f, 0.70f, 0.29f)),                     // 초록
        ("도장 → 야적장", new Color(0.64f, 0.37f, 0.90f)),                   // 보라
        ("야적장 → 선행탑재 반입대", new Color(1f, 0.45f, 0.1f)),                    // 주황
    };
    public static readonly int[] FlowStage = { 0, 1, 2, 2, 2, 2, 3, 3, 3 };

    public static Rect R(float x0, float z0, float x1, float z1) => Rect.MinMaxRect(x0, z0, x1, z1);

    /// <summary>점(x, z)이 들어 있는 공정. 여유 margin m만큼 넓혀서 찾고, 여럿이면 가운데에 가까운 것</summary>
    /// <summary>
    /// 야적장마다 주로 받는 블록 크기 등급 (BlockCatalog.SizeClass, 2026-12-14 팀 요청): 2026-12-15 바꿈: 동쪽 2 = 큰, 동쪽 1 = 중간, 서쪽 = 작은. 임시 야적장은 세 곳이 다 찼을 때만.
    /// 「위주로」라서 맞는 야적장이 차 있으면 다른 곳에도 둔다 (ShipyardSim.ChooseSlot 벌점)
    /// </summary>
    public static int YardSizeClass(string yardCode) => yardCode switch { "E2" => 2, "W" => 0, _ => 1 };   // 2026-12-15 팀 답: 동쪽 2 = 큰 블록 위주 (서쪽은 통로 15 m라 폭 14 m 이하만), 서쪽 = 작은

    /// <summary>임시 야적장 코드 (넘칠 때만 쓰는 대기장, 크기 구분 없음)</summary>
    public const string TempYardCode = "T";

    /// <summary>칸 이름(W-R01 …)의 야적장 코드</summary>
    public static string YardCodeOfSlot(string slotName) => slotName.Substring(0, slotName.IndexOf('-'));

    public static SiteStation StationAt(Vector3 p, float margin)
    {
        SiteStation best = null;
        float bestD = float.MaxValue;
        foreach (var s in Stations)
        {
            Rect a = s.Area;
            if (p.x < a.xMin - margin || p.x > a.xMax + margin || p.z < a.yMin - margin || p.z > a.yMax + margin) continue;
            float d = (new Vector2(p.x, p.z) - a.center).sqrMagnitude;
            if (d < bestD) { bestD = d; best = s; }
        }
        return best;
    }
}
