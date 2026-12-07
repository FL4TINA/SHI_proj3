using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// AGV 보관 구역(QR 그리드)의 칸·레인·경로 계산. 순수 C# (씬 없이 테스트 가능). 단위 m, 월드 좌표.
///
/// 배치 (CLAUDE.md "AGV 보관 구역"):
///   칸 1.1 × 1.1 m (정사각형 랙 바깥 98 cm + 사이 12 cm). 블록 = 6칸(x) × 2칸(z) = 6.6 × 2.2 m
///   블록 7열 × 5줄, 사이 레인 1.6 m → 420칸. 보관 구역 x −27.9 ~ 27.9, z 18.8 ~ 39.4
///   AGV(76 × 76)는 레인에서 z 방향으로 곧게 들어간다
///   앞줄 칸(j = 0)은 블록 앞(−z, 도크 쪽) 레인에서, 뒷줄 칸(j = 1)은 블록 뒤(+z) 레인에서 들어간다
/// 번호: index = 줄 r × 84 + 열 c × 12 + j × 6 + i,  선반 ID = S-(index+1) → S-001은 앞 왼쪽 첫 칸
///
/// 경로: AGV는 레인 위에서만 움직인다. 가로 레인(z 고정)끼리는 가장 가까운 세로 레인을 거쳐 ㄷ자로 간다.
/// </summary>
public static class StorageGrid
{
    // TODO(팀 확정) 아티팩트는 540칸. 블록 크기·레인 폭은 우리 가정
    public const float XMin = -27.9f, XMax = 27.9f;      // 보관 구역 좌우 (7 × 6.6 + 6 × 1.6 = 55.8)
    public const float ZFront = 18.8f, ZBack = 39.4f;  // 보관 구역 앞(정면 작업 구역 쪽)·뒤 (5 × 2.2 + 6 × 1.6 = 20.6)
    public const float LaneWidth = 1.6f;
    public const float SlotX = 1.1f, SlotZ = 1.1f;
    public const int SlotsX = 6, SlotsZ = 2;             // 블록 하나
    public const int BlockCols = 7, BlockRows = 5;
    public const float BlockW = SlotsX * SlotX;          // 6.6
    public const float BlockD = SlotsZ * SlotZ;          // 2.2
    public const int SlotsPerBlock = SlotsX * SlotsZ;    // 12
    public const int SlotsPerRow = BlockCols * SlotsPerBlock;   // 84
    public const int SlotCount = BlockRows * SlotsPerRow;       // 420

    /// <summary>랙 회전: 랙 로컬 x를 월드 z로 (정사각형이라 모양은 같지만 칸 C1 방향·소켓 규칙을 그대로 두려고 유지)</summary>
    public static readonly Quaternion RackRotation = Quaternion.Euler(0f, 90f, 0f);

    /// <summary>클릭 판정용 랙 외곽 (월드 x, y, z). SM_GtpRack 바깥 98 × 191 × 98 cm</summary>
    public static readonly Vector3 RackSize = Units.CmToM(new Vector3(RackSpec.Gtp.OuterCm.z, RackSpec.Gtp.OuterCm.y, RackSpec.Gtp.OuterCm.x));

    public static float FrontLaneZ => ZFront + LaneWidth / 2f;                                   // 19.6
    public static float BlockFrontZ(int row) => ZFront + LaneWidth + row * (BlockD + LaneWidth);  // 블록 앞면 (z 작은 쪽)
    public static float BlockLeftX(int col) => XMin + col * (BlockW + LaneWidth);

    /// <summary>블록 사이 세로 레인 중심 x (6개)</summary>
    public static float[] VerticalLaneXs()
    {
        var xs = new float[BlockCols - 1];
        for (int c = 0; c < xs.Length; c++) xs[c] = BlockLeftX(c) + BlockW + LaneWidth / 2f;
        return xs;
    }

    /// <summary>가로 레인 중심 z (앞 레인 + 줄 뒤 레인 5개, 마지막이 뒤 레인)</summary>
    public static float[] HorizontalLaneZs()
    {
        var zs = new float[BlockRows + 1];
        zs[0] = FrontLaneZ;
        for (int r = 0; r < BlockRows; r++) zs[r + 1] = BlockFrontZ(r) + BlockD + LaneWidth / 2f;
        return zs;
    }

    /// <summary>블록 사각형 (x, z). 미니맵·그레이박스용</summary>
    public static Rect BlockRect(int row, int col)
    {
        float x0 = BlockLeftX(col), zf = BlockFrontZ(row);
        return Rect.MinMaxRect(x0, zf, x0 + BlockW, zf + BlockD);
    }

