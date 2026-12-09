using UnityEngine;

/// <summary>
/// 센터 레이아웃 데이터 (CLAUDE.md "장면 레이아웃" 표를 코드로 옮긴 것, 단위 m). 순수 데이터라 씬 없이 쓸 수 있다.
/// 대시보드 단계 패널·미니맵·라벨·흐름선·그레이박스가 모두 이 표 하나를 본다 → 레이아웃이 바뀌면 여기만 고친다.
///
/// U자형 (참고 아티팩트): 건물 64 × 44 m, x −32 ~ 32, z 0 ~ 44. 앞벽 z = 0에 입고(왼쪽 −x)·출고(오른쪽 +x) 도크, 트럭은 z &lt; 0.
/// 안쪽(z 18.8 ~ 39.4)은 AGV 보관 구역 (StorageGrid). 흐름은 왼쪽 앞 → 안쪽 → 오른쪽 앞.
/// 앞 = −z, 왼쪽 = −x (프로젝트 공통 규칙). 아티팩트(three.js, 오른손 좌표)는 안쪽이 −z라서
/// 숫자를 그대로 옮기면 Unity(왼손 좌표)에서 좌우가 뒤집혀 보인다 → z 부호만 뒤집어 옮겼다.
/// </summary>
public static class CenterLayout
{
    /// <summary>작업장 반경 이 안(m, 수평 거리)에 들어가면 그 단계 패널을 띄운다 (CLAUDE.md)</summary>
    public const float StageRadius = 4f;

    /// <summary>건물 바닥 (x, z 최소·최대). 앞벽 z = 0</summary>
    public static readonly Rect Building = Rect.MinMaxRect(-32f, 0f, 32f, 44f);

    /// <summary>미니맵에 그릴 범위 (벽 밖 트럭 포함)</summary>
    public static readonly Rect Bounds = Rect.MinMaxRect(-33f, -12f, 33f, 45f);

    public enum ZoneKind { Dock, Conveyor, Storage, Cell, Sort, Station, Cold }

    public readonly struct Zone
    {
        public readonly string Name;
        public readonly ZoneKind Kind;
        public readonly Rect Area;   // x = 월드 x, y = 월드 z

        public Zone(string name, ZoneKind kind, float xMin, float xMax, float zMin, float zMax)
        {
            Name = name;
            Kind = kind;
            Area = Rect.MinMaxRect(xMin, zMin, xMax, zMax);
        }

        public Vector3 Center => new(Area.center.x, 0f, Area.center.y);
    }

    public static readonly Zone[] Zones =
    {
        new("입고 도크",     ZoneKind.Dock,     -24f,   -10f,    0f,    2f),
        new("입고 컨베이어", ZoneKind.Conveyor, -17.4f, -16.6f,  1f,   16.8f),
        new("입고 컨베이어", ZoneKind.Conveyor, -17.4f,  -8.6f, 16.0f, 16.8f),   // 스테이션까지 꺾인 부분
        new("AGV 선반 보관 구역 (QR 그리드)", ZoneKind.Storage, StorageGrid.XMin, StorageGrid.XMax, StorageGrid.ZFront, StorageGrid.ZBack),
        new("피킹 컨베이어", ZoneKind.Conveyor,   8.6f,  12.9f, 16.0f,  16.8f),
        new("피킹 컨베이어", ZoneKind.Conveyor,  12.1f,  12.9f, 12.45f, 16.8f),
        new("출고 컨베이어", ZoneKind.Conveyor,  11.4f,  24.7f, 10.6f,  11.4f),
        new("로봇팔 셀",     ZoneKind.Cell,      23.5f,  30.3f,  8.2f,  14.8f),
        new("소팅",          ZoneKind.Sort,      12f,    22f,    2f,     7f),
        new("출고 도크",     ZoneKind.Dock,      10f,    24f,    0f,     2f),
        // 냉동 구역 (2026-12-09 냉동 구역 가이드): 냉동실(AGV 선반) + 전실(작업자 창구·보냉 포장) + 냉동 컨베이어(출고 컨베이어로 합류)
        new("냉동실 (AGV 선반)", ZoneKind.Cold, StorageGrid.FreezerRoomXMin, StorageGrid.FreezerRoomXMax, StorageGrid.FreezerRoomZFront, StorageGrid.FreezerRoomZBack),
        new("냉동 전실 (창구·보냉 포장)", ZoneKind.Station, StorageGrid.FreezerRoomXMin, StorageGrid.FreezerRoomXMax, StorageGrid.AnteroomZFront, StorageGrid.FreezerRoomZFront),
        new("냉동 입고 도크", ZoneKind.Dock, ColdDockX - ColdDockWidth / 2f, ColdDockX + ColdDockWidth / 2f, 0f, 2f),
        new("냉동 입고 컨베이어", ZoneKind.Conveyor, 30.7f, 31.5f, 1f, 16.4f),
        new("냉동 컨베이어", ZoneKind.Conveyor, 15.1f, 27.0f, 16.1f, 16.9f),
        new("냉동 컨베이어", ZoneKind.Conveyor, 15.1f, 15.9f, 11.4f, 16.9f),
    };

