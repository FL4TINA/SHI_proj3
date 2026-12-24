using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>적재할 택배 상자 하나 (배치 전)</summary>
[System.Serializable]
public class ParcelDto
{
    public string parcel;
    public float[] dims_cm;     // [긴, 중간, 짧은]
    public float weight_kg;
    public bool fragile;
}

/// <summary>롤테이너 규격</summary>
public class ContainerSpec
{
    public string Id = "RC-GAME";
    public Vector3 InnerCm = new(100f, 160f, 80f);   // TODO(팀 확정) 적재 JSON container_inner_cm과 같은 값
}

/// <summary>
/// 적재 처리기 (CLAUDE.md 코드 구조 원칙 2). 게임은 플레이어 입력, 대시보드는 엔진 결과. 둘 다 같은 적재 JSON을 만든다.
/// 못 실은 상자는 placements에서 빠진다
/// </summary>
public interface IPlacementSolver
{
    Task<LoadingPlanDto> Solve(ParcelDto[] parcels, ContainerSpec spec);
}

/// <summary>위에서 똑바로 내려놓는 배치 계산 (cm, 순수 계산). 플레이어와 자동 배치가 같이 쓴다</summary>
public static class DropRules
{
    /// <summary>(x, z)에 내려놓으면 멈추는 높이 = 그 자리 밑에 있는 상자 윗면 중 가장 높은 것 (없으면 바닥 0)</summary>
    public static float RestHeight(IReadOnlyList<PlacementDto> placed, float x, float z, Vector3 size)
    {
        float y = 0f;
        foreach (var p in placed)
        {
            var b = Metrics.ToBox(p);
            const float e = Metrics.EpsilonCm;
            if (x < b.Max.x - e && b.Min.x < x + size.x - e && z < b.Max.z - e && b.Min.z < z + size.z - e) y = Mathf.Max(y, b.Max.y);
        }
        return y;
    }

    /// <summary>배치 하나 만들기. 롤테이너 높이를 넘거나 옆으로 나가면 null</summary>
    public static PlacementDto Drop(IReadOnlyList<PlacementDto> placed, ParcelDto p, float x, float z, int rot, ContainerSpec spec)
    {
        Vector3 size = BoxGeometry.SizeCm(p.dims_cm, rot);
        const float e = Metrics.EpsilonCm;
        if (x < -e || z < -e || x + size.x > spec.InnerCm.x + e || z + size.z > spec.InnerCm.z + e) return null;
        float y = RestHeight(placed, x, z, size);
        if (y + size.y > spec.InnerCm.y + e) return null;
        return new PlacementDto
        {
            order = placed.Count + 1, parcel = p.parcel, dims_cm = p.dims_cm, pos_cm = new[] { x, y, z },
            rot_deg = rot, weight_kg = p.weight_kg, fragile = p.fragile,
        };
    }

    public static LoadingPlanDto ToPlan(IEnumerable<PlacementDto> placed, ContainerSpec spec, string robot) => new()
    {
        container = spec.Id, camp = "camp-A", robot = robot,
        container_inner_cm = new[] { spec.InnerCm.x, spec.InnerCm.y, spec.InnerCm.z }, placements = placed.ToArray(),
    };
}

/// <summary>
/// 비교용 자동 배치 (단순 규칙, 팀 배치 엔진 아님). 무거운 것부터 · 파손주의는 맨 뒤,
/// 자리는 놓인 상자 모서리에 붙인 점 중 가장 낮고 안쪽 · 왼쪽. 지지율 부족 · 파손주의 위 · 가벼운 것 위는 피한다
/// </summary>
public class GreedyPlacementSolver : IPlacementSolver
{
    public Task<LoadingPlanDto> Solve(ParcelDto[] parcels, ContainerSpec spec) => Task.FromResult(SolveNow(parcels, spec));

    public static LoadingPlanDto SolveNow(ParcelDto[] parcels, ContainerSpec spec)
    {
        var placed = new List<PlacementDto>();
        foreach (var p in parcels.OrderBy(q => q.fragile).ThenByDescending(q => q.weight_kg))
        {
            PlacementDto best = null;
            foreach (int rot in new[] { 0, 90 })
            {
                Vector3 s = BoxGeometry.SizeCm(p.dims_cm, rot);
                var xs = new HashSet<float> { 0f, spec.InnerCm.x - s.x };
                var zs = new HashSet<float> { 0f, spec.InnerCm.z - s.z };
                foreach (var q in placed)
                {
                    var b = Metrics.ToBox(q);
                    xs.Add(b.Max.x); xs.Add(b.Min.x); xs.Add(b.Max.x - s.x); xs.Add(b.Min.x - s.x);
                    zs.Add(b.Max.z); zs.Add(b.Min.z); zs.Add(b.Max.z - s.z); zs.Add(b.Min.z - s.z);
                }
                foreach (float x in xs)
                    foreach (float z in zs)
                    {
                        var c = DropRules.Drop(placed, p, x, z, rot, spec);
                        if (c == null || (best != null && Key(c) >= Key(best))) continue;
                        placed.Add(c);
                        bool ok = !Metrics.FindUnsupported(placed).Contains(p.parcel)
                            && Metrics.FindLoadedFragile(placed).Count == 0 && Metrics.FindHeavyOnLight(placed).Count == 0;
                        placed.RemoveAt(placed.Count - 1);
                        if (ok) best = c;
                    }
            }
            if (best != null) placed.Add(best);
        }
        return DropRules.ToPlan(placed, spec, "auto-simple");
    }

    static float Key(PlacementDto p) => (p.pos_cm[1] + BoxGeometry.SizeCm(p.dims_cm, p.rot_deg).y) * 1000f - p.pos_cm[2] + p.pos_cm[0] * 0.01f;
}
