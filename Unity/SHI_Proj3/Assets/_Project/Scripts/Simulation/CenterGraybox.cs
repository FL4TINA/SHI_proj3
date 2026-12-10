using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// U자형 센터 그레이박스 (P10 1단계). CenterLayout·StorageGrid 숫자만 보고 바닥·벽·도크·트럭·컨베이어·작업대·
/// 로봇셀 펜스·소팅 롤테이너·관제 화면·흐름선을 큐브로 만든다. 레이아웃이 바뀌면 컴포넌트 메뉴 "Build Graybox"로 다시 만든다.
///
/// 만든 오브젝트는 이 컴포넌트의 자식 "Built" 밑에 들어가고, 다시 만들 때 통째로 지운다 (손으로 고친 건 사라짐).
/// 보관 구역 선반은 StorageController가 따로 그린다. 여기서는 바닥(QR 그리드)·레인 선·출입 막는 투명 벽만.
/// </summary>
public class CenterGraybox : MonoBehaviour
{
    [Header("머티리얼")]
    [SerializeField] Material floor;          // 건물 바닥 (어두운 회색)
    [SerializeField] Material yard;           // 벽 밖 마당
    [SerializeField] Material storageFloor;   // QR 그리드 텍스처
    [SerializeField] Material wall;           // 소품 회색 (트럭 섀시·포장 카트)
    [SerializeField] Material wallPanel;      // 건물 벽 (샌드위치 패널 골 노멀맵, 없으면 wall)
    [SerializeField] Material laneLine;       // 노란 레인 선·정차 칸
    [SerializeField] Material conveyor;
    [SerializeField] Material station;        // 작업대·부스 프레임
    [SerializeField] Material fence;          // 로봇셀 펜스 (알파 철망)
    [SerializeField] Material truckBody;      // 트레일러 (흰색)
    [SerializeField] Material truckIn;        // 입고 트럭 캡 (초록)
    [SerializeField] Material truckOut;       // 출고 트럭 캡 (파랑)
    [SerializeField] Material flowIn;         // 흐름선 (초록, unlit)
    [SerializeField] Material flowOut;        // 흐름선 (파랑, unlit)
    [SerializeField] Material screen;         // 관제 화면
    [Header("냉동 구역 (없으면 상온 것)")]
    [SerializeField] Material freezerPanel;   // 냉동실 단열 패널 (흰색)
    [SerializeField] Material freezerFloor;   // 냉동실 QR 바닥 (차가운 색)
    [SerializeField] Material glass;          // 창구 벽 유리
    [SerializeField] Material flowCold;       // 냉동 흐름선 (하늘색, unlit)
    [SerializeField] Material lightPanel;     // 천장 조명 판 (흰색 발광)

    [Header("조명 (굽기, 2026-12-10)")]
    [Tooltip("1층 천장 조명 간격 m (x, z)")]
    [SerializeField] Vector2 lightSpacing = new(6f, 6f);
    [Tooltip("천장 조명 한 개 밝기 (Rect area light, 굽기 전용)")]
    [SerializeField] float lightIntensity = 40f;
    [SerializeField] Color lightColor = new(1f, 0.97f, 0.92f);   // 약간 따뜻한 LED
    [SerializeField] Material kraft;          // 하차 팔레트 위 상자 (없으면 wall)

    [Header("프리팹 (없으면 큐브)")]
    [SerializeField] GameObject rollContainer;   // SM_RollContainer
    [SerializeField] GameObject conveyorSegment; // SM_Conveyor_1m (z −0.5 ~ 0.5, 벨트 윗면 0.8)
    [SerializeField] GameObject fencePanel;      // SM_FencePanel (x −0.5 ~ 0.5, 왼쪽 끝에 기둥, 높이 1.8)
    [SerializeField] GameObject inspectionArch;  // SM_InspectionArch (컨베이어가 z 방향, 기둥 x ±0.9, 카메라 3대)
    [SerializeField] GameObject conveyorCorner;  // SM_ConveyorCorner (0.8 × 0.8, 로컬 +z로 들어와 +x로 나감)
    [SerializeField] GameObject rollerSegment;   // SM_RollerConveyor_1m (피킹 → 포장, 롤러 윗면 0.8)
    [SerializeField] GameObject tote;            // SM_Tote (40 × 32 × 60 cm, 긴 변 = 로컬 z)

    const float WallHeight = 2.5f, BackWallHeight = 6f, WallThick = 0.2f;
    const float FlowY = 0.03f, FlowWidth = 0.35f, ChevronGap = 3f;

    Transform built;

    [ContextMenu("Build Graybox")]
    public void Build()
    {
        var old = transform.Find("Built");
        if (old != null) DestroyImmediate(old.gameObject);
        built = new GameObject("Built").transform;
        built.SetParent(transform, false);

        BuildFloors();
        BuildWalls();
        BuildDocks();
        BuildInbound();
        BuildStorage();
        BuildOutbound();
        BuildRobotCell();
        BuildSorting();
        BuildControl();
        BuildFlow("Flow_Inbound", CenterLayout.InboundFlow, flowIn);
        BuildFlow("Flow_Outbound", CenterLayout.OutboundFlow, flowOut);
        BuildStairs();
        BuildFloor2();
        BuildLighting();
    }

    // ───────────── 조명 (굽기) ─────────────

