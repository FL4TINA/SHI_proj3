using UnityEngine;

/// <summary>
/// 센터 레이아웃 데이터 (CLAUDE.md "장면 레이아웃" 표를 코드로 옮긴 것, 단위 m). 순수 데이터라 씬 없이 쓸 수 있다.
/// 대시보드 단계 패널·미니맵·시점 이동이 모두 이 표 하나를 본다 → 레이아웃이 바뀌면 여기만 고친다.
///
/// 좌표: x = 흐름 방향(왼쪽 입고 → 오른쪽 출고), z = 깊이(메인 라인 z = -6, 뒷벽 z ≈ -18).
/// TODO(팀 확정) 아티팩트 기준 U자형(입·출고 도크가 같은 벽)으로 갈지 정해지면 이 표를 바꾼다.
/// </summary>
public static class CenterLayout
{
    /// <summary>작업장 반경 이 안(m, 수평 거리)에 들어가면 그 단계 패널을 띄운다 (CLAUDE.md)</summary>
    public const float StageRadius = 4f;

    /// <summary>미니맵에 그릴 건물 바닥 범위 (x, z 최소·최대)</summary>
    public static readonly Rect Bounds = Rect.MinMaxRect(-37f, -19f, 39f, 6f);

    public enum ZoneKind { Dock, Conveyor, Storage, Cell, Sort }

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
    }

    public static readonly Zone[] Zones =
    {
        new("입고 도크",     ZoneKind.Dock,     -36.5f, -32f,   -9f,    -3f),
        new("입고 컨베이어", ZoneKind.Conveyor, -26.6f, -15.4f, -6.4f,  -5.6f),
        new("AGV 보관 구역", ZoneKind.Storage,  -13.3f,   7.3f, -13.4f, -1.6f),
        new("출고 컨베이어", ZoneKind.Conveyor,   9.4f,  20.9f, -6.4f,  -5.6f),
        new("로봇팔 셀",     ZoneKind.Cell,      19.4f,  26.2f, -9.8f,  -3.2f),
        new("소팅봇 구역",   ZoneKind.Sort,      27f,    34.4f, -14.4f,  4.6f),
        new("출고 도크",     ZoneKind.Dock,      35f,    38.5f, -4f,     2f),
    };

    public readonly struct Stage
    {
        public readonly int Number;
        public readonly string Title;
        public readonly string Description;
        public readonly string Input;
        public readonly string Output;
        public readonly Vector3 Position;     // 작업장 위치 (근접 판정·미니맵 점)
        public readonly Vector3 CameraPos;    // 단계 버튼을 누르면 날아갈 카메라 위치
        public readonly Vector3 LookAt;

        public Stage(int number, string title, string description, string input, string output,
            Vector3 position, Vector3 cameraPos, Vector3 lookAt)
        {
            Number = number; Title = title; Description = description; Input = input; Output = output;
            Position = position; CameraPos = cameraPos; LookAt = lookAt;
        }
    }

    // 카메라는 작업장 앞쪽(+z)에서 비스듬히 내려다본다 (ViewpointMenu 기본값과 같은 규칙)
    public static readonly Stage[] Stages =
    {
        new(1, "입고 검수",
            "컨베이어로 들어온 물품을 카메라 3대로 찍어 치수·카테고리를 추정하고, 저울로 무게를 잰다. 확신도가 낮으면 사람이 다시 확인한다.",
            "카메라 3대 영상, 저울 무게", "물품 JSON (치수·비정형·파손·냉장·확신도)",
            new Vector3(-21f, 0f, -6f), new Vector3(-21f, 6f, 2f), new Vector3(-21f, 0f, -6f)),
        new(2, "진열",
            "물품 치수에 맞는 선반 칸을 골라 넣는다. 칸이 너무 크면 공간 낭비, 작으면 못 들어간다.",
            "물품 JSON", "진열 JSON (선반·칸·칸 크기·구역)",
            new Vector3(-14.4f, 0f, -6f), new Vector3(-14.4f, 6f, 2f), new Vector3(-14.4f, 0f, -6f)),
        new(3, "집품",
            "AGV가 주문 물품이 든 선반을 통째로 집품대로 가져오고, 작업자는 걸어 다니지 않고 꺼내기만 한다 (GTP).",
            "주문, 진열 JSON", "집품 목록 (주문별 물품)",
            new Vector3(8.2f, 0f, -6f), new Vector3(8.2f, 6f, 2f), new Vector3(8.2f, 0f, -6f)),
        new(4, "포장",
            "주문 물품 치수로 가장 작은 상자를 고른다. 채움률이 50 % 미만이면 과대포장.",
            "주문 물품 치수", "포장 JSON (상자 규격·채움률)",
            new Vector3(12.4f, 0f, -7.4f), new Vector3(12.4f, 6f, 0.6f), new Vector3(12.4f, 0f, -7.4f)),
        new(5, "출고 확인",
            "포장된 상자를 다시 찍어 실제 치수를 잰다. 이 실측값이 적재 계획의 입력이 된다.",
            "포장 상자 영상, 저울", "물품 JSON (출고, 실측 치수)",
            new Vector3(16f, 0f, -6f), new Vector3(16f, 6f, 2f), new Vector3(16f, 0f, -6f)),
        new(6, "로봇팔 적재",
            "배치 엔진이 정한 순서·위치대로 로봇팔이 상자를 롤테이너에 쌓는다. 무거운 것 아래, 파손주의는 위.",
            "실측 치수, 롤테이너 내부 규격", "적재 JSON (순서·위치·회전)",
            new Vector3(22.5f, 0f, -7.5f), new Vector3(22.5f, 7f, 1.5f), new Vector3(22.5f, 0f, -7.5f)),
        new(7, "관제",
            "뒷벽 화면에서 전체 지표를 보고, 확신도 경고·배치 실패 같은 예외를 처리한다.",
            "모든 단계의 JSON, 지표", "예외 처리 결정",
            new Vector3(0f, 3.6f, -17.8f), new Vector3(0f, 4f, -6f), new Vector3(0f, 3f, -17.8f)),
    };

    /// <summary>전체 보기 시점</summary>
    public static readonly Vector3 OverviewCameraPos = new(0f, 38f, 26f);
    public static readonly Vector3 OverviewLookAt = new(0f, 0f, -6f);

    /// <summary>수평 거리 StageRadius 안에 있는 가장 가까운 단계 번호 인덱스, 없으면 -1</summary>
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
