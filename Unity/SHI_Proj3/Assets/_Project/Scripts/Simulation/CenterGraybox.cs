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
    [SerializeField] Material wall;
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

    [Header("프리팹 (없으면 큐브)")]
    [SerializeField] GameObject rollContainer;   // SM_RollContainer
    [SerializeField] GameObject conveyorSegment; // SM_Conveyor_1m (z −0.5 ~ 0.5, 벨트 윗면 0.8)
    [SerializeField] GameObject fencePanel;      // SM_FencePanel (x −0.5 ~ 0.5, 왼쪽 끝에 기둥, 높이 1.8)
    [SerializeField] GameObject inspectionArch;  // SM_InspectionArch (컨베이어가 z 방향, 기둥 x ±0.9, 카메라 3대)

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
    }

    // ───────────── 구역별 ─────────────

    void BuildFloors()
    {
        var g = Group("Floors");
        Rect b = CenterLayout.Building;
        Box(g, "Floor", new Vector3(b.center.x, -0.05f, b.center.y), new Vector3(b.width, 0.1f, b.height), floor, true);
        Box(g, "Yard", new Vector3(0f, -0.06f, -6f), new Vector3(CenterLayout.Bounds.width, 0.1f, 12f), yard, true);
    }

    void BuildWalls()
    {
        var g = Group("Walls");
        Rect b = CenterLayout.Building;
        // 옆벽·뒷벽 (뒷벽은 관제 화면을 걸려고 높게)
        Box(g, "Wall_L", new Vector3(b.xMin - WallThick / 2f, WallHeight / 2f, b.center.y), new Vector3(WallThick, WallHeight, b.height), wall, true);
        Box(g, "Wall_R", new Vector3(b.xMax + WallThick / 2f, WallHeight / 2f, b.center.y), new Vector3(WallThick, WallHeight, b.height), wall, true);
        Box(g, "Wall_Back", new Vector3(b.center.x, BackWallHeight / 2f, b.yMax + WallThick / 2f), new Vector3(b.width + 2f * WallThick, BackWallHeight, WallThick), wall, true);

        // 앞벽: 문 자리를 빼고 조각으로
        var doors = new List<float>();
        doors.AddRange(CenterLayout.InboundDoors);
        doors.AddRange(CenterLayout.OutboundDoors);
        doors.Sort();
        float x = b.xMin;
        int n = 0;
        foreach (float d in doors)
        {
            float x1 = d - CenterLayout.DoorWidth / 2f;
            if (x1 > x) WallSegment(g, $"Wall_Front_{n++}", x, x1);
            x = d + CenterLayout.DoorWidth / 2f;
            // 문 위 상인방
            Box(g, $"Lintel_{d:0}", new Vector3(d, WallHeight - 0.3f, -WallThick / 2f), new Vector3(CenterLayout.DoorWidth, 0.6f, WallThick), wall, false);
        }
        WallSegment(g, $"Wall_Front_{n}", x, b.xMax);
    }

    void WallSegment(Transform g, string name, float x0, float x1) =>
        Box(g, name, new Vector3((x0 + x1) / 2f, WallHeight / 2f, -WallThick / 2f), new Vector3(x1 - x0, WallHeight, WallThick), wall, true);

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
        // 입고 컨베이어 x −17, z 1 ~ 10 (벨트 윗면 0.8 m)
        Conveyor(g, "Conveyor_In", new Vector3(-17f, 0f, 1f), new Vector3(-17f, 0f, 10f));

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
        StationDesk(g, "Station_Inbound", CenterLayout.InboundStop);
    }

    void BuildStorage()
    {
        var g = Group("StorageZone");
        float w = StorageGrid.XMax - StorageGrid.XMin, d = StorageGrid.ZBack - StorageGrid.ZFront;
        var center = new Vector3((StorageGrid.XMin + StorageGrid.XMax) / 2f, 0.004f, (StorageGrid.ZFront + StorageGrid.ZBack) / 2f);
        Box(g, "StorageFloor", center, new Vector3(w, 0.008f, d), storageFloor, false);

        // 레인 가운데 노란 선
        foreach (float z in StorageGrid.HorizontalLaneZs())
            Box(g, $"Lane_Z{z:0.0}", new Vector3(center.x, 0.012f, z), new Vector3(w, 0.004f, 0.06f), laneLine, false);
        foreach (float x in StorageGrid.VerticalLaneXs())
            Box(g, $"Lane_X{x:0.0}", new Vector3(x, 0.012f, center.z), new Vector3(0.06f, 0.004f, d), laneLine, false);

        // 1인칭: 레인은 걸어 다니고 선반 블록만 막는다 (렌더러 없는 투명 벽, 블록마다 하나).
        // 벽은 블록 바깥 선이 아니라 선반 바깥 면에 맞춘다 (칸 1.2 − 선반 1.02 = 양쪽 9 cm 안쪽) → 레인 폭이 실제로 1.38 m
        // AGV와 마주치면 AGV가 멈춘다 (AgvShelfCarrier 안전 정지)
        float inset = (StorageGrid.SlotX - StorageGrid.RackSize.x) / 2f;
        var walls = new GameObject("NoWalk_ShelfBlocks").transform;
        walls.SetParent(g, false);
        for (int r = 0; r < StorageGrid.BlockRows; r++)
            for (int c = 0; c < StorageGrid.BlockCols; c++)
            {
                Rect b = StorageGrid.BlockRect(r, c);
                var block = new GameObject($"Block_R{r + 1}C{c + 1}");
                block.transform.SetParent(walls, false);
                block.transform.position = new Vector3(b.center.x, 1.5f, b.center.y);
                block.AddComponent<BoxCollider>().size = new Vector3(b.width - 2f * inset, 3f, b.height - 2f * inset);
            }
    }

    void BuildOutbound()
    {
        var g = Group("Outbound");
        // 3 피킹 스테이션
        StationDesk(g, "Station_Picking", CenterLayout.PickingStop);

        // 4 포장: 작업대 + 상자 카트
        Vector3 pack = CenterLayout.Stages[3].Position;
        Box(g, "PackDesk", pack + new Vector3(0f, 0.45f, 0f), new Vector3(1.8f, 0.9f, 0.8f), station, true);
        Box(g, "PackCart", pack + new Vector3(-1.6f, 0.5f, 0f), new Vector3(0.8f, 1.0f, 0.6f), wall, true);

        // 출고 컨베이어 x 8 ~ 24.7, z 11 (로봇셀 픽업 지점까지)
        Conveyor(g, "Conveyor_Out", new Vector3(8f, 0f, 11f), new Vector3(24.7f, 0f, 11f));

        // 5 출고 확인 부스: 컨베이어를 가로지르는 아치
        Vector3 chk = CenterLayout.Stages[4].Position;
        if (!ArchModel(g, "OutboundCheckArch", chk, alongX: true))
        {
            Arch(g, "OutboundCheckArch", chk, 1.8f, 2.2f, 0.6f, alongX: true);
            Box(g, "Cam_Top", chk + new Vector3(0f, 2.05f, 0f), new Vector3(0.35f, 0.2f, 0.25f), screen, false);
        }
    }

    void BuildRobotCell()
    {
        var g = Group("RobotCell");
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

    void Conveyor(Transform g, string name, Vector3 from, Vector3 to)
    {
        Vector3 mid = (from + to) / 2f;
        float len = Vector3.Distance(from, to);
        bool alongX = Mathf.Abs(to.x - from.x) > Mathf.Abs(to.z - from.z);
        if (conveyorSegment != null)
        {
            // 1 m 토막을 이어 붙인다. 길이가 정수 m가 아니면 토막을 z로 조금 늘린다 (예: 16.7 m → 17토막 × 0.982 m)
            var c = Group(name, g);
            int n = Mathf.Max(1, Mathf.CeilToInt(len - 1e-3f));
            float seg = len / n;
            Vector3 dir = (to - from) / len;
            for (int i = 0; i < n; i++)
            {
                var s = Instantiate(conveyorSegment, from + dir * (seg * (i + 0.5f)), Quaternion.LookRotation(dir), c);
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

    /// <summary>AGV 정차 칸(노란 테두리) + 작업자 쪽 작업대·모니터</summary>
    void StationDesk(Transform g, string name, Vector3 stop)
    {
        var s = Group(name, g);
        const float cell = 1.1f, line = 0.06f;
        Box(s, "Stop_F", stop + new Vector3(0f, 0.012f, cell / 2f), new Vector3(cell, 0.004f, line), laneLine, false);
        Box(s, "Stop_B", stop + new Vector3(0f, 0.012f, -cell / 2f), new Vector3(cell, 0.004f, line), laneLine, false);
        Box(s, "Stop_L", stop + new Vector3(-cell / 2f, 0.012f, 0f), new Vector3(line, 0.004f, cell), laneLine, false);
        Box(s, "Stop_R", stop + new Vector3(cell / 2f, 0.012f, 0f), new Vector3(line, 0.004f, cell), laneLine, false);
        // 작업대는 정차 칸 앞(−z, 도크 쪽), 작업자는 그 앞에 선다
        Box(s, "Desk", stop + new Vector3(0f, 0.45f, -1.3f), new Vector3(1.4f, 0.9f, 0.6f), station, true);
        Box(s, "Monitor", stop + new Vector3(0.9f, 1.25f, -1.3f), new Vector3(0.5f, 0.35f, 0.04f), screen, false);
        // 선반 쪽 투광 프레임 (pick-to-light 느낌)
        Box(s, "LightFrame", stop + new Vector3(0f, 2.2f, -0.8f), new Vector3(1.4f, 0.08f, 0.08f), laneLine, false);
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