    /// <summary>
    /// 실사 느낌용 조명 (2026-12-10). WebGL URP는 실시간 간접광·화면 반사가 없어서 미리 굽는다:
    ///  - 1층 천장(2층 슬래브 밑) 선형 LED 조명 판 + 판마다 Rect area light (Baked 전용 → 실행 중 비용 0)
    ///    조명 판은 Floor2 레이어 (1층을 위에서 볼 때 슬래브와 같이 숨어서 화면을 가리지 않음)
    ///  - 라이트 프로브 격자 (움직이는 AGV·상자·사람이 구운 빛을 받음)
    ///  - 반사 프로브 (층마다 하나, 상자 투영): 반질한 바닥에 조명·물건이 비침
    /// 그레이박스를 다시 지으면(Build Graybox) 조명도 다시 구워야 한다 (Window ▸ Rendering ▸ Lighting ▸ Generate Lighting)
    /// </summary>
    void BuildLighting()
    {
        var g = Group("Lighting");
        Rect b = CenterLayout.Building;
        float ceiling = CenterLayout.FloorY - CenterLayout.SlabThick;   // 2층 슬래브 밑면
        int floor2 = LayerMask.NameToLayer(FloorView.LayerName);

        var fixtures = Group("CeilingLights", g);
        int nx = Mathf.FloorToInt(b.width / lightSpacing.x), nz = Mathf.FloorToInt(b.height / lightSpacing.y);
        float x0 = b.center.x - (nx - 1) * lightSpacing.x / 2f, z0 = b.center.y - (nz - 1) * lightSpacing.y / 2f;
        for (int i = 0; i < nx; i++)
            for (int k = 0; k < nz; k++)
            {
                var at = new Vector3(x0 + i * lightSpacing.x, ceiling - 0.05f, z0 + k * lightSpacing.y);
                var panel = NoShadow(Box(fixtures, $"Light_{i}_{k}", at, new Vector3(2.4f, 0.06f, 0.3f), lightPanel != null ? lightPanel : screen, false));
                if (floor2 >= 0) panel.gameObject.layer = floor2;
                var lo = new GameObject("AreaLight");
                lo.transform.SetParent(panel, false);
                lo.transform.position = at - Vector3.up * 0.04f;
                lo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // 빛은 +z로 → 아래로
                var l = lo.AddComponent<Light>();
                l.type = LightType.Rectangle;
                l.areaSize = new Vector2(2.4f, 0.3f);
                l.intensity = lightIntensity;
                l.color = lightColor;
#if UNITY_EDITOR
                l.lightmapBakeType = LightmapBakeType.Baked;   // 에디터 전용 API (굽기는 에디터에서만 한다)
#endif
                l.shadows = LightShadows.Soft;
            }

        // 라이트 프로브: 층마다 높이 0.6, 2.4 m, 4 m 간격
        var probes = new GameObject("LightProbes").AddComponent<LightProbeGroup>();
        probes.transform.SetParent(g, false);
        var pts = new List<Vector3>();
        foreach (float fy in new[] { 0f, CenterLayout.FloorY })
            foreach (float h in new[] { 0.6f, 2.4f })
                for (float x = b.xMin + 2f; x <= b.xMax - 1.9f; x += 4f)
                    for (float z = b.yMin + 2f; z <= b.yMax - 1.9f; z += 4f)
                        pts.Add(new Vector3(x, fy + h, z));
#if UNITY_EDITOR
        probes.probePositions = pts.ToArray();                // 에디터 전용 (플레이어 빌드는 구운 프로브 데이터를 쓴다)
#endif

        // 반사 프로브: 1층(슬래브 밑까지), 2층(벽 높이 위로 조금)
        ReflectionBox(g, "Reflection_F1", new Vector3(b.center.x, ceiling / 2f, b.center.y), new Vector3(b.width, ceiling, b.height));
        ReflectionBox(g, "Reflection_F2", new Vector3(b.center.x, CenterLayout.FloorY + 3f, b.center.y), new Vector3(b.width, 6f, b.height));
    }

    static void ReflectionBox(Transform g, string name, Vector3 center, Vector3 size)
    {
        var go = new GameObject(name);
        go.transform.SetParent(g, false);
        go.transform.position = center;
        var rp = go.AddComponent<ReflectionProbe>();
        rp.mode = UnityEngine.Rendering.ReflectionProbeMode.Baked;
        rp.size = size;
        rp.boxProjection = true;
        rp.resolution = 256;
        rp.importance = 1;
        rp.blendDistance = 1f;
    }

    // ───────────── 구역별 ─────────────

    void BuildFloors()
    {
        var g = Group("Floors");
        Rect b = CenterLayout.Building;
        Tiled(Box(g, "Floor", new Vector3(b.center.x, -0.05f, b.center.y), new Vector3(b.width, 0.1f, b.height), floor, true));
        Tiled(Box(g, "Yard", new Vector3(0f, -0.06f, -6f), new Vector3(CenterLayout.Bounds.width, 0.1f, 12f), yard, true));
    }

    void BuildWalls()
    {
        var g = Group("Walls");
        Rect b = CenterLayout.Building;
        Material wall = wallPanel != null ? wallPanel : this.wall;
        // 옆벽·뒷벽 (뒷벽은 관제 화면을 걸려고 높게)
        Tiled(Box(g, "Wall_L", new Vector3(b.xMin - WallThick / 2f, WallHeight / 2f, b.center.y), new Vector3(WallThick, WallHeight, b.height), wall, true));
        Tiled(Box(g, "Wall_R", new Vector3(b.xMax + WallThick / 2f, WallHeight / 2f, b.center.y), new Vector3(WallThick, WallHeight, b.height), wall, true));
        Tiled(Box(g, "Wall_Back", new Vector3(b.center.x, BackWallHeight / 2f, b.yMax + WallThick / 2f), new Vector3(b.width + 2f * WallThick, BackWallHeight, WallThick), wall, true));

        // 앞벽: 문 자리를 빼고 조각으로
        var doors = new List<(float x, float w)>();
        foreach (float d in CenterLayout.InboundDoors) doors.Add((d, CenterLayout.DoorWidth));
        foreach (float d in CenterLayout.OutboundDoors) doors.Add((d, CenterLayout.DoorWidth));
        doors.Sort((p, q) => p.x.CompareTo(q.x));
        float x = b.xMin;
        int n = 0;
        foreach (var (d, dw) in doors)
        {
            float x1 = d - dw / 2f;
            if (x1 > x) WallSegment(g, $"Wall_Front_{n++}", x, x1);
            x = d + dw / 2f;
            // 문 위 상인방
            Tiled(Box(g, $"Lintel_{d:0.0}", new Vector3(d, WallHeight - 0.3f, -WallThick / 2f), new Vector3(dw, 0.6f, WallThick), wall, false));
        }
        WallSegment(g, $"Wall_Front_{n}", x, b.xMax);
    }

    void WallSegment(Transform g, string name, float x0, float x1) =>
        Tiled(Box(g, name, new Vector3((x0 + x1) / 2f, WallHeight / 2f, -WallThick / 2f), new Vector3(x1 - x0, WallHeight, WallThick),
            wallPanel != null ? wallPanel : wall, true));

    /// <summary>바닥·벽처럼 크게 늘린 큐브: UV를 월드 m 단위로 (텍스처가 늘어나지 않게)</summary>
    static Transform Tiled(Transform t) { t.gameObject.AddComponent<TiledBoxUv>(); return t; }

    void BuildDocks()
    {
        var g = Group("Docks");
        foreach (float x in CenterLayout.InboundDoors) Truck(g, x, truckIn, "In");
        foreach (float x in CenterLayout.OutboundDoors) Truck(g, x, truckOut, "Out");
    }

