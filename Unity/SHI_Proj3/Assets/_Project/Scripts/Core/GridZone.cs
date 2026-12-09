using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// AGV 보관 구역 하나(QR 그리드 + 일방통행 레인 + 스테이션 정차 칸 + 주차 자리). 순수 C#, 단위 m, 월드 좌표.
/// 상온 구역(StorageGrid.Ambient)과 냉동 구역(StorageGrid.Freezer)이 각각 하나씩 가진다.
/// **두 구역 사이에는 레인이 없다** (냉동 구역 가이드 2026-12-09): 경로·AGV·선반은 자기 구역 안에서만 움직인다.
///
/// 배치 (StorageGrid 문서와 같음):
///   블록 = SlotsX(x) × SlotsZ(z) 칸, 블록 BlockCols열 × BlockRows줄, 블록 사이 레인 1칸.
///   앞줄 칸(j = 0)은 블록 앞(−z) 레인, 뒷줄 칸(j = 1)은 블록 뒤(+z) 레인에서 들어간다.
///   보관 구역 양옆 바깥 둘레 레인(XMin − PerimeterOffset, XMax + PerimeterOffset)이 가로 레인들을 고리로 잇는다.
/// 방향 Dir: +1이면 스테이션이 −z(앞)에 있고 블록이 +z로 쌓인다 (상온). −1이면 거꾸로 스테이션이 +z, 블록이 −z로 (냉동, 앞벽 쪽).
///   "앞" = 스테이션 쪽, "뒤" = 그 반대. ZFront는 스테이션 쪽 끝, ZBack은 반대쪽 끝 (Dir −1이면 ZBack &lt; ZFront).
/// 번호: index = 줄 r × SlotsPerRow + 열 c × SlotsPerBlock + j × SlotsX + i,  선반 ID = Prefix-(index+1)
/// </summary>
public sealed class GridZone
{
    public readonly string Name;        // 진열 JSON zone 값: "ambient" | "cold"
    public readonly string Label;       // 화면 표시 ("상온", "냉동")
    public readonly string Prefix;      // 선반 ID 앞 글자 ("S" → S-001, "F" → F-001)
    public readonly float XMin, ZFront;
    public readonly int Dir;            // +1: 스테이션이 −z 쪽 / −1: 스테이션이 +z 쪽
    public readonly float FloorY;       // 구역 바닥 높이 m (상온 0, 냉동 2층). 실행 중 위치(칸·경로·정차 칸·주차)는 모두 이 높이
    public readonly int BlockCols, BlockRows, SlotsX, SlotsZ;
    public readonly float PerimeterOffset;  // 블록 바깥 면 → 둘레 레인 중심 거리
    public readonly Vector3 InboundStop, PickingStop;   // 스테이션 정차 칸 (선반이 서는 곳, 작업자는 그 앞 −z)
    public readonly Vector3 QueueOffset;                // 정차 칸 → 대기 칸 1칸 간격
    public readonly int QueueCells;
    public readonly Vector3[] ParkingSpots;             // 쉬는 AGV 자리 (레인 끝 바깥 가지). AGV 1, 2, 3 … 순서
    public readonly LaneNetwork Lanes;

    public const float LaneWidth = 1.2f;
    public const float SlotX = 1.2f, SlotZ = 1.2f;

    public GridZone(string name, string label, string prefix, float xMin, float zFront, int blockCols, int blockRows, int slotsX, int slotsZ,
                    float perimeterOffset, Vector3 inboundStop, Vector3 pickingStop, Vector3 queueOffset, int queueCells, Vector3[] parkingSpots,
                    int dir = 1, float floorY = 0f)
    {
        Name = name; Label = label; Prefix = prefix;
        XMin = xMin; ZFront = zFront; Dir = dir >= 0 ? 1 : -1; FloorY = floorY;
        BlockCols = blockCols; BlockRows = blockRows; SlotsX = slotsX; SlotsZ = slotsZ;
        PerimeterOffset = perimeterOffset;
        InboundStop = inboundStop; PickingStop = pickingStop; QueueOffset = queueOffset; QueueCells = queueCells;
        ParkingSpots = new Vector3[parkingSpots.Length];
        for (int k = 0; k < parkingSpots.Length; k++) ParkingSpots[k] = OnFloor(parkingSpots[k]);
        Lanes = new LaneNetwork(this);
    }

    /// <summary>점을 이 구역 바닥 높이로. InboundStop·PickingStop 필드는 바닥 기준(y 0) 평면값이라 그레이박스가 그대로 쓰고, 실행 중엔 StopOf를 쓴다</summary>
    public Vector3 OnFloor(Vector3 p) { p.y = FloorY; return p; }

