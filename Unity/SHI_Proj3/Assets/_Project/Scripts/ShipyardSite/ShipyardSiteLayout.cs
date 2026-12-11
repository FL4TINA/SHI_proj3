using UnityEngine;

/// <summary>조선소 한 공정(장소)의 종류: 지붕 있는 공장 / 야외 작업장</summary>
public enum SiteKind { Building, Open }

/// <summary>공장 벽에 뚫린 문. Side = 'W' 'E' 'S' 'N' (−x, +x, −z, +z 벽), Center = 벽을 따라 잰 문 가운데 좌표 (W·E 벽이면 z, S·N 벽이면 x)</summary>
public struct SiteDoor
{
    public char Side;
    public float Center, Width, Height;
    public SiteDoor(char side, float center, float width, float height) { Side = side; Center = center; Width = width; Height = height; }
}

/// <summary>공정 안의 작은 구역 이름표 (예: 생산 공장 안의 절단 베이). 위치는 바닥 x, z</summary>
public struct SiteSubArea
{
    public string Name;
    public Vector2 At;
    public SiteSubArea(string name, float x, float z) { Name = name; At = new Vector2(x, z); }
}

/// <summary>조선소 공정 하나: 이름·설명·입출력·위치. 장면을 만드는 쪽(ShipyardSiteBuilder)과 화면 쪽(ShipyardSiteHud)이 같이 쓴다</summary>
public class SiteStation
{
    public int No;
    public string Name, Desc, Input, Output;
    public SiteKind Kind;
    public Rect Area;            // 위에서 본 영역: x = x, y = z (m)
    public float Height;         // 공장 처마 높이 m (야외는 0)
    public SiteDoor[] Doors = new SiteDoor[0];
    public SiteSubArea[] SubAreas = new SiteSubArea[0];
    public Vector3 WalkPoint;    // 1인칭으로 이 공정에 갈 때 서는 자리
    public float WalkYaw;        // 그때 바라보는 방향 (0 = +z, 90 = +x)

    public Vector3 Center => new(Area.center.x, 0f, Area.center.y);
}

/// <summary>
/// 가상 조선소 배치 (단위 m, Unity 좌표: x 동쪽, z 북쪽, y 위). 공정 3단계:
///
///   1 블록 생산 공장 (서쪽, 안에 베이 3개: 절단·가공 → 소·중조립 → 대조립)
///   2 블록 도장 공장 (동쪽, 셀 4개)
///   ── 큰길 z 125 ~ 137 ──
///   3 블록 적치장 (북쪽)
///   북쪽 끝 z 300이 안벽(바다와 닿는 벽), 그 너머 바다
///
/// 블록은 생산 공장 서문 → 동문으로 나와 도장 셀을 지나고, 트랜스포터가 큰길을 건너 적치장에 둔다.
/// 실제 조선소보다 거리를 줄인 가상 배치다 (WebGL로 걸어 다닐 수 있게). 블록 크기(12 ~ 20 m)는 데이터 설명서 그대로.
/// TODO(팀 확정): 실제 조선소 배치 자료가 생기면 이 표만 바꾼다
/// </summary>
public static class ShipyardSiteLayout
{
    public static readonly Rect Site = R(-230f, -40f, 260f, 300f);   // 땅 전체
    public const float GroundDepth = 6f;                             // 땅 두께 (안벽 높이)
    public const float QuayZ = 300f;                                 // 안벽. 이 너머가 바다
    public const float SeaY = -3f;                                   // 바다 수면 높이

    public const float RoadY = 0.02f, MarkY = 0.04f;

    /// <summary>도로 (아스팔트)</summary>
    public static readonly Rect[] Roads =
    {
        R(-230f, 125f, 260f, 137f),     // 동서 큰길
        R(-230f, -6f, 260f, 4f),        // 남쪽 외곽 도로
        R(-10f, 4f, 5f, 125f),          // 생산 ↔ 도장 사이
        R(80f, 4f, 92f, 125f),          // 도장 동쪽 (도장 → 큰길)
        R(-230f, 280f, 260f, 290f),     // 북쪽 안벽 도로
    };