    /// <summary>문 앞 트럭 (벽 밖 z &lt; 0): 트레일러 뒷문이 벽(z = 0)에서 1 m 떨어져 붙음, 캡은 바깥쪽</summary>
    void Truck(Transform g, float x, Material cab, string tag)
    {
        var t = Group($"Truck_{tag}_{x:0}", g);
        Box(t, "Trailer", new Vector3(x, 1.0f + 1.6f, -5.5f), new Vector3(2.5f, 3.2f, 9f), truckBody, true);
        Box(t, "Chassis", new Vector3(x, 0.5f, -5.8f), new Vector3(2.2f, 1.0f, 9.6f), wall, false);
        Box(t, "Cab", new Vector3(x, 1.5f, -11f), new Vector3(2.4f, 2.6f, 1.8f), cab, true);
        // 도크 레벨러 (문 안쪽 바닥 노란 판)
        Box(g, $"Leveler_{x:0}", new Vector3(x, 0.01f, 0.6f), new Vector3(2.6f, 0.02f, 1.2f), laneLine, false);
    }

    void BuildInbound()
    {
        var g = Group("Inbound");
        // 입고 컨베이어: 도크 x −17에서 안쪽으로, z 16.4에서 꺾어 입고 스테이션 작업자 왼쪽까지 (벨트 윗면 0.8 m)
        ConveyorPath(g, "Conveyor_In", CenterLayout.InboundConveyor, conveyorSegment);
        ToteAt(g, "Tote_Inbound", CenterLayout.InboundConveyor, atEnd: true);

        // 1 입고 검수 부스: 컨베이어를 가로지르는 아치 + 카메라 3대 (위·왼·오른)
        Vector3 p = CenterLayout.Stages[0].Position;
        if (!ArchModel(g, "InspectionArch", p, alongX: false))
        {
            Arch(g, "InspectionArch", p, 1.8f, 2.2f, 0.6f, alongX: false);
            Box(g, "Cam_Top", p + new Vector3(0f, 2.05f, 0f), new Vector3(0.25f, 0.2f, 0.35f), screen, false);
            Box(g, "Cam_L", p + new Vector3(-0.8f, 1.3f, 0f), new Vector3(0.2f, 0.25f, 0.35f), screen, false);
            Box(g, "Cam_R", p + new Vector3(0.8f, 1.3f, 0f), new Vector3(0.2f, 0.25f, 0.35f), screen, false);
        }

        // 2 입고 스테이션: 정차 칸 + 옆 작업대
        StationDesk(g, "Station_Inbound", CenterLayout.InboundStop, toteSide: -1);
    }

    void BuildStorage() => StorageZone(Group("StorageZone"), StorageGrid.Ambient, storageFloor, null);

    /// <summary>
    /// 보관 구역 하나: QR 바닥 + 레인 가운데 노란 선 + 선반 블록마다 투명 벽.
    /// floorRect가 있으면 바닥을 그 넓이로 (냉동실은 둘레 레인·정차 칸까지 방 전체가 QR 바닥)
    /// </summary>
    void StorageZone(Transform g, GridZone zone, Material floorMat, Rect? floorRect)
    {
        Rect area = zone.Area;
        float w = area.width, d = area.height;
        var center = new Vector3(area.center.x, 0.004f, area.center.y);
        Rect fr = floorRect ?? area;
        Box(g, "StorageFloor", new Vector3(fr.center.x, 0.004f, fr.center.y), new Vector3(fr.width, 0.008f, fr.height), floorMat, false);

        // 레인 가운데 노란 선
        foreach (float z in zone.HorizontalLaneZs())
            Box(g, $"Lane_Z{z:0.0}", new Vector3(center.x, 0.012f, z), new Vector3(w, 0.004f, 0.06f), laneLine, false);
        foreach (float x in zone.VerticalLaneXs())
            Box(g, $"Lane_X{x:0.0}", new Vector3(x, 0.012f, center.z), new Vector3(0.06f, 0.004f, d), laneLine, false);

        // 1인칭: 레인은 걸어 다니고 선반 블록만 막는다 (렌더러 없는 투명 벽, 블록마다 하나).
        // 벽은 블록 바깥 선이 아니라 선반 바깥 면에 맞춘다 (칸 1.2 − 선반 1.02 = 양쪽 9 cm 안쪽) → 레인 폭이 실제로 1.38 m
        // AGV와 마주치면 AGV가 멈춘다 (AgvShelfCarrier 안전 정지)
        float inset = (GridZone.SlotX - GridZone.RackSize.x) / 2f;
        var walls = new GameObject("NoWalk_ShelfBlocks").transform;
        walls.SetParent(g, false);
        for (int r = 0; r < zone.BlockRows; r++)
            for (int c = 0; c < zone.BlockCols; c++)
            {
                Rect b = zone.BlockRect(r, c);
                var block = new GameObject($"Block_R{r + 1}C{c + 1}");
                block.transform.SetParent(walls, false);
                block.transform.position = new Vector3(b.center.x, 1.5f, b.center.y);
                block.AddComponent<BoxCollider>().size = new Vector3(b.width - 2f * inset, 3f, b.height - 2f * inset);
            }
    }

    /// <summary>
    /// 1층 → 2층 사람 계단 (왼쪽 벽 안쪽, +z로 오름). 1층 것이라 Floor2 레이어가 아니다 (1층을 볼 때도 보임).
    /// 단마다 바닥부터 꽉 찬 상자 → CharacterController가 턱을 그대로 오른다
    /// </summary>
    void BuildStairs()
    {
        var g = Group("Stairs");
        float rise = CenterLayout.StairRise, run = CenterLayout.StairRun, x = CenterLayout.StairX, w = CenterLayout.StairWidth;
        for (int k = 0; k < CenterLayout.StairSteps; k++)
        {
            float top = (k + 1) * rise, z0 = CenterLayout.StairZ0 + k * run;
            Box(g, $"Step_{k:00}", new Vector3(x, top / 2f, z0 + run / 2f), new Vector3(w, top, run), station, true);
        }
        // 안쪽(+x) 난간: 계단 기울기를 따라
        float len = CenterLayout.StairSteps * run, hgt = CenterLayout.FloorY;
        var rail = Box(g, "StairRail", new Vector3(x + w / 2f + 0.03f, hgt / 2f + 0.9f, CenterLayout.StairZ0 + len / 2f), Vector3.one, laneLine, false);
        rail.rotation = Quaternion.Euler(-Mathf.Atan2(hgt, len) * Mathf.Rad2Deg, 0f, 0f);
        rail.localScale = new Vector3(0.06f, 0.06f, Mathf.Sqrt(len * len + hgt * hgt));
    }