    /// <summary>도크 문 중심 x (앞벽 z = 0). 문 폭 DoorWidth</summary>
    public static readonly float[] InboundDoors = { -22f, -17f, -12f };
    public static readonly float[] OutboundDoors = { 12f, 17f, 22f };
    public const float DoorWidth = 3.6f;

    public readonly struct Stage
    {
        public readonly int Number;
        public readonly string Title;
        public readonly string Description;
        public readonly string Input;
        public readonly string Output;
        public readonly Vector3 Position;     // 작업장 위치 (근접 판정·미니맵 점·라벨)
        public readonly Vector3 CameraPos;    // 단계 버튼을 누르면 날아갈 카메라 위치
        public readonly Vector3 LookAt;
        public readonly bool Outbound;        // 라벨 색: 입고 초록 / 출고 파랑

        public Stage(int number, string title, string description, string input, string output,
            Vector3 position, bool outbound, Vector3? cameraPos = null)
        {
            Number = number; Title = title; Description = description; Input = input; Output = output;
            Position = position; Outbound = outbound;
            // 기본 시점: 작업장 앞쪽(−z, 앞벽 방향)에서 비스듬히 내려다봄
            CameraPos = cameraPos ?? position + new Vector3(0f, 7f, -9f);
            LookAt = new Vector3(position.x, 0f, position.z);
        }
    }

    public static readonly Stage[] Stages =
    {
        new(1, "입고 검수",
            "컨베이어로 들어온 물품을 카메라 3대로 찍어 치수·카테고리를 추정하고, 저울로 무게를 잰다. 확신도가 낮으면 사람이 다시 확인한다.",
            "카메라 3대 영상, 저울 무게", "물품 JSON (치수·비정형·파손·냉동·확신도)",
            new Vector3(-17f, 0f, 6f), false),
        new(2, "입고 스테이션 (진열)",
            "AGV가 빈 칸이 있는 선반을 통째로 가져오면, 작업자가 물품을 정해진 단에 넣는다. 어느 선반 몇 단에 넣을지는 배치 엔진이 정한다.",
            "물품 JSON, 진열 결과", "진열 JSON (선반·단·칸)",
            new Vector3(-8f, 0f, 16f), false),
        new(3, "피킹 스테이션",
            "AGV가 주문 물품이 든 선반을 가져오고, 작업자는 걸어 다니지 않고 꺼내기만 한다 (GTP).",
            "주문, 진열 JSON", "집품 목록 (주문별 물품)",
            new Vector3(8f, 0f, 16f), true),
        new(4, "포장",
            "주문 물품 치수로 가장 작은 상자를 고른다. 채움률이 50 % 미만이면 과대포장.",
            "주문 물품 치수", "포장 JSON (상자 규격·채움률)",
            new Vector3(12.5f, 0f, 12f), true),
        new(5, "출고 확인",
            "포장된 상자를 다시 찍어 실제 치수를 잰다. 이 실측값이 적재 계획의 입력이 된다.",
            "포장 상자 영상, 저울", "물품 JSON (출고, 실측 치수)",
            new Vector3(18f, 0f, 11f), true),
        new(6, "로봇팔 적재",
            "배치 엔진이 정한 순서·위치대로 로봇팔이 상자를 롤테이너에 쌓는다. 무거운 것 아래, 파손주의는 위.",
            "실측 치수, 롤테이너 내부 규격", "적재 JSON (순서·위치·회전)",
            new Vector3(26.6f, 0f, 12.5f), true, new Vector3(26.6f, 7f, 3f)),
        new(7, "관제",
            "뒷벽 화면에서 전체 지표를 보고, 확신도 경고·배치 실패 같은 예외를 처리한다.",
            "모든 단계의 JSON, 지표", "예외 처리 결정",
            new Vector3(0f, 3.6f, 43.8f), false, new Vector3(0f, 6f, 36f)),
        new(8, "냉동 창구·보냉 포장",
            "냉동 탑차는 앞벽 맨 오른쪽 냉동 도크에 붙고, 냉동품은 스캐너로 검수한 뒤 로봇셀 옆 통로의 냉동 입고 컨베이어로 전실까지 바로 간다 (상온 구역을 거치지 않음). 냉동품은 냉동실 안 F- 선반에만 둔다. 냉동 AGV가 선반을 전실 창구로 가져오면 작업자가 넣고 꺼내며, 냉동품은 보냉 상자(아이스팩 포함)에 따로 포장해 냉동 컨베이어로 출고 컨베이어에 합류한다. AGV는 냉동 구역 밖으로 나가지 않는다.",
            "냉동 물품 (냉동 도크), 진열 JSON (zone cold), 주문", "보냉 택배 (주문 ID-F, 포장 JSON zone cold)",
            new Vector3(28.4f, 0f, 17.5f), true, new Vector3(30f, 12f, 9.5f)),
    };