    // ───────────── 칸 ─────────────

    public static void Decompose(int index, out int row, out int col, out int j, out int i)
    {
        row = index / SlotsPerRow;
        int rem = index % SlotsPerRow;
        col = rem / SlotsPerBlock;
        rem %= SlotsPerBlock;
        j = rem / SlotsX;
        i = rem % SlotsX;
    }

    public static string SlotId(int index) => $"S-{index + 1:000}";

    /// <summary>"S-017" → 16, 형식이 다르거나 범위 밖이면 -1</summary>
    public static int IndexOf(string id)
    {
        if (string.IsNullOrEmpty(id) || !id.StartsWith("S-")) return -1;
        return int.TryParse(id.Substring(2), out int n) && n >= 1 && n <= SlotCount ? n - 1 : -1;
    }

    /// <summary>칸 중심 (바닥, y = 0) = 랙 pivot 위치</summary>
    public static Vector3 SlotCenter(int index)
    {
        Decompose(index, out int r, out int c, out int j, out int i);
        return new Vector3(BlockLeftX(c) + (i + 0.5f) * SlotX, 0f, BlockFrontZ(r) + (j + 0.5f) * SlotZ);
    }

    /// <summary>이 칸에 드나드는 가로 레인 z (앞줄 = 블록 앞 레인, 뒷줄 = 블록 뒤 레인)</summary>
    public static float AccessLaneZ(int index)
    {
        Decompose(index, out int r, out _, out int j, out _);
        return j == 0 ? BlockFrontZ(r) - LaneWidth / 2f : BlockFrontZ(r) + BlockD + LaneWidth / 2f;
    }

    /// <summary>칸 바로 앞 레인 위의 점 (AGV가 여기서 z 방향으로 칸에 들어간다)</summary>
    public static Vector3 AccessPoint(int index)
    {
        Vector3 c = SlotCenter(index);
        return new Vector3(c.x, 0f, AccessLaneZ(index));
    }

    public static Bounds SlotBounds(int index) => RackBounds(SlotCenter(index));

    public static Bounds RackBounds(Vector3 pivot) => new(pivot + Vector3.up * RackSize.y / 2f, RackSize);

    /// <summary>광선이 맞는 가장 가까운 칸. skip[i]가 true인 칸은 건너뜀 (AGV가 들고 나간 빈 칸)</summary>
    public static bool Raycast(Ray ray, IReadOnlyList<bool> skip, out int index, out float distance)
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

    // ───────────── 경로 ─────────────

    /// <summary>
    /// 가로 레인 위 한 점 → 다른 점. 같은 레인이면 직선, 다르면 세로 레인을 거친다.
    /// 반환값에 출발점은 넣지 않는다 (AgvShelfCarrier.DriveRoute에 그대로 넘김).
    /// </summary>
    public static List<Vector3> Route(Vector3 from, Vector3 to)
    {
        var path = new List<Vector3>();
        if (Mathf.Abs(from.z - to.z) < 0.01f) { path.Add(to); return path; }

        float best = float.MaxValue, laneX = 0f;
        foreach (float x in VerticalLaneXs())
        {
            float cost = Mathf.Abs(from.x - x) + Mathf.Abs(to.x - x);
            if (cost < best) { best = cost; laneX = x; }
        }
        path.Add(new Vector3(laneX, 0f, from.z));
        path.Add(new Vector3(laneX, 0f, to.z));
        path.Add(to);
        return path;
    }

    /// <summary>칸 → 스테이션 정차 칸까지 경로 (칸 앞 레인 → 앞 레인 → 정차 칸). 시작점은 칸 앞 레인</summary>
    public static List<Vector3> RouteToStop(int index, Vector3 stop)
    {
        var path = Route(AccessPoint(index), new Vector3(stop.x, 0f, FrontLaneZ));
        path.Add(stop);
        return path;
    }

    /// <summary>칸에서 정차 칸까지 AGV 주행 거리 (칸 중심 → 레인 → … → 정차 칸)</summary>
    public static float DistanceToStop(int index, Vector3 stop)
    {
        Vector3 p = SlotCenter(index);
        float d = Vector3.Distance(p, AccessPoint(index));
        p = AccessPoint(index);
        foreach (var q in RouteToStop(index, stop)) { d += Vector3.Distance(p, q); p = q; }
        return d;
    }
}