    /// <summary>
    /// 2층 냉동 전용 층 (2026-12-09): 건물 전체 슬래브 + 2층 벽(앞벽 도크 문 둘) + 냉동실(AGV 선반, 창구 벽) + 1층과 같은 자리의
    /// 입고 컨베이어·검수 아치·스테이션·피킹 롤러·포장대·출고 컨베이어·출고 확인 아치·로봇셀 + 2층 트럭 데크·트럭 + 오른쪽 램프.
    /// 2층 것은 "Upstairs" 묶음 안에 1층 좌표(y 0)로 지은 뒤 묶음째 FloorY로 올린다. 모두 레이어 Floor2 (FloorView가 층째 숨김).
    /// 냉동실 선반·AGV는 zone = "cold"인 두 번째 StorageController가 그린다 (GridZone.FloorY 높이)
    /// </summary>
    void BuildFloor2()
    {
        var root = Group("Floor2");
        var up = Group("Upstairs", root);
        var zone = StorageGrid.Freezer;
        Rect b = CenterLayout.Building, room = CenterLayout.FreezerRoom, hole = CenterLayout.StairHole;
        Material panel = freezerPanel != null ? freezerPanel : (wallPanel != null ? wallPanel : wall);
        Material shell = wallPanel != null ? wallPanel : wall;
        const float h = WallHeight, t = WallThick, kick = 0.9f, header = 2.2f;
        float slab = CenterLayout.SlabThick;

        // ── 슬래브 (계단 구멍만 뺌) ──
        void Slab(string name, float x0, float x1, float z0, float z1) =>
            NoShadow(Tiled(Box(up, name, new Vector3((x0 + x1) / 2f, -slab / 2f, (z0 + z1) / 2f), new Vector3(x1 - x0, slab, z1 - z0), floor, true)));
        Slab("Slab_Front", b.xMin, b.xMax, b.yMin, hole.yMin);
        Slab("Slab_Back", b.xMin, b.xMax, hole.yMax, b.yMax);
        Slab("Slab_HoleL", b.xMin, hole.xMin, hole.yMin, hole.yMax);
        Slab("Slab_HoleR", hole.xMax, b.xMax, hole.yMin, hole.yMax);
        // 계단 구멍 난간 (+z = 계단 끝으로 나오는 쪽만 열림)
        Box(up, "HoleRail_F", new Vector3(hole.center.x, 0.5f, hole.yMin - 0.03f), new Vector3(hole.width, 1.0f, 0.06f), laneLine, true);
        Box(up, "HoleRail_R", new Vector3(hole.xMax + 0.03f, 0.5f, hole.center.y), new Vector3(0.06f, 1.0f, hole.height), laneLine, true);
        Box(up, "HoleRail_L", new Vector3(hole.xMin - 0.03f, 0.5f, hole.center.y), new Vector3(0.06f, 1.0f, hole.height), laneLine, true);

        // ── 2층 바깥 벽: 옆·뒤 + 앞벽(도크 문 둘) ──
        NoShadow(Tiled(Box(up, "Wall2_L", new Vector3(b.xMin - t / 2f, h / 2f, b.center.y), new Vector3(t, h, b.height), shell, true)));
        NoShadow(Tiled(Box(up, "Wall2_R", new Vector3(b.xMax + t / 2f, h / 2f, b.center.y), new Vector3(t, h, b.height), shell, true)));
        NoShadow(Tiled(Box(up, "Wall2_Back", new Vector3(b.center.x, h / 2f, b.yMax + t / 2f), new Vector3(b.width + 2f * t, h, t), shell, true)));
        float fx = b.xMin;
        int n = 0;
        foreach (float d in new[] { CenterLayout.ColdInboundDoor, CenterLayout.ColdOutboundDoor })
        {
            float x1 = d - CenterLayout.DoorWidth / 2f;
            NoShadow(Tiled(Box(up, $"Wall2_Front_{n++}", new Vector3((fx + x1) / 2f, h / 2f, -t / 2f), new Vector3(x1 - fx, h, t), shell, true)));
            fx = d + CenterLayout.DoorWidth / 2f;
            Tiled(Box(up, $"Lintel2_{d:0}", new Vector3(d, h - 0.3f, -t / 2f), new Vector3(CenterLayout.DoorWidth, 0.6f, t), shell, false));
        }
        NoShadow(Tiled(Box(up, $"Wall2_Front_{n}", new Vector3((fx + b.xMax) / 2f, h / 2f, -t / 2f), new Vector3(b.xMax - fx, h, t), shell, true)));

        // ── 냉동실 (흰 단열 패널) + 창구 벽 ──
        StorageZone(Group("FreezerStorage", up), zone, freezerFloor != null ? freezerFloor : storageFloor, room);
        void WallX(string name, float x0, float x1, float z, float y0, float y1, Material m, bool col = true) =>
            Tiled(Box(up, name, new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, z), new Vector3(x1 - x0, y1 - y0, t), m, col));
        Tiled(Box(up, "Wall_Freezer_L", new Vector3(room.xMin - t / 2f, h / 2f, room.center.y), new Vector3(t, h, room.height + t), panel, true));
        Tiled(Box(up, "Wall_Freezer_R", new Vector3(room.xMax + t / 2f, h / 2f, room.center.y), new Vector3(t, h, room.height + t), panel, true));
        WallX("Wall_Freezer_Back", room.xMin - t, room.xMax + t, room.yMax + t / 2f, 0f, h, panel);
        float zw = room.yMin;
        const float hatch = 1.3f;
        var cuts = new List<(float x0, float x1, bool door)>
        {
            (zone.InboundStop.x - hatch / 2f, zone.InboundStop.x + hatch / 2f, false),
            (CenterLayout.ColdRoomDoorX - CenterLayout.ColdRoomDoorWidth / 2f, CenterLayout.ColdRoomDoorX + CenterLayout.ColdRoomDoorWidth / 2f, true),
            (zone.PickingStop.x - hatch / 2f, zone.PickingStop.x + hatch / 2f, false),
        };
        cuts.Sort((p, q) => p.x0.CompareTo(q.x0));
        float x = room.xMin - t;
        n = 0;
        Material glassMat = glass != null ? glass : screen;
        foreach (var (x0, x1, door) in cuts)
        {
            if (x0 > x + 0.01f)
            {
                WallX($"Window_Kick_{n}", x, x0, zw, 0f, kick, panel);
                WallX($"Window_Glass_{n}", x, x0, zw, kick, header, glassMat);
                WallX($"Window_Header_{n}", x, x0, zw, header, h, panel, false);
                n++;
            }
            WallX($"{(door ? "Door" : "Hatch")}_Header_{x0:0.0}", x0, x1, zw, header, h, panel, false);
            if (!door)
            {
                var nw = new GameObject($"NoWalk_Hatch_{x0:0.0}");
                nw.transform.SetParent(up, false);
                nw.transform.position = new Vector3((x0 + x1) / 2f, header / 2f, zw);
                nw.AddComponent<BoxCollider>().size = new Vector3(x1 - x0, header, t);
            }
            x = x1;
        }
        WallX($"Window_Kick_{n}", x, room.xMax + t, zw, 0f, kick, panel);
        WallX($"Window_Glass_{n}", x, room.xMax + t, zw, kick, header, glassMat);
        WallX($"Window_Header_{n}", x, room.xMax + t, zw, header, h, panel, false);
        for (float mx = room.xMin + 0.4f; mx < room.xMax; mx += 1.0f)
            if (!cuts.Exists(c => mx > c.x0 - 0.05f && mx < c.x1 + 0.05f))
                Box(up, "Mullion", new Vector3(mx, (kick + header) / 2f, zw), new Vector3(0.05f, header - kick, t + 0.02f), station, false);

