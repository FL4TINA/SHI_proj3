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
/// 구역 (2026-12-09 냉동 구역 가이드): 계산은 GridZone이 하고, 여기는 구역 두 개(Ambient, Freezer)의 숫자를 모아 둔다.
/// 아래 정적 함수들은 상온 구역(Ambient)으로 넘기는 지름길이다 (기존 코드가 그대로 쓰게).
/// 냉동 구역 (2층, 2026-12-09 피드백 "냉동은 다른 층"): 입고·출고 사이 앞벽 가운데 위 2층(바닥 높이 FreezerFloorY).
///   x −9.4 ~ 9.4, 앞벽(z 0)부터 창구 벽 z 9.5까지 냉동실, z 9.5 ~ 13.5가 전실. 1층에서 화물 리프트로 오르내린다.
///   블록 2열 × 1줄 × (6 × 2칸) = 24칸, 선반 ID F-001 … 스테이션(창구)이 보관 구역 위(+z, 센터 안쪽)에 있어 Dir = −1 (z로 뒤집힘).
///   입고 도크는 상온과 같이 쓰고, 냉동품은 입고 컨베이어에서 옆으로 빠져 전실로 온다. 두 구역 사이 레인 없음.
/// </summary>
public static class StorageGrid
{
    // ── 상온 구역 ── TODO(팀 확정) 설정서: 칸 1.2 m, 360칸, 블록 2 × 6 + 통로 칸 하나. 블록 5열 × 6줄 배치는 우리 가정 (설정서도 "가정")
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

    // ── 냉동 구역 ── TODO(팀 확정) 위치·크기는 우리 가정 (B안: 입고·출고 사이 앞벽 가운데 빈 바닥, 실제 치수 없음)
    public const float FreezerRoomXMin = -9.4f, FreezerRoomXMax = 9.4f;    // 냉동실·전실 벽 안쪽 좌우
    public const float FreezerRoomZFront = 9.5f, FreezerRoomZBack = 0f;    // 앞 = 전실과 맞댄 창구 벽, 뒤 = 건물 앞벽
    public const float AnteroomZBack = 13.5f;                              // 전실 위쪽 벽 (센터 바닥 쪽, 사람 출입문)
    public const float FreezerXMin = -7.8f, FreezerZFront = 7.6f;          // 선반 블록 왼쪽 · 앞 레인의 창구 쪽 끝
    public const int FreezerBlockCols = 2, FreezerBlockRows = 1, FreezerSlotsX = 6;   // 2열 × 1줄 × (6 × 2칸) = 24칸
    public const float FreezerStopZ = 8.8f;
    public const float FreezerFloorY = 4.5f;                               // 2층 바닥 윗면 높이 m (1층 층고 4.5, 슬래브 0.3)                                // 창구 정차 칸 (앞 레인 7.0에서 1.8 m, 상온과 같은 간격)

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

    public static readonly GridZone Freezer = new(
        "cold", "냉동", "F", FreezerXMin, FreezerZFront, FreezerBlockCols, FreezerBlockRows, FreezerSlotsX, 2, perimeterOffset: LaneWidth / 2f,
        // 창구 두 개. 입고는 왼쪽(입고 컨베이어에서 갈라져 오는 쪽), 피킹은 오른쪽(보냉 포장대·출고 컨베이어 쪽). 대기 칸은 −x로 1칸 (냉동 AGV 2대뿐)
        inboundStop: new Vector3(-4.8f, 0f, FreezerStopZ), pickingStop: new Vector3(4.8f, 0f, FreezerStopZ),
        queueOffset: new Vector3(-1.2f, 0f, 0f), queueCells: 1,
        // 주차: 양 둘레 레인을 뒤 레인(z 3.4) 너머 앞벽 쪽으로 1.2 m 연장한 끝
        parkingSpots: new[] { new Vector3(-8.4f, 0f, 2.2f), new Vector3(8.4f, 0f, 2.2f) },
        dir: -1, floorY: FreezerFloorY);

    public static readonly GridZone[] Zones = { Ambient, Freezer };

    /// <summary>진열 JSON zone 값("ambient" | "cold") → 구역. 모르는 값은 상온</summary>
    public static GridZone ZoneByName(string zone) => zone == Freezer.Name ? Freezer : Ambient;

    /// <summary>선반 ID("S-017", "F-003")의 구역. 형식이 다르면 null</summary>
    public static GridZone ZoneOfShelf(string id)
    {
        foreach (var z in Zones) if (z.IndexOf(id) >= 0) return z;
        return null;
    }

    // ── 상온 구역 지름길 (기존 호출부용) ──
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