    /// <summary>AGV 정차 칸 (입고·피킹 스테이션 앞, 보관 구역 앞 레인 바로 밖)</summary>
    public static readonly Vector3 InboundStop = new(-8f, 0f, 17.6f);
    public static readonly Vector3 PickingStop = new(8f, 0f, 17.6f);
    /// <summary>
    /// 스테이션 앞 대기 칸 i(0 = 정차 칸 바로 옆) = 정차 칸 + 이 값 × (i + 1). 앞 레인 진행 방향(+x)의 반대쪽으로 한 줄.
    /// 작업 중에 다음 선반들이 미리 와서 줄 서 있다가 한 칸씩 옆으로 당겨 들어간다
    /// → 선반 교체 시간이 "주차 자리 → 칸 → 스테이션" 왕복(약 1분)에서 옆 칸 이동(몇 초)으로 줄어든다.
    /// 책상·컨베이어(z ≤ 16.8)와 안 겹치고, 입고 줄(x −9.2 ~ −11.6)·피킹 줄(x 6.8 ~ 4.4) 모두 빈 바닥
    /// </summary>
    public static readonly Vector3 StationQueueOffset = new(-1.2f, 0f, 0f);
    // TODO(팀 확정) 스테이션 앞 버퍼 칸 수 (실제 GTP 스테이션은 보통 2~4대가 줄 섬)
    public const int StationQueueCells = 3;

    /// <summary>로봇팔 셀 (6단계). 베이스 = 받침대 바닥 중심, 픽업 = 출고 컨베이어 끝, 롤테이너 = 바닥 중심</summary>
    public static readonly Vector3 RobotBase = new(26.6f, 0f, 12.5f);
    public const float RobotPedestalHeight = 0.6f;   // 팔 루트(베이스 회전축 바닥)는 받침대 윗면
    public static readonly Vector3 RobotPickup = new(24.7f, 0f, 11f);
    public static readonly Vector3 RollContainerPos = new(28.7f, 0f, 11f);
    public const float BeltTopY = 0.8f;              // 컨베이어 벨트 윗면 (CenterGraybox.Conveyor: 0.76 + 두께 0.08 / 2)

    /// <summary>
    /// 컨베이어 경로 (첫 점 = 시작 끝, 마지막 점 = 끝 끝, 가운데 점 = 직각 코너 칸 중심). 위 Zones의 컨베이어 칸과 같은 숫자.
    /// 스테이션 작업자는 정차 칸 앞 WorkerOffset에 서고, 토트는 작업자 옆 컨베이어 끝에 온다 (입고 = 왼쪽, 피킹 = 오른쪽).
    /// </summary>
    public static readonly Vector3[] InboundConveyor =      // 도크 → 검수 → 입고 스테이션 (벨트)
    {
        new(-17f, 0f, 1f), new(-17f, 0f, 16.4f), new(-8.6f, 0f, 16.4f),
    };
    public static readonly Vector3[] PickingConveyor =      // 피킹 스테이션 → 포장대 (롤러, 주문 토트)
    {
        new(8.6f, 0f, 16.4f), new(12.5f, 0f, 16.4f), new(12.5f, 0f, 12.45f),
    };
    public static readonly Vector3[] OutboundConveyor =     // 포장 → 출고 확인 → 로봇팔 픽업 (벨트, 상자)
    {
        new(11.4f, 0f, 11f), RobotPickup,
    };
    public const float ConveyorWidth = 0.8f;                // 코너 칸도 0.8 × 0.8