    public float BlockW => SlotsX * SlotX;
    public float BlockD => SlotsZ * SlotZ;
    public int SlotsPerBlock => SlotsX * SlotsZ;
    public int SlotsPerRow => BlockCols * SlotsPerBlock;
    public int SlotCount => BlockRows * SlotsPerRow;
    public float XMax => XMin + BlockCols * BlockW + (BlockCols - 1) * LaneWidth;
    public float ZBack => ZFront + Dir * (BlockRows * BlockD + (BlockRows + 1) * LaneWidth);
    public float PerimeterLeft => XMin - PerimeterOffset;
    public float PerimeterRight => XMax + PerimeterOffset;
    public float FrontLaneZ => ZFront + Dir * LaneWidth / 2f;
    public float BackLaneZ => ZBack - Dir * LaneWidth / 2f;
    public Rect Area => Rect.MinMaxRect(XMin, Mathf.Min(ZFront, ZBack), XMax, Mathf.Max(ZFront, ZBack));

    /// <summary>상온 구역 랙 방향: 돌리지 않음 → A면이 앞(−z) 레인, B면이 뒤(+z) 레인을 본다</summary>
    public static readonly Quaternion RackRotation = Quaternion.identity;

    /// <summary>이 구역에 보관 중인 랙 방향: A면이 늘 스테이션 쪽(앞) 레인을 본다 (Dir −1이면 180°)</summary>
    public Quaternion Rotation => Dir > 0 ? RackRotation : Quaternion.Euler(0f, 180f, 0f);

    /// <summary>클릭 판정용 랙 외곽 (월드 x, y, z). SM_GtpRack 바깥 102 × 202 × 102 cm</summary>
    public static readonly Vector3 RackSize = Units.CmToM(RackSpec.Gtp.OuterCm);

    /// <summary>블록 줄 row의 스테이션 쪽 끝 z (블록은 여기서 Dir 쪽으로 BlockD)</summary>
    public float BlockFrontZ(int row) => ZFront + Dir * (LaneWidth + row * (BlockD + LaneWidth));
    public float BlockLeftX(int col) => XMin + col * (BlockW + LaneWidth);

    /// <summary>블록 사이 세로 레인 중심 x (둘레 제외)</summary>
    public float[] VerticalLaneXs()
    {
        var xs = new float[BlockCols - 1];
        for (int c = 0; c < xs.Length; c++) xs[c] = BlockLeftX(c) + BlockW + LaneWidth / 2f;
        return xs;
    }

    /// <summary>가로 레인 중심 z (앞 레인 + 줄 뒤 레인, 마지막이 뒤 레인). 앞 → 뒤 순서 (Dir −1이면 z 내림차순)</summary>
    public float[] HorizontalLaneZs()
    {
        var zs = new float[BlockRows + 1];
        zs[0] = FrontLaneZ;
        for (int r = 0; r < BlockRows; r++) zs[r + 1] = BlockFrontZ(r) + Dir * (BlockD + LaneWidth / 2f);
        return zs;
    }

    public Rect BlockRect(int row, int col)
    {
        float x0 = BlockLeftX(col), zf = BlockFrontZ(row), zb = zf + Dir * BlockD;
        return Rect.MinMaxRect(x0, Mathf.Min(zf, zb), x0 + BlockW, Mathf.Max(zf, zb));
    }

    /// <summary>점이 이 구역 레인망(둘레·주차 가지 포함)의 바깥 상자 안에 있는가. 구역 이탈 검사용</summary>
    public bool Contains(Vector3 p, float margin = 0.8f)
    {
        if (p.x < PerimeterLeft - LaneWidth - margin || p.x > PerimeterRight + LaneWidth + margin) return false;
        if (Mathf.Abs(p.y - FloorY) > 2f) return false;   // 다른 층
        // 앞쪽 깊이 (스테이션 쪽으로 갈수록 작아짐): 앞 레인·정차 칸 중 가장 앞 ~ 뒤 레인 너머 한 칸
        float depth = (p.z - ZFront) * Dir;
        float front = Mathf.Min((FrontLaneZ - ZFront) * Dir, Mathf.Min((InboundStop.z - ZFront) * Dir, (PickingStop.z - ZFront) * Dir));
        float back = (ZBack - ZFront) * Dir + LaneWidth;
        return depth >= front - margin && depth <= back + margin;
    }

    // ───────────── 칸 ─────────────

    public void Decompose(int index, out int row, out int col, out int j, out int i)
    {
        row = index / SlotsPerRow;
        int rem = index % SlotsPerRow;
        col = rem / SlotsPerBlock;
        rem %= SlotsPerBlock;
        j = rem / SlotsX;
        i = rem % SlotsX;
    }

    /// <summary>이 칸의 레인 쪽 면 (앞줄 = A, 뒷줄 = B)</summary>
    public int LaneFace(int index) { Decompose(index, out _, out _, out int j, out _); return j; }

    public string SlotId(int index) => $"{Prefix}-{index + 1:000}";

    /// <summary>"S-017" → 16. 앞 글자가 다르거나 범위 밖이면 -1</summary>
    public int IndexOf(string id)
    {
        string head = Prefix + "-";
        if (string.IsNullOrEmpty(id) || !id.StartsWith(head)) return -1;
        return int.TryParse(id.Substring(head.Length), out int n) && n >= 1 && n <= SlotCount ? n - 1 : -1;
    }

    public Vector3 SlotCenter(int index)
    {
        Decompose(index, out int r, out int c, out int j, out int i);
        return new Vector3(BlockLeftX(c) + (i + 0.5f) * SlotX, FloorY, BlockFrontZ(r) + Dir * (j + 0.5f) * SlotZ);
    }