    public static readonly SiteStation[] Stations =
    {
        new SiteStation
        {
            No = 1, Name = "블록 생산 공장", Kind = SiteKind.Building, Area = R(-155f, 10f, -10f, 115f), Height = 32f,
            Doors = new[] { new SiteDoor('W', 62f, 18f, 14f), new SiteDoor('E', 62f, 24f, 24f), new SiteDoor('S', -80f, 8f, 6f) },
            SubAreas = new[] { new SiteSubArea("절단·가공", -132f, 62f), new SiteSubArea("소·중조립", -84f, 62f), new SiteSubArea("대조립", -35f, 62f) },
            Desc = "강판을 잘라 부재를 만들고(절단·가공), 부재를 용접해 패널과 작은 블록을 만든 뒤(소·중조립), 합쳐서 길이 12 ~ 20 m, 무게 수백 t의 블록을 완성한다(대조립). 천장 크레인이 블록을 옮기고 뒤집는다.",
            Input = "강판·형강 (서쪽 강재 야적)", Output = "블록 (동문으로 반출)",
            WalkPoint = new Vector3(-150f, 0f, 62f), WalkYaw = 90f,   // 서문 안쪽, 생산 라인을 따라 동쪽을 봄
        },
        new SiteStation
        {
            No = 2, Name = "블록 도장 공장", Kind = SiteKind.Building, Area = R(5f, 10f, 80f, 110f), Height = 26f,
            // 셀 4개(남북으로 25 m씩). 셀마다 서쪽으로 들어와 동쪽으로 나간다
            Doors = new[]
            {
                new SiteDoor('W', 22.5f, 21f, 18f), new SiteDoor('W', 47.5f, 21f, 18f), new SiteDoor('W', 72.5f, 21f, 18f), new SiteDoor('W', 97.5f, 21f, 18f),
                new SiteDoor('E', 22.5f, 21f, 18f), new SiteDoor('E', 47.5f, 21f, 18f), new SiteDoor('E', 72.5f, 21f, 18f), new SiteDoor('E', 97.5f, 21f, 18f),
            },
            Desc = "블록 표면을 블라스팅(쇠구슬 분사)으로 다듬고 방청 도료를 칠한다. 셀마다 온도·습도를 맞춰 말린다. 초록 등 = 도장 끝, 주황 등 = 작업 중.",
            Input = "블록", Output = "도장된 블록",
            WalkPoint = new Vector3(-2f, 0f, 22.5f), WalkYaw = 90f,
        },
        new SiteStation
        {
            No = 3, Name = "블록 적치장", Kind = SiteKind.Open, Area = R(-60f, 145f, 200f, 275f),
            Desc = "탑재 날짜가 올 때까지 블록을 임시로 둔다. 트랜스포터가 블록을 나르는데, 어디에 두느냐에 따라 꺼낼 때 앞 블록을 치워야 하는 비용이 달라진다. 우리 프로젝트의 최적화 대상.",
            Input = "도장된 블록", Output = "탑재 순서에 맞춘 블록",
            WalkPoint = new Vector3(70f, 0f, 141f), WalkYaw = 0f,
        },
    };

    /// <summary>블록이 흐르는 길 (위에서 본 x, z): 생산 공장을 서 → 동으로 지나 도장 셀을 거쳐, 큰길로 올라가 적치장으로</summary>
    public static readonly Vector2[] FlowPath =
    {
        new(-190f, 62f), new(-132f, 62f), new(-84f, 62f), new(-35f, 62f), new(42f, 62f), new(86f, 62f),
        new(86f, 131f), new(70f, 131f), new(70f, 210f),
    };

    public static Rect R(float x0, float z0, float x1, float z1) => Rect.MinMaxRect(x0, z0, x1, z1);

    /// <summary>점(x, z)이 들어 있는 공정. 여유 margin m만큼 넓혀서 찾고, 여럿이면 가운데에 가까운 것</summary>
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
