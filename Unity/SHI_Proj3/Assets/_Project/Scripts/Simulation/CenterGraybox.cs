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
        BuildRoof();
        BuildLighting();
    }

    // ───────────── 조명 (굽기) ─────────────

    /// <summary>
    /// 실사 느낌용 조명 (2026-12-10). WebGL URP는 실시간 간접광·화면 반사가 없어서 미리 굽는다:
    ///  - 천장(지붕 슬래브 밑) 선형 LED 조명 판 + 판마다 Rect area light (Baked 전용 → 실행 중 비용 0)
    ///    조명 판은 Roof 레이어 (위에서 내려다볼 때 지붕과 같이 숨어서 화면을 가리지 않음)
    ///  - 라이트 프로브 격자 (움직이는 AGV·상자·사람이 구운 빛을 받음)
    ///  - 반사 프로브 (건물 하나, 상자 투영): 반질한 바닥에 조명·물건이 비침
    /// 그레이박스를 다시 지으면(Build Graybox) 조명도 다시 구워야 한다 (Window ▸ Rendering ▸ Lighting ▸ Generate Lighting)
    /// </summary>
    void BuildLighting()
    {
        var g = Group("Lighting");
        Rect b = CenterLayout.Building;
        float ceiling = CenterLayout.CeilingY;   // 지붕 슬래브 밑면
        int roof = LayerMask.NameToLayer(RoofView.LayerName);

        var fixtures = Group("CeilingLights", g);
        int nx = Mathf.FloorToInt(b.width / lightSpacing.x), nz = Mathf.FloorToInt(b.height / lightSpacing.y);
        float x0 = b.center.x - (nx - 1) * lightSpacing.x / 2f, z0 = b.center.y - (nz - 1) * lightSpacing.y / 2f;
        for (int i = 0; i < nx; i++)
            for (int k = 0; k < nz; k++)
            {
                var at = new Vector3(x0 + i * lightSpacing.x, ceiling - 0.05f, z0 + k * lightSpacing.y);
                var panel = NoShadow(Box(fixtures, $"Light_{i}_{k}", at, new Vector3(2.4f, 0.06f, 0.3f), lightPanel != null ? lightPanel : screen, false));
                if (roof >= 0) panel.gameObject.layer = roof;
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

        // 라이트 프로브: 높이 0.6, 2.4 m, 4 m 간격
        var probes = new GameObject("LightProbes").AddComponent<LightProbeGroup>();
        probes.transform.SetParent(g, false);
        var pts = new List<Vector3>();
        foreach (float h in new[] { 0.6f, 2.4f })
            for (float x = b.xMin + 2f; x <= b.xMax - 1.9f; x += 4f)
                for (float z = b.yMin + 2f; z <= b.yMax - 1.9f; z += 4f)
                    pts.Add(new Vector3(x, h, z));
#if UNITY_EDITOR
        probes.probePositions = pts.ToArray();                // 에디터 전용 (플레이어 빌드는 구운 프로브 데이터를 쓴다)
#endif

        // 반사 프로브: 바닥 ~ 천장
        ReflectionBox(g, "Reflection", new Vector3(b.center.x, ceiling / 2f, b.center.y), new Vector3(b.width, ceiling, b.height));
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

    void BuildStorage() => StorageZone(Group("StorageZone"), StorageGrid.Ambient, storageFloor);

    /// <summary>
    /// 보관 구역 하나: QR 바닥 + 레인 가운데 노란 선 + 선반 블록마다 투명 벽.
    /// </summary>
    void StorageZone(Transform g, GridZone zone, Material floorMat)
    {
        Rect area = zone.Area;
        float w = area.width, d = area.height;
        var center = new Vector3(area.center.x, 0.004f, area.center.y);
        Box(g, "StorageFloor", center, new Vector3(w, 0.008f, d), floorMat, false);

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
    /// 지붕 (레이어 Roof, RoofView가 위에서 볼 때 숨김): 건물 전체 슬래브(윗면 RoofY) + 벽 윗부분(2.5 m ~ 천장).
    /// 벽은 2.5 m만 늘 보이게 두고(위에서 내려다볼 때 안이 보이게) 그 위는 천장 밑에 있을 때만 보인다.
    /// 조명을 굽는 동안에도 켜져 있어서 하늘빛이 들어오지 않고 천장 조명만으로 밝아진다
    /// </summary>
    void BuildRoof()
    {
        var root = Group("Roof");
        Rect b = CenterLayout.Building;
        Material shell = wallPanel != null ? wallPanel : wall;
        const float t = WallThick;
        float slab = CenterLayout.RoofThick, y0 = WallHeight, y1 = CenterLayout.CeilingY;
        NoShadow(Tiled(Box(root, "RoofSlab", new Vector3(b.center.x, CenterLayout.RoofY - slab / 2f, b.center.y), new Vector3(b.width + 2f * t, slab, b.height + 2f * t), floor, true)));
        NoShadow(Tiled(Box(root, "WallU_L", new Vector3(b.xMin - t / 2f, (y0 + y1) / 2f, b.center.y), new Vector3(t, y1 - y0, b.height), shell, false)));
        NoShadow(Tiled(Box(root, "WallU_R", new Vector3(b.xMax + t / 2f, (y0 + y1) / 2f, b.center.y), new Vector3(t, y1 - y0, b.height), shell, false)));
        NoShadow(Tiled(Box(root, "WallU_F", new Vector3(b.center.x, (y0 + y1) / 2f, -t / 2f), new Vector3(b.width + 2f * t, y1 - y0, t), shell, false)));

        int layer = LayerMask.NameToLayer(RoofView.LayerName);
        if (layer >= 0) StorageController.SetLayer(root, layer);
        else Debug.LogWarning($"[Graybox] 레이어 {RoofView.LayerName}가 없어 위에서 볼 때 지붕을 숨길 수 없음");
    }

    static Transform NoShadow(Transform t)
    {
        var r = t.GetComponent<Renderer>();
        if (r != null) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return t;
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

    /// <summary>로봇셀 펜스·받침대</summary>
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
    void StationDesk(Transform g, string name, Vector3 stop, int toteSide)
    {
        Vector3 queueOffset = CenterLayout.StationQueueOffset, workerOffset = CenterLayout.WorkerOffset;
        int queueCells = CenterLayout.StationQueueCells;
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
        float toward = Mathf.Sign(workerOffset.z);   // 작업자 쪽 (−1)
        Vector3 desk = worker + new Vector3(-toteSide * 1.15f, 0f, 0f);
        Box(s, "WorkerMat", worker + new Vector3(0f, 0.01f, 0f), new Vector3(0.9f, 0.02f, 0.7f), wall, false);   // 작업자 발판
        Box(s, "Desk", desk + new Vector3(0f, 0.45f, 0f), new Vector3(0.9f, 0.9f, 0.6f), station, true);
        Box(s, "Monitor", desk + new Vector3(0f, 1.15f, -toward * 0.15f), new Vector3(0.5f, 0.35f, 0.04f), screen, false);
        // 선반 쪽 투광 프레임 (pick-to-light 느낌)
        Box(s, "LightFrame", stop + new Vector3(0f, 2.2f, toward * 0.8f), new Vector3(1.4f, 0.08f, 0.08f), laneLine, false);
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
