using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

/// <summary>
/// 플레이어가 놓은 결과를 적재 JSON으로 만드는 처리기 (IPlacementSolver). 순서는 플레이어가 고른다.
/// Solve는 플레이어가 Finish를 부를 때까지 기다리는 Task를 돌려준다 (스레드 없음 → WebGL 가능)
/// </summary>
public class PlayerPlacementSolver : IPlacementSolver
{
    TaskCompletionSource<LoadingPlanDto> done;
    public ContainerSpec Spec { get; private set; }
    public readonly List<ParcelDto> Waiting = new();
    public readonly List<PlacementDto> Placed = new();

    public Task<LoadingPlanDto> Solve(ParcelDto[] parcels, ContainerSpec spec)
    {
        Spec = spec;
        Waiting.Clear(); Waiting.AddRange(parcels); Placed.Clear();
        done = new TaskCompletionSource<LoadingPlanDto>();
        return done.Task;
    }

    /// <summary>놓으면 어떻게 되는지 미리 계산 (못 놓으면 null)</summary>
    public PlacementDto Preview(ParcelDto p, float x, float z, int rot) => DropRules.Drop(Placed, p, x, z, rot, Spec);

    public bool Place(ParcelDto p, PlacementDto at)
    {
        if (at == null || !Waiting.Remove(p)) return false;
        Placed.Add(at);
        return true;
    }

    /// <summary>마지막에 놓은 상자를 다시 대기 목록으로</summary>
    public ParcelDto Undo()
    {
        if (Placed.Count == 0) return null;
        var l = Placed.Last();
        Placed.RemoveAt(Placed.Count - 1);
        var p = new ParcelDto { parcel = l.parcel, dims_cm = l.dims_cm, weight_kg = l.weight_kg, fragile = l.fragile };
        Waiting.Insert(0, p);
        return p;
    }

    public void Finish() => done?.TrySetResult(DropRules.ToPlan(Placed, Spec, "player"));
}
