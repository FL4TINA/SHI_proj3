using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// AGV 보관 구역(QR 그리드)의 칸·레인·경로 계산. 순수 C# (씬 없이 테스트 가능). 단위 m, 월드 좌표.
///
/// 배치 (CLAUDE.md "AGV 보관 구역"):
///   칸 1.2 × 1.2 m (선반 1020 mm + 사이 180 mm, 시뮬레이션 환경 설정서). 블록 = 6칸(x) × 2칸(z) = 7.2 × 2.4 m
///   블록 5열 × 6줄, 사이 레인 1.2 m(칸 하나) → 360칸. 보관 구역 x −20.4 ~ 20.4, z 18.8 ~ 41.6
///   AGV(P500R 95 × 70.2)는 레인에서 z 방향으로 곧게 들어간다. 선반 A면은 −z(앞), B면은 +z(뒤)를 본다
///   앞줄 칸(j = 0)은 블록 앞(−z, 도크 쪽) 레인에서, 뒷줄 칸(j = 1)은 블록 뒤(+z) 레인에서 들어간다
/// 번호: index = 줄 r × 60 + 열 c × 12 + j × 6 + i,  선반 ID = S-(index+1) → S-001은 앞 왼쪽 첫 칸
///
/// 경로: AGV는 레인 위에서만 움직인다. 가로 레인(z 고정)끼리는 가장 가까운 세로 레인을 거쳐 ㄷ자로 간다.
///
/// 계산은 GridZone이 하고, 여기는 상온 구역(Ambient) 숫자를 모아 둔다. 아래 정적 함수들은 Ambient로 넘기는 지름길이다.
/// </summary>
public static class StorageGrid
{
    // TODO(팀 확정) 설정서: 칸 1.2 m, 360칸, 블록 2 × 6 + 통로 칸 하나. 블록 5열 × 6줄 배치는 우리 가정 (설정서도 "가정")
    public const float XMin = -20.4f, XMax = 20.4f;      // 보관 구역 좌우 (5 × 7.2 + 4 × 1.2 = 40.8)
    public const float ZFront = 18.8f, ZBack = 41.6f;  // 보관 구역 앞(정면 작업 구역 쪽)·뒤 (6 × 2.4 + 7 × 1.2 = 22.8)
    public const float LaneWidth = GridZone.LaneWidth;
    public const float SlotX = GridZone.SlotX, SlotZ = GridZone.SlotZ;
    public const int SlotsX = 6, SlotsZ = 2;             // 블록 하나
    public const int BlockCols = 5, BlockRows = 6;
    public const float BlockW = SlotsX * SlotX;          // 7.2
    public const float BlockD = SlotsZ * SlotZ;          // 2.4
    public const int SlotsPerBlock = SlotsX * SlotsZ;    // 12
    public const int SlotsPerRow = BlockCols * SlotsPerBlock;   // 60
    public const int SlotCount = BlockRows * SlotsPerRow;       // 360

    public static readonly GridZone Ambient = new(
        "ambient", "상온", "S", XMin, ZFront, BlockCols, BlockRows, SlotsX, SlotsZ, perimeterOffset: LaneWidth,
        inboundStop: CenterLayout.InboundStop, pickingStop: CenterLayout.PickingStop,
        queueOffset: CenterLayout.StationQueueOffset, queueCells: CenterLayout.StationQueueCells,
        // 쉬는 AGV 주차 자리: 둘레 레인(x ±21.6) 바깥으로 1.2 m 더 나간 가로 레인 끝. AGV 1, 2, 3 … (왼쪽 4, 오른쪽 4)
        parkingSpots: new[]
        {
            new Vector3(XMin - 2f * LaneWidth, 0f, 26.6f), new Vector3(XMin - 2f * LaneWidth, 0f, 33.8f),
            new Vector3(XMax + 2f * LaneWidth, 0f, 26.6f), new Vector3(XMax + 2f * LaneWidth, 0f, 33.8f),
            new Vector3(XMin - 2f * LaneWidth, 0f, 23.0f), new Vector3(XMin - 2f * LaneWidth, 0f, 30.2f),
            new Vector3(XMax + 2f * LaneWidth, 0f, 23.0f), new Vector3(XMax + 2f * LaneWidth, 0f, 30.2f),
        });

    // ── 지름길 ──
    public static readonly Quaternion RackRotation = GridZone.RackRotation;
    public static readonly Vector3 RackSize = GridZone.RackSize;
    public static Vector3[] ParkingSpots => Ambient.ParkingSpots;
    public static float FrontLaneZ => Ambient.FrontLaneZ;
    public static int LaneFace(int index) => Ambient.LaneFace(index);
    public static float BlockFrontZ(int row) => Ambient.BlockFrontZ(row);
    public static float BlockLeftX(int col) => Ambient.BlockLeftX(col);
    public static float[] VerticalLaneXs() => Ambient.VerticalLaneXs();
    public static float[] HorizontalLaneZs() => Ambient.HorizontalLaneZs();
    public static Rect BlockRect(int row, int col) => Ambient.BlockRect(row, col);
    public static void Decompose(int index, out int row, out int col, out int j, out int i) => Ambient.Decompose(index, out row, out col, out j, out i);
    public static string SlotId(int index) => Ambient.SlotId(index);
    public static int IndexOf(string id) => Ambient.IndexOf(id);
    public static Vector3 SlotCenter(int index) => Ambient.SlotCenter(index);
    public static float AccessLaneZ(int index) => Ambient.AccessLaneZ(index);
    public static Vector3 AccessPoint(int index) => Ambient.AccessPoint(index);
    public static Bounds SlotBounds(int index) => Ambient.SlotBounds(index);
    public static Bounds RackBounds(Vector3 pivot) => GridZone.RackBounds(pivot);
    public static bool Raycast(Ray ray, IReadOnlyList<bool> skip, out int index, out float distance) => Ambient.Raycast(ray, skip, out index, out distance);
    public static List<Vector3> Route(Vector3 from, Vector3 to) => Ambient.Route(from, to);
    public static List<Vector3> ManhattanRoute(Vector3 from, Vector3 to) => Ambient.ManhattanRoute(from, to);
    public static List<Vector3> RouteToStop(int index, Vector3 stop) => Ambient.RouteToStop(index, stop);
    public static float DistanceToStop(int index, Vector3 stop) => Ambient.DistanceToStop(index, stop);
}