        // ── 1층과 같은 자리의 작업 흐름 (입고 → 창구 → 피킹 → 포장 → 출고 확인 → 로봇셀) ──
        ConveyorPath(up, "Conveyor_In2", CenterLayout.InboundConveyor, conveyorSegment);
        ToteAt(up, "Tote_FreezerInbound", CenterLayout.InboundConveyor, atEnd: true);
        Vector3 arch = CenterLayout.Stages[0].Position;
        if (!ArchModel(up, "InspectionArch2", arch, alongX: false)) Arch(up, "InspectionArch2", arch, 1.8f, 2.2f, 0.6f, alongX: false);
        StationDesk(up, "Station_FreezerInbound", zone.InboundStop, -1, zone.QueueOffset, zone.QueueCells, false, zone.WorkerOffset);
        StationDesk(up, "Station_FreezerPicking", zone.PickingStop, +1, zone.QueueOffset, zone.QueueCells, false, zone.WorkerOffset);
        ConveyorPath(up, "Conveyor_Picking2", CenterLayout.PickingConveyor, rollerSegment != null ? rollerSegment : conveyorSegment);
        ToteAt(up, "Tote_FreezerPicking", CenterLayout.PickingConveyor, atEnd: false);
        Vector3 pack = CenterLayout.Stages[3].Position;
        Box(up, "ColdPackDesk", pack + new Vector3(0f, 0.45f, 0f), new Vector3(1.8f, 0.9f, 0.8f), station, true);
        Box(up, "ColdBoxCart", pack + new Vector3(-1.6f, 0.5f, 0f), new Vector3(0.8f, 1.0f, 0.6f), panel, true);
        ConveyorPath(up, "Conveyor_Out2", CenterLayout.OutboundConveyor, conveyorSegment);
        Vector3 chk = CenterLayout.Stages[4].Position;
        if (!ArchModel(up, "OutboundCheckArch2", chk, alongX: true)) Arch(up, "OutboundCheckArch2", chk, 1.8f, 2.2f, 0.6f, alongX: true);
        RobotCell(Group("RobotCell2", up));

        // ── 2층 도크: 트럭 데크 위 냉동 탑차 (입고·출고) ──
        Truck(up, CenterLayout.ColdInboundDoor, truckIn, "ColdIn");
        Truck(up, CenterLayout.ColdOutboundDoor, truckOut, "ColdOut");
        Box(up, "Reefer_In", new Vector3(CenterLayout.ColdInboundDoor, 3.4f, -10.2f), new Vector3(1.9f, 1.1f, 0.45f), screen, false);
        Box(up, "Reefer_Out", new Vector3(CenterLayout.ColdOutboundDoor, 3.4f, -10.2f), new Vector3(1.9f, 1.1f, 0.45f), screen, false);
        Rect deck = CenterLayout.TruckDeck;
        NoShadow(Tiled(Box(up, "TruckDeck", new Vector3(deck.center.x, -0.2f, deck.center.y), new Vector3(deck.width, 0.4f, deck.height), yard, true)));
        Box(up, "DeckRail", new Vector3(deck.center.x, 0.55f, deck.yMin + 0.05f), new Vector3(deck.width, 1.1f, 0.1f), laneLine, true);
        for (float cx = deck.xMin + 1f; cx <= deck.xMax; cx += 8f)
            Box(up, "DeckColumn", new Vector3(cx, -CenterLayout.FloorY / 2f, deck.yMin + 0.5f), new Vector3(0.5f, CenterLayout.FloorY - 0.4f, 0.5f), wall, true);

        up.position = Vector3.up * CenterLayout.FloorY;

        // ── 1층 벽 윗부분 (2.5 m ~ 2층 바닥): 2층과 같이 보일 때만 ──
        var shellG = Group("WallsUpper", root);
        float y0 = WallHeight, y1 = CenterLayout.FloorY - slab;
        NoShadow(Tiled(Box(shellG, "WallU_L", new Vector3(b.xMin - t / 2f, (y0 + y1) / 2f, b.center.y), new Vector3(t, y1 - y0, b.height), shell, false)));
        NoShadow(Tiled(Box(shellG, "WallU_R", new Vector3(b.xMax + t / 2f, (y0 + y1) / 2f, b.center.y), new Vector3(t, y1 - y0, b.height), shell, false)));
        NoShadow(Tiled(Box(shellG, "WallU_F", new Vector3(b.center.x, (y0 + y1) / 2f, -t / 2f), new Vector3(b.width + 2f * t, y1 - y0, t), shell, false)));

        // ── 램프: 건물 오른쪽 밖, 뒤(바닥)에서 앞(2층 데크)으로 ──
        Rect r = CenterLayout.Ramp;
        float len = Mathf.Sqrt(r.height * r.height + CenterLayout.FloorY * CenterLayout.FloorY);
        float ang = Mathf.Atan2(CenterLayout.FloorY, r.height) * Mathf.Rad2Deg;
        var ramp = NoShadow(Tiled(Box(root, "Ramp", new Vector3(r.center.x, CenterLayout.FloorY / 2f - 0.2f, r.center.y), new Vector3(r.width, 0.4f, len), yard, true)));
        ramp.rotation = Quaternion.Euler(ang, 0f, 0f);   // +x축으로 돌리면 +z 끝이 내려간다 → 앞(−z)이 높음
        foreach (float side in new[] { r.xMin, r.xMax })
        {
            var rail = Box(root, "RampRail", new Vector3(side, CenterLayout.FloorY / 2f + 0.5f, r.center.y), new Vector3(0.1f, 0.1f, len), laneLine, false);
            rail.rotation = ramp.rotation;
        }

        BuildFlow("Flow_Cold", CenterLayout.ColdFlow, flowCold != null ? flowCold : flowOut);
        built.Find("Flow_Cold").SetParent(root, true);