    // ───── 냉동 구역 (전실 쪽, 단위 m). 냉동실·선반 그리드 숫자는 StorageGrid.Freezer* ─────
    /// <summary>냉동실 (벽 안쪽). 오른쪽은 건물 벽 x 32</summary>
    public static readonly Rect FreezerRoom = Rect.MinMaxRect(StorageGrid.FreezerRoomXMin, StorageGrid.FreezerRoomZFront, StorageGrid.FreezerRoomXMax, StorageGrid.FreezerRoomZBack);
    /// <summary>전실: 작업자가 창구로 선반에 넣고 꺼내고, 보냉 상자에 포장하는 곳 (냉동실 앞, 로봇셀 펜스 뒤)</summary>
    public static readonly Rect Anteroom = Rect.MinMaxRect(StorageGrid.FreezerRoomXMin, StorageGrid.AnteroomZFront, StorageGrid.FreezerRoomXMax, StorageGrid.FreezerRoomZFront);
    public const float FreezerDoorZ = 18.0f, FreezerDoorWidth = 1.2f;   // 전실 왼쪽 벽 출입문 (사람)
    /// <summary>
    /// 냉동 입고 도크: 앞벽(z 0) 맨 오른쪽 문 하나 → 모든 도크가 앞벽 한 줄 (U자 유지). 냉동 탑차는 벽 밖 z &lt; 0.
    /// 냉동품은 로봇셀 펜스(x 30.3)와 오른쪽 벽(x 32) 사이 통로의 냉동 입고 컨베이어로 전실까지 바로 (약 15 m, 상온 구역을 안 거침)
    /// </summary>
    public const float ColdDockX = 30.8f, ColdDockWidth = 2.2f;
    /// <summary>냉동 입고 컨베이어: 문 안쪽 → 전실 앞벽(z 15)을 뚫고 전실 안 z 16.4까지. 끝에서 낱개를 입고 창구 토트로 옮긴다</summary>
    public static readonly Vector3[] ColdInboundConveyor =
    {
        new(31.1f, 0f, 1f), new(31.1f, 0f, 16.4f),
    };
    /// <summary>냉동 입고 컨베이어의 검수 스캐너 (카메라 3대 대신 좁은 통로용 바코드·치수 스캐너 아치)</summary>
    public static readonly Vector3 ColdInspect = new(31.1f, 0f, 4f);
    public const float ColdHatchX = 31.45f, ColdHatchWidth = 1.1f;      // 전실 → 냉동실 문 (창구 벽 오른쪽 끝)
    /// <summary>보냉 포장대 (전실, 냉동 컨베이어 시작 옆)</summary>
    public static readonly Vector3 ColdPackDesk = new(27.9f, 0f, 16.5f);
    /// <summary>냉동 컨베이어: 보냉 포장대 → 전실 왼쪽 벽 → x 15.5에서 꺾어 출고 컨베이어(z 11) 옆으로 합류. 출고 확인(x 18)보다 위쪽이라 보냉 택배도 검사를 받는다</summary>
    public static readonly Vector3[] ColdConveyor =
    {
        new(27.0f, 0f, 16.5f), new(15.5f, 0f, 16.5f), new(15.5f, 0f, 11.4f),
    };

    /// <summary>스테이션 작업자 자리 = 정차 칸 중심 + 이 값 (선반 A면 앞 0.7 m)</summary>
    public static readonly Vector3 WorkerOffset = new(0f, 0f, -1.2f);

    /// <summary>흐름선 (바닥 위 꺾은선). 입고 초록 / 출고 파랑. 컨베이어 경로를 따라간다</summary>
    public static readonly Vector3[] InboundFlow =
    {
        new(-17f, 0f, -6f), new(-17f, 0f, 16.4f), new(-8f, 0f, 16.4f),
    };
    public static readonly Vector3[] OutboundFlow =
    {
        new(8f, 0f, 16.4f), new(12.5f, 0f, 16.4f), new(12.5f, 0f, 11f), new(28.7f, 0f, 11f), new(28.7f, 0f, 5f), new(17f, 0f, 5f), new(17f, 0f, -6f),
    };

    /// <summary>냉동 흐름선 (하늘색): 냉동 피킹 창구 → 보냉 포장대 → 냉동 컨베이어 → 출고 컨베이어 합류</summary>
    public static readonly Vector3[] ColdFlow =
    {
        new(26.4f, 0f, 19.6f), new(26.4f, 0f, 16.5f), new(15.5f, 0f, 16.5f), new(15.5f, 0f, 11f),
    };

    /// <summary>냉동 입고 흐름선 (초록): 냉동 탑차 → 앞벽 냉동 도크 → 냉동 입고 컨베이어 → 냉동 입고 창구</summary>
    public static readonly Vector3[] ColdInboundFlow =
    {
        new(31.1f, 0f, -6f), new(31.1f, 0f, 17.4f), new(29.4f, 0f, 17.4f), new(29.4f, 0f, 19.6f),
    };

    /// <summary>전체 보기 시점</summary>
    public static readonly Vector3 OverviewCameraPos = new(0f, 46f, -26f);
    public static readonly Vector3 OverviewLookAt = new(0f, 0f, 20f);

    /// <summary>수평 거리 StageRadius 안에 있는 가장 가까운 단계 인덱스, 없으면 -1</summary>
    public static int NearestStage(Vector3 worldPos, float radius = StageRadius)
    {
        int best = -1;
        float bestSq = radius * radius;
        for (int i = 0; i < Stages.Length; i++)
        {
            Vector3 d = Stages[i].Position - worldPos;
            float sq = d.x * d.x + d.z * d.z;
            if (sq <= bestSq) { bestSq = sq; best = i; }
        }
        return best;
    }
}
