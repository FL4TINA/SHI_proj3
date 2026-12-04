using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 지표 계산은 여기서만 한다 (CLAUDE.md 코드 구조 원칙 3). 대시보드와 게임 정산이 같은 함수를 쓴다.
/// 순수 계산(MonoBehaviour 아님) → Unity 씬 없이 테스트 가능.
/// 모든 값은 JSON 단위 그대로 cm. m 변환을 거치지 않으므로 부동소수 오차가 덜 끼어든다.
/// </summary>
public static class Metrics
{
    /// <summary>
    /// 겹침·삐져나옴 판정 허용 오차 (cm).
    /// 상자끼리 면이 딱 맞닿은 경우(P-001 x 0~50, P-002 x 50~100)는 겹침이 아니다.
    /// float 계산에서 50.0000x 같은 값이 나와도 겹침으로 잡히지 않게 여유를 둔다.
    /// </summary>
    public const float EpsilonCm = 0.01f;

    /// <summary>롤테이너 좌표계에서의 상자 하나 (축 정렬 직육면체, cm)</summary>
    public readonly struct BoxCm
    {
        public readonly string Id;
        public readonly Vector3 Min;
        public readonly Vector3 Max;

        public BoxCm(string id, Vector3 min, Vector3 size)
        {
            Id = id;
            Min = min;
            Max = min + size;
        }

        public float Volume => (Max.x - Min.x) * (Max.y - Min.y) * (Max.z - Min.z);
    }

    /// <summary>배치 하나 → 직육면체. 치수 해석(rot_deg 포함)은 BoxGeometry를 그대로 쓴다</summary>
    public static BoxCm ToBox(PlacementDto p)
        => new(p.parcel, Units.ToVector3(p.pos_cm), BoxGeometry.SizeCm(p.dims_cm, p.rot_deg));

    /// <summary>
    /// 서로 겹치는 상자 쌍 목록. 비어 있으면 정상.
    /// 두 직육면체는 x, y, z 세 축 "모두"에서 구간이 겹칠 때만 겹친다 (한 축이라도 떨어져 있으면 안 겹침).
    /// n개면 n(n-1)/2 쌍 검사 (12개 → 66쌍). 롤테이너 하나 분량이라 이 정도면 충분히 빠르다.
    /// </summary>
    public static List<(string a, string b)> FindOverlaps(IReadOnlyList<PlacementDto> placements, float eps = EpsilonCm)
    {
        var result = new List<(string, string)>();
        var boxes = new BoxCm[placements.Count];
        for (int i = 0; i < boxes.Length; i++) boxes[i] = ToBox(placements[i]);

        for (int i = 0; i < boxes.Length; i++)
            for (int j = i + 1; j < boxes.Length; j++)
                if (Overlaps(boxes[i], boxes[j], eps))
                    result.Add((boxes[i].Id, boxes[j].Id));
        return result;
    }

    /// <summary>두 상자가 eps보다 깊이 파고들면 true. 맞닿기만 한 것은 false</summary>
    public static bool Overlaps(in BoxCm a, in BoxCm b, float eps = EpsilonCm)
    {
        return a.Min.x < b.Max.x - eps && b.Min.x < a.Max.x - eps
            && a.Min.y < b.Max.y - eps && b.Min.y < a.Max.y - eps
            && a.Min.z < b.Max.z - eps && b.Min.z < a.Max.z - eps;
    }

    /// <summary>롤테이너 내부(0 ~ innerCm) 밖으로 삐져나온 상자 id 목록. 비어 있으면 정상</summary>
    public static List<string> FindOutOfBounds(IReadOnlyList<PlacementDto> placements, Vector3 innerCm, float eps = EpsilonCm)
    {
        var result = new List<string>();
        foreach (var p in placements)
        {
            BoxCm b = ToBox(p);
            bool inside = b.Min.x >= -eps && b.Min.y >= -eps && b.Min.z >= -eps
                       && b.Max.x <= innerCm.x + eps && b.Max.y <= innerCm.y + eps && b.Max.z <= innerCm.z + eps;
            if (!inside) result.Add(b.Id);
        }
        return result;
    }

    /// <summary>롤테이너 적재율 = 상자 부피 합 / 내부 부피 (0~1). 겹침이 있으면 실제보다 크게 나오니 FindOverlaps와 같이 본다</summary>
    public static float FillRatio(IReadOnlyList<PlacementDto> placements, Vector3 innerCm)
    {
        float inner = innerCm.x * innerCm.y * innerCm.z;
        if (inner <= 0f) return 0f;

        float sum = 0f;
        foreach (var p in placements) sum += ToBox(p).Volume;
        return sum / inner;
    }
}