    public float AccessLaneZ(int index)
    {
        Decompose(index, out int r, out _, out int j, out _);
        return j == 0 ? BlockFrontZ(r) - Dir * LaneWidth / 2f : BlockFrontZ(r) + Dir * (BlockD + LaneWidth / 2f);
    }

    public Vector3 AccessPoint(int index)
    {
        Vector3 c = SlotCenter(index);
        return new Vector3(c.x, FloorY, AccessLaneZ(index));
    }

    public Bounds SlotBounds(int index) => RackBounds(SlotCenter(index));

    public static Bounds RackBounds(Vector3 pivot) => new(pivot + Vector3.up * RackSize.y / 2f, RackSize);

    public bool Raycast(Ray ray, IReadOnlyList<bool> skip, out int index, out float distance)
    {
        index = -1;
        distance = float.MaxValue;
        for (int s = 0; s < SlotCount; s++)
        {
            if (skip != null && skip[s]) continue;
            if (SlotBounds(s).IntersectRay(ray, out float d) && d < distance) { distance = d; index = s; }
        }
        return index >= 0;
    }

    // ───────────── 스테이션 ─────────────

    public Vector3 StopOf(bool inbound) => OnFloor(inbound ? InboundStop : PickingStop);

    /// <summary>작업자 자리 = 정차 칸 + 이 값 (상온 CenterLayout.WorkerOffset, Dir −1 구역은 반대쪽 +z)</summary>
    public Vector3 WorkerOffset => CenterLayout.WorkerOffset * Dir;

    /// <summary>스테이션 앞 대기 칸 i (0 = 정차 칸 바로 옆)</summary>
    public Vector3 QueueOf(bool inbound, int i) => StopOf(inbound) + QueueOffset * (i + 1);

    // ───────────── 경로 ─────────────

    /// <summary>AGV 실제 경로: 일방통행 레인망 최단 경로. 못 찾으면 양방향 직각 경로. 출발점은 넣지 않음</summary>
    public List<Vector3> Route(Vector3 from, Vector3 to)
    {
        var path = Lanes.Route(from, to) ?? ManhattanRoute(from, to);
        for (int k = 0; k < path.Count; k++) path[k] = OnFloor(path[k]);
        return path;
    }

    /// <summary>방향 무시 직각 경로 (진열 평가 지표용). 세로 레인 중 가장 가까운 것(블록 사이가 없으면 둘레)을 거친다</summary>
    public List<Vector3> ManhattanRoute(Vector3 from, Vector3 to)
    {
        var path = new List<Vector3>();
        if (Mathf.Abs(from.z - to.z) < 0.01f) { path.Add(OnFloor(to)); return path; }

        var lanes = new List<float>(VerticalLaneXs());
        if (lanes.Count == 0) { lanes.Add(PerimeterLeft); lanes.Add(PerimeterRight); }
        float best = float.MaxValue, laneX = 0f;
        foreach (float x in lanes)
        {
            float cost = Mathf.Abs(from.x - x) + Mathf.Abs(to.x - x);
            if (cost < best) { best = cost; laneX = x; }
        }
        path.Add(new Vector3(laneX, FloorY, from.z));
        path.Add(new Vector3(laneX, FloorY, to.z));
        path.Add(OnFloor(to));
        return path;
    }

    /// <summary>칸 → 정차(대기) 칸 경로 (칸 앞 레인 → 앞 레인 → 정차 칸). 시작점은 칸 앞 레인</summary>
    public List<Vector3> RouteToStop(int index, Vector3 stop)
    {
        var path = Route(AccessPoint(index), new Vector3(stop.x, FloorY, FrontLaneZ));
        path.Add(OnFloor(stop));
        return path;
    }

    /// <summary>칸에서 정차 칸까지 AGV 주행 거리 (칸 중심 → 레인 → … → 정차 칸)</summary>
    public float DistanceToStop(int index, Vector3 stop)
    {
        Vector3 p = SlotCenter(index);
        float d = Vector3.Distance(p, AccessPoint(index));
        p = AccessPoint(index);
        var path = ManhattanRoute(AccessPoint(index), new Vector3(stop.x, FloorY, FrontLaneZ));
        path.Add(OnFloor(stop));
        foreach (var q in path) { d += Vector3.Distance(p, q); p = q; }
        return d;
    }

    /// <summary>가장 가까운 스테이션까지 (입고·피킹 중 짧은 쪽)</summary>
    public float DistanceToNearestStop(int index) => Mathf.Min(DistanceToStop(index, InboundStop), DistanceToStop(index, PickingStop));

    /// <summary>점을 가장 가까운 가로 레인 위로</summary>
    public Vector3 OnLane(Vector3 p)
    {
        float best = float.MaxValue, z = p.z;
        foreach (float lz in HorizontalLaneZs())
            if (Mathf.Abs(lz - p.z) < best) { best = Mathf.Abs(lz - p.z); z = lz; }
        return new Vector3(p.x, FloorY, z);
    }
}