        int layer = LayerMask.NameToLayer(FloorView.LayerName);
        if (layer >= 0) StorageController.SetLayer(root, layer);
        else Debug.LogWarning($"[Graybox] 레이어 {FloorView.LayerName}가 없어 2층을 층째 숨길 수 없음");
    }

    static Transform NoShadow(Transform t)
    {
        var r = t.GetComponent<Renderer>();
        if (r != null) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return t;
    }

    /// <summary>컨베이어 없는 창구에서 작업자 옆(side −1 왼쪽 / +1 오른쪽)에 토트를 올려 둘 작은 카트. 토트 이름은 StationWorker.toteName</summary>
    void ToteCart(Transform g, string name, Vector3 worker, int side)
    {
        Vector3 at = worker + new Vector3(side * 0.95f, 0f, 0f);
        Box(g, name + "_Cart", at + new Vector3(0f, 0.38f, 0f), new Vector3(0.7f, 0.76f, 0.5f), station, true);
        if (tote == null) return;
        var tt = Instantiate(tote, at + Vector3.up * CenterLayout.BeltTopY, Quaternion.LookRotation(new Vector3(side, 0f, 0f)), g);
        tt.name = name;
    }

    void BuildOutbound()
    {
        var g = Group("Outbound");
        // 3 피킹 스테이션
        StationDesk(g, "Station_Picking", CenterLayout.PickingStop, toteSide: +1);
        // 피킹 컨베이어 (롤러): 작업자 오른쪽에서 주문 토트를 받아 포장대까지
        ConveyorPath(g, "Conveyor_Picking", CenterLayout.PickingConveyor, rollerSegment != null ? rollerSegment : conveyorSegment);
        ToteAt(g, "Tote_Picking", CenterLayout.PickingConveyor, atEnd: false);

        // 4 포장: 작업대 + 상자 카트
        Vector3 pack = CenterLayout.Stages[3].Position;
        Box(g, "PackDesk", pack + new Vector3(0f, 0.45f, 0f), new Vector3(1.8f, 0.9f, 0.8f), station, true);
        Box(g, "PackCart", pack + new Vector3(-1.6f, 0.5f, 0f), new Vector3(0.8f, 1.0f, 0.6f), wall, true);

        // 출고 컨베이어: 포장대 앞 x 11.4 ~ 로봇셀 픽업 24.7, z 11
        ConveyorPath(g, "Conveyor_Out", CenterLayout.OutboundConveyor, conveyorSegment);

        // 5 출고 확인 부스: 컨베이어를 가로지르는 아치
        Vector3 chk = CenterLayout.Stages[4].Position;
        if (!ArchModel(g, "OutboundCheckArch", chk, alongX: true))
        {
            Arch(g, "OutboundCheckArch", chk, 1.8f, 2.2f, 0.6f, alongX: true);
            Box(g, "Cam_Top", chk + new Vector3(0f, 2.05f, 0f), new Vector3(0.35f, 0.2f, 0.25f), screen, false);
        }
    }

    void BuildRobotCell() => RobotCell(Group("RobotCell"));

    /// <summary>로봇셀 펜스·받침대 (1층 좌표 그대로, g를 옮기면 2층에도)</summary>
    void RobotCell(Transform g)
    {
        Rect cell = System.Array.Find(CenterLayout.Zones, z => z.Kind == CenterLayout.ZoneKind.Cell).Area;
        const float h = 1.8f, t = 0.05f, gap = 1.2f;   // 컨베이어가 들어오는 왼쪽 벽 틈
        float conveyorZ = 11f;

        // 펜스 구간 (시작점 → 끝점). 왼쪽 벽은 컨베이어 자리만 비움
        float zTop = conveyorZ + gap / 2f, zBot = conveyorZ - gap / 2f;
        Vector3 P(float x, float z) => new Vector3(x, 0f, z);
        FenceRun(g, "Fence_F", P(cell.xMin, cell.yMax), P(cell.xMax, cell.yMax), h, t);
        FenceRun(g, "Fence_R", P(cell.xMax, cell.yMax), P(cell.xMax, cell.yMin), h, t);
        FenceRun(g, "Fence_B", P(cell.xMax, cell.yMin), P(cell.xMin, cell.yMin), h, t);
        FenceRun(g, "Fence_L2", P(cell.xMin, cell.yMin), P(cell.xMin, zBot), h, t);
        FenceRun(g, "Fence_L1", P(cell.xMin, zTop), P(cell.xMin, cell.yMax), h, t);
        // 로봇 받침대 (로봇팔은 4단계에서 올림) + 픽업 지점
        Box(g, "RobotPedestal", new Vector3(26.6f, 0.3f, 12.5f), new Vector3(0.9f, 0.6f, 0.9f), station, true);
        // 펜스 기둥 (안전 노랑). 모델 패널은 기둥이 붙어 있어 틈 쪽 끝 기둥만 더한다
        Vector2[] posts = fencePanel != null
            ? new[] { new Vector2(cell.xMin, zBot) }
            : new[] { new Vector2(cell.xMin, cell.yMin), new Vector2(cell.xMin, cell.yMax), new Vector2(cell.xMax, cell.yMin), new Vector2(cell.xMax, cell.yMax) };
        foreach (var c in posts)
            Box(g, "FencePost", new Vector3(c.x, h / 2f, c.y), new Vector3(0.04f, h, 0.04f), laneLine, false);
    }

    void BuildSorting()
    {
        var g = Group("Sorting");
        // 롤테이너 두 줄, 가운데 z 5 통로 (출고 흐름선이 지나감)
        foreach (float z in new[] { 6.2f, 3.8f })
            for (float x = 13f; x <= 21.01f; x += 1.6f)
            {
                if (rollContainer != null)
                {
                    var rc = Instantiate(rollContainer, new Vector3(x, 0f, z), Quaternion.identity, g);
                    rc.name = "RollContainer";
                }
                else Box(g, "RollContainer", new Vector3(x, 0.85f, z), new Vector3(1.04f, 1.7f, 0.84f), fence, true);
            }
    }

    void BuildControl()
    {
        var g = Group("Control");
        Vector3 p = CenterLayout.Stages[6].Position;
        Box(g, "Screen", new Vector3(p.x, p.y, CenterLayout.Building.yMax - 0.08f), new Vector3(9f, 4.5f, 0.1f), screen, false);
    }

    // ───────────── 흐름선 ─────────────

    /// <summary>바닥 위 굵은 선 + 일정 간격 꺾쇠(›) 화살표</summary>
    void BuildFlow(string name, Vector3[] points, Material mat)
    {
        var g = Group(name);
        var lr = g.gameObject.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.positionCount = points.Length;
        for (int i = 0; i < points.Length; i++) lr.SetPosition(i, points[i] + Vector3.up * FlowY);
        lr.widthMultiplier = FlowWidth;
        lr.numCornerVertices = 2;
        lr.alignment = LineAlignment.TransformZ;            // 바닥에 눕힘 (아래 회전과 함께)
        g.rotation = Quaternion.Euler(90f, 0f, 0f);
        lr.sharedMaterial = mat;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;

        float carry = ChevronGap / 2f;
        for (int i = 0; i + 1 < points.Length; i++)
        {
            Vector3 a = points[i], b = points[i + 1];
            float len = Vector3.Distance(a, b);
            Vector3 dir = (b - a) / len;
            for (float s = carry; s < len; s += ChevronGap) Chevron(g, a + dir * s, dir, mat);
            carry = len < carry ? carry - len : ChevronGap - (len - carry) % ChevronGap;
        }
    }

    void Chevron(Transform g, Vector3 at, Vector3 dir, Material mat)
    {
        var c = Group("Chevron", g);
        c.SetPositionAndRotation(at + Vector3.up * (FlowY + 0.01f), Quaternion.LookRotation(dir));
        foreach (float side in new[] { -1f, 1f })
        {
            var arm = Box(c, "Arm", Vector3.zero, new Vector3(0.09f, 0.01f, 0.55f), mat, false);
            arm.localPosition = new Vector3(side * 0.17f, 0f, -0.18f);
            arm.localRotation = Quaternion.Euler(0f, -side * 40f, 0f);
        }
    }

    // ───────────── 도우미 ─────────────

    /// <summary>
    /// 꺾은 컨베이어. 가운데 점마다 직각 코너 칸(0.8 × 0.8)을 놓고, 곧은 구간은 코너 칸 가장자리까지만 토막으로 채운다.
    /// 코너 모델은 "+z로 들어와 +x로 나감"이라, 나가는 방향이 반대(왼쪽으로 꺾임)면 x를 뒤집어 쓴다.
    /// </summary>
    void ConveyorPath(Transform g, string name, Vector3[] pts, GameObject segment)
    {
        var path = Group(name, g);
        float half = CenterLayout.ConveyorWidth / 2f;
        for (int i = 0; i + 1 < pts.Length; i++)
        {
            Vector3 a = pts[i], b = pts[i + 1], dir = (b - a).normalized;
            if (i > 0) a += dir * half;                    // 앞 코너 칸 끝에서 시작
            if (i + 2 < pts.Length) b -= dir * half;       // 다음 코너 칸 앞에서 멈춤
            Conveyor(path, $"Run_{i}", a, b, segment);
        }
        for (int i = 1; i + 1 < pts.Length; i++)
        {
            Vector3 inDir = (pts[i] - pts[i - 1]).normalized, outDir = (pts[i + 1] - pts[i]).normalized;
            if (conveyorCorner != null)
            {
                var c = Instantiate(conveyorCorner, pts[i], Quaternion.LookRotation(inDir), path);
                c.name = $"Corner_{i}";
                if (Vector3.Dot(c.transform.right, outDir) < 0f) c.transform.localScale = new Vector3(-1f, 1f, 1f);
                c.isStatic = true;
                // 충돌은 따로 (BoxCollider는 음수 스케일을 싫어함)
                var col = new GameObject($"Corner_{i}_Collider");
                col.transform.SetParent(path, false);
                col.transform.position = pts[i] + Vector3.up * 0.42f;
                col.AddComponent<BoxCollider>().size = new Vector3(0.8f, 0.84f, 0.8f);
            }
            else
            {
                Box(path, $"Corner_{i}_Belt", pts[i] + Vector3.up * 0.76f, new Vector3(0.8f, 0.08f, 0.8f), conveyor, false);
                Box(path, $"Corner_{i}_Frame", pts[i] + Vector3.up * 0.36f, new Vector3(0.7f, 0.72f, 0.7f), station, true);
            }
        }
    }

    /// <summary>컨베이어 끝(또는 시작)에 놓인 토트 하나. 긴 변이 진행 방향</summary>
    void ToteAt(Transform g, string name, Vector3[] pts, bool atEnd)
    {
        if (tote == null) return;
        Vector3 edge = atEnd ? pts[pts.Length - 1] : pts[0];
        Vector3 inner = atEnd ? pts[pts.Length - 2] : pts[1];
        Vector3 dir = (edge - inner).normalized;               // 컨베이어 끝 바깥쪽
        var t = Instantiate(tote, edge - dir * 0.35f + Vector3.up * CenterLayout.BeltTopY, Quaternion.LookRotation(dir), g);
        t.name = name;
    }

    void Conveyor(Transform g, string name, Vector3 from, Vector3 to, GameObject segment = null)
    {
        if (segment == null) segment = conveyorSegment;
        Vector3 mid = (from + to) / 2f;
        float len = Vector3.Distance(from, to);
        bool alongX = Mathf.Abs(to.x - from.x) > Mathf.Abs(to.z - from.z);
        if (segment != null)
        {
            // 1 m 토막을 이어 붙인다. 길이가 정수 m가 아니면 토막을 z로 조금 늘린다 (예: 16.7 m → 17토막 × 0.982 m)
            var c = Group(name, g);
            int n = Mathf.Max(1, Mathf.CeilToInt(len - 1e-3f));
            float seg = len / n;
            Vector3 dir = (to - from) / len;
            for (int i = 0; i < n; i++)
            {
                var s = Instantiate(segment, from + dir * (seg * (i + 0.5f)), Quaternion.LookRotation(dir), c);
                s.name = $"Segment_{i:00}";
                s.transform.localScale = new Vector3(1f, 1f, seg);
                s.isStatic = true;
            }
            // 충돌은 토막마다가 아니라 컨베이어 전체에 상자 하나 (1인칭이 못 넘어가게)
            var col = new GameObject("Collider");
            col.transform.SetParent(c, false);
            col.transform.SetPositionAndRotation(mid + Vector3.up * 0.42f, Quaternion.LookRotation(dir));
            col.AddComponent<BoxCollider>().size = new Vector3(0.8f, 0.84f, len);
            return;
        }
        Vector3 size = alongX ? new Vector3(len, 0.08f, 0.8f) : new Vector3(0.8f, 0.08f, len);
        Box(g, name + "_Belt", mid + Vector3.up * 0.76f, size, conveyor, false);
        // 옆판 + 다리 (아래쪽 몸통 하나로)
        Vector3 body = alongX ? new Vector3(len, 0.72f, 0.7f) : new Vector3(0.7f, 0.72f, len);
        Box(g, name + "_Frame", mid + Vector3.up * 0.36f, body, station, true);
    }

    /// <summary>컨베이어를 가로지르는 ㄷ자 아치. alongX = 컨베이어가 x 방향</summary>
    void Arch(Transform g, string name, Vector3 at, float width, float height, float depth, bool alongX)
    {
        var a = Group(name, g);
        a.position = at;
        a.rotation = alongX ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;   // 기둥이 컨베이어 양옆에 서도록
        const float post = 0.12f;
        Box(a, "Post_L", new Vector3(-width / 2f, height / 2f, 0f), new Vector3(post, height, depth), station, true, local: true);
        Box(a, "Post_R", new Vector3(width / 2f, height / 2f, 0f), new Vector3(post, height, depth), station, true, local: true);
        Box(a, "Beam", new Vector3(0f, height - post / 2f, 0f), new Vector3(width + post, post, depth), station, false, local: true);
    }

    /// <summary>검수·출고 확인 아치 모델 (SM_InspectionArch). 없으면 false → 큐브 아치</summary>
    bool ArchModel(Transform g, string name, Vector3 at, bool alongX)
    {
        if (inspectionArch == null) return false;
        var a = Instantiate(inspectionArch, at, alongX ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity, g);
        a.name = name;
        a.isStatic = true;
        // 기둥 두 개만 막는다 (가운데는 컨베이어가 지나감)
        foreach (float x in new[] { -0.9f, 0.9f })
        {
            var bc = a.AddComponent<BoxCollider>();
            bc.center = new Vector3(x, 1.1f, 0f);
            bc.size = new Vector3(0.2f, 2.2f, 0.7f);
        }
        return true;
    }

    /// <summary>
    /// 펜스 한 구간 a → b. 모델 패널(폭 1 m)을 이어 붙이고 마지막 패널 폭을 맞춘다.
    /// 패널 로컬 +x가 진행 방향이라 기둥(패널 왼쪽 끝)이 구간 시작점에 선다 → 끝점 기둥은 다음 구간이 세운다.
    /// </summary>
    void FenceRun(Transform g, string name, Vector3 a, Vector3 b, float h, float t)
    {
        float len = Vector3.Distance(a, b);
        Vector3 dir = (b - a) / len;
        var rot = Quaternion.LookRotation(Vector3.Cross(dir, Vector3.up));   // 로컬 +x = dir
        if (fencePanel == null)
        {
            var box = Box(g, name, (a + b) / 2f + Vector3.up * h / 2f, new Vector3(len, h, t), fence, true);
            box.rotation = rot;
            return;
        }
        var run = Group(name, g);
        int n = Mathf.Max(1, Mathf.CeilToInt(len - 0.05f));
        float w = len / n;
        for (int i = 0; i < n; i++)
        {
            var p = Instantiate(fencePanel, a + dir * (w * (i + 0.5f)), rot, run);
            p.name = $"Panel_{i:00}";
            p.transform.localScale = new Vector3(w, 1f, 1f);
            p.isStatic = true;
        }
        var col = new GameObject("Collider");
        col.transform.SetParent(run, false);
        col.transform.SetPositionAndRotation((a + b) / 2f + Vector3.up * h / 2f, rot);
        col.AddComponent<BoxCollider>().size = new Vector3(len, h, t);
    }

    /// <summary>
    /// AGV 정차 칸(노란 테두리) + 작업자 자리 + 작은 작업대·모니터.
    /// 작업자는 선반 A면 바로 앞(WorkerOffset)에 서고, 한쪽(toteSide, −1 = 왼쪽 / +1 = 오른쪽)은 컨베이어 끝 토트, 반대쪽은 작업대
    /// </summary>
    void StationDesk(Transform g, string name, Vector3 stop, int toteSide) =>
        StationDesk(g, name, stop, toteSide, CenterLayout.StationQueueOffset, CenterLayout.StationQueueCells, true, CenterLayout.WorkerOffset);

    void StationDesk(Transform g, string name, Vector3 stop, int toteSide, Vector3 queueOffset, int queueCells, bool lightFrame, Vector3 workerOffset)
    {
        var s = Group(name, g);
        const float cell = 1.1f, line = 0.06f;
        Box(s, "Stop_F", stop + new Vector3(0f, 0.012f, cell / 2f), new Vector3(cell, 0.004f, line), laneLine, false);
        Box(s, "Stop_B", stop + new Vector3(0f, 0.012f, -cell / 2f), new Vector3(cell, 0.004f, line), laneLine, false);
        Box(s, "Stop_L", stop + new Vector3(-cell / 2f, 0.012f, 0f), new Vector3(line, 0.004f, cell), laneLine, false);
        Box(s, "Stop_R", stop + new Vector3(cell / 2f, 0.012f, 0f), new Vector3(line, 0.004f, cell), laneLine, false);
        // 대기 칸 (정차 칸 옆으로 한 줄, 다음 선반들이 기다리는 곳): 앞뒤 선만
        for (int i = 0; i < queueCells; i++)
        {
            Vector3 queue = stop + queueOffset * (i + 1);
            Box(s, $"Queue_{i}_F", queue + new Vector3(0f, 0.012f, cell / 2f), new Vector3(cell, 0.004f, line), laneLine, false);
            Box(s, $"Queue_{i}_B", queue + new Vector3(0f, 0.012f, -cell / 2f), new Vector3(cell, 0.004f, line), laneLine, false);
        }
        Vector3 worker = stop + workerOffset;
        float toward = Mathf.Sign(workerOffset.z);   // 작업자 쪽 (상온 −1)
        Vector3 desk = worker + new Vector3(-toteSide * 1.15f, 0f, 0f);
        Box(s, "WorkerMat", worker + new Vector3(0f, 0.01f, 0f), new Vector3(0.9f, 0.02f, 0.7f), wall, false);   // 작업자 발판
        Box(s, "Desk", desk + new Vector3(0f, 0.45f, 0f), new Vector3(0.9f, 0.9f, 0.6f), station, true);
        Box(s, "Monitor", desk + new Vector3(0f, 1.15f, -toward * 0.15f), new Vector3(0.5f, 0.35f, 0.04f), screen, false);
        // 선반 쪽 투광 프레임 (pick-to-light 느낌)
        if (lightFrame) Box(s, "LightFrame", stop + new Vector3(0f, 2.2f, toward * 0.8f), new Vector3(1.4f, 0.08f, 0.08f), laneLine, false);
    }

    Transform Group(string name, Transform parent = null)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent != null ? parent : built, false);
        return t;
    }

    Transform Box(Transform parent, string name, Vector3 pos, Vector3 size, Material mat, bool collider, bool local = false)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        if (!collider) DestroyImmediate(go.GetComponent<Collider>());
        var t = go.transform;
        t.SetParent(parent, false);
        if (local) t.localPosition = pos; else t.position = pos;
        t.localScale = size;
        if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
        go.isStatic = true;
        return t;
    }
}
