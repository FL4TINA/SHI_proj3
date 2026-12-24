using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// 물류센터 게임 한 판의 문제 (순수 C#, 같은 시드 = 같은 문제). 실제 데이터로 만든다:
///   물품 = items.json 입고 물품 (모델 예측 dims_cm · 정답 dims_true_cm), 상자 = 팀 규격 상자 109종
/// 만든 뒤 자동으로 한 번 풀어 봐서 (모두 진열 · 과대포장 없이 포장 · 위반 없이 적재) 풀리는 문제만 낸다
/// </summary>
public class GameRound
{
    // TODO(팀 확정) 게임 밸런스 값
    public const int LotCount = 6;               // 검수 · 진열할 물품 종류
    public const int OrderCount = 3;             // 직접 포장할 주문 (물품 2개씩)
    public const int CoworkerParcels = 9;        // 동료가 미리 포장한 택배
    public const float WrongDimCm = 3f;          // 예측이 한 변이라도 이만큼 넘게 틀리면 「다시 측정」이 정답
    public const int MinWrong = 2;

    /// <summary>입고 물품 한 묶음</summary>
    public class Lot
    {
        public ItemDto Item;           // 원본 (모델 예측)
        public int Qty;
        public float[] Recorded;       // 장부 치수: 처음엔 예측, 다시 재면 실제
        public float[] True;
        public bool Inspected, Remeasured, Slotted;
        public bool IsWrong => Metrics.WorstDimErrorCm(Item.dims_cm, True) > WrongDimCm;

        /// <summary>진열 규칙(SlottingRules)에 넣을 물품. 치수만 장부 값</summary>
        public ItemDto AsRecorded() => new()
        {
            item_id = Item.item_id, station = Item.station, dims_cm = Recorded, weight_kg = Item.weight_kg,
            fragile = Item.fragile, liquid = Item.liquid, grade = Item.grade, qty = Qty, name = Item.name,
        };
    }

    /// <summary>스테이션에 온 선반 하나 (앞면 A만 씀)</summary>
    public class Rack
    {
        public string Name;
        public float TripM;                                 // 피킹 스테이션까지 AGV 이동 거리
        public readonly float[] UsedWidth, UsedKg;          // 단마다 이미 찬 폭 cm · 무게 kg (0 = 1단)
        public Rack(int levels) { UsedWidth = new float[levels]; UsedKg = new float[levels]; }
        public Rack Clone() { var r = new Rack(UsedWidth.Length) { Name = Name, TripM = TripM }; UsedWidth.CopyTo(r.UsedWidth, 0); UsedKg.CopyTo(r.UsedKg, 0); return r; }
    }

    public class Order
    {
        public string Id;
        public Lot[] Lots;                // 물품마다 1개
        public BoxSizeDto[] Options;      // 고를 수 있는 상자 (작은 것부터)
        public BoxSizeDto Best;           // 들어가는 것 중 가장 작은 상자
        public float[][] TrueDims => Lots.Select(l => l.True).ToArray();
        public ParcelDto Pack(BoxSizeDto b) => new()
        {
            parcel = Id, dims_cm = b.box_size_cm, weight_kg = Mathf.Max(0.1f, Lots.Sum(l => l.Item.weight_kg)), fragile = Lots.Any(l => l.Item.fragile),
        };
    }

    public int Seed;
    public Lot[] Lots;
    public Rack[] Racks;                  // 가까운 · 중간 · 먼
    public Order[] Orders;
    public ParcelDto[] Coworker;
    public ContainerSpec Container = new();
    public static RackSpec Spec => RackSpec.Gtp;

    // ───────────── 진열 판정 ─────────────

    public readonly struct SlotNeed
    {
        public readonly int Layers, Rows, Cols; public readonly float WidthCm, HeightCm, Kg;
        public SlotNeed(int l, int r, int c, float w, float h, float kg) { Layers = l; Rows = r; Cols = c; WidthCm = w; HeightCm = h; Kg = kg; }
    }

    /// <summary>이 단에 놓을 때 필요한 폭 · 높이 (장부 치수, SlottingRules). 높이가 안 되면 Layers 0</summary>
    public static SlotNeed Need(Lot lot, int level)
    {
        var it = lot.AsRecorded();
        int layers = Mathf.Min(SlottingRules.MaxLayers(it, Spec, level), lot.Qty), rows = SlottingRules.Rows(it, Spec);
        float kg = lot.Qty * it.weight_kg, unit = SlottingRules.UnitHeight(it);
        if (layers < 1 || rows < 1) return new SlotNeed(0, rows, 0, 0f, unit + SlottingRules.TopClearanceCm, kg);
        int cols = Mathf.CeilToInt(lot.Qty / (float)(layers * rows));
        return new SlotNeed(layers, rows, cols, cols * SlottingRules.PitchX(it), layers * unit + SlottingRules.TopClearanceCm, kg);
    }

    /// <summary>놓을 수 있는가. 장부로는 맞아도 실제 치수가 크면 실패한다 (검수에서 놓친 결과)</summary>
    public static bool CanSlot(Lot lot, Rack rack, int level, out string reason)
    {
        var n = Need(lot, level);
        float free = Spec.InnerWidthCm - rack.UsedWidth[level - 1];
        if (n.Layers < 1) { reason = $"높이가 안 맞음 (필요 {n.HeightCm:0} cm / 단 {Spec.LevelHeightCm(level):0} cm)"; return false; }
        if (n.WidthCm > free) { reason = $"폭이 모자람 (필요 {n.WidthCm:0} cm / 남은 폭 {free:0} cm)"; return false; }
        if (rack.UsedKg[level - 1] + n.Kg > Spec.LevelLoadKg(level)) { reason = $"하중 초과 (필요 {n.Kg:0.#} kg / 남은 하중 {Spec.LevelLoadKg(level) - rack.UsedKg[level - 1]:0.#} kg)"; return false; }
        Vector3 t = TrueSize(lot);
        if (t.y * n.Layers > Spec.LevelHeightCm(level) || t.x * n.Cols > free || t.z * n.Rows > Spec.InnerDepthCm)
        { reason = "장부 치수가 틀려 실제로는 안 들어감 (검수에서 놓침)"; return false; }
        reason = null;
        return true;
    }

    /// <summary>실제 치수로 놓인 낱개 크기 (x, y, z)</summary>
    public static Vector3 TrueSize(Lot lot)
    {
        var it = lot.AsRecorded(); it.dims_cm = lot.True;
        return SlottingRules.PlacedSize(it);
    }

    public static void Occupy(Lot lot, Rack rack, int level)
    {
        var n = Need(lot, level);
        rack.UsedWidth[level - 1] += Mathf.Max(n.WidthCm, TrueSize(lot).x * n.Cols);
        rack.UsedKg[level - 1] += n.Kg;
    }

    /// <summary>자동으로 고른 자리: A는 가까운 선반부터 · C는 먼 선반부터, 남는 폭이 가장 적은 단. 없으면 (-1, 0)</summary>
    public static (int rack, int level) AutoSlot(Lot lot, Rack[] racks)
    {
        int[] order = lot.Item.grade == "A" ? new[] { 0, 1, 2 } : lot.Item.grade == "C" ? new[] { 2, 1, 0 } : new[] { 1, 2, 0 };
        foreach (int r in order)
        {
            int best = 0; float left = float.MaxValue;
            for (int lv = 1; lv <= Spec.Levels; lv++)
                if (CanSlot(lot, racks[r], lv, out _))
                {
                    float l = Spec.InnerWidthCm - racks[r].UsedWidth[lv - 1] - Need(lot, lv).WidthCm;
                    if (l < left) { left = l; best = lv; }
                }
            if (best > 0) return (r, best);
        }
        return (-1, 0);
    }

    // ───────────── 문제 만들기 ─────────────

    /// <summary>부분마다(주문 → 선반 → 동료 택배) 따로 조건에 맞을 때까지 뽑는다. 한꺼번에 뽑으면 조건이 겹쳐 거의 안 나온다</summary>
    public static GameRound Generate(ItemDto[] items, BoxSizeDto[] boxes, int seed)
    {
        var pool = items.Where(i => i.dims_true_cm != null && i.dims_true_cm.Length == 3 && SlottingRules.HasDims(i) && !SlottingRules.IsPallet(i)
            && i.dims_true_cm[0] >= 10f && i.dims_true_cm[1] <= 40f).ToArray();
        var bySize = boxes.OrderBy(b => b.volume_cm3).ToArray();
        var rng = new System.Random(seed);
        int noOrder = 0, noRack = 0, noParcel = 0;
        for (int k = 0; k < 50; k++)
        {
            var g = new GameRound { Seed = seed };
            // 막히면 어느 부분인지 오류 글에 남긴다
            if (!g.DrawOrders(pool, bySize, rng)) { noOrder++; continue; }
            if (!Repeat(40, () => g.DrawRacks(rng))) { noRack++; continue; }
            if (!Repeat(200, () => g.DrawCoworker(bySize, rng))) { noParcel++; continue; }
            return g;
        }
        throw new System.InvalidOperationException($"풀 수 있는 문제를 못 만듦 (시드 {seed}, 물품 {pool.Length}종, 막힌 곳: 주문 {noOrder} · 선반 {noRack} · 택배 {noParcel})");
    }

    static bool Repeat(int times, System.Func<bool> f) { for (int k = 0; k < times; k++) if (f()) return true; return false; }

    /// <summary>수량은 실제 치수로 어느 한 단의 폭 45 cm 안에 들 만큼 (큰 물건은 적게, 최소 1개)</summary>
    static Lot MakeLot(ItemDto i)
    {
        var l = new Lot { Item = i, True = i.dims_true_cm, Recorded = i.dims_true_cm };
        l.Qty = Mathf.Clamp(Mathf.Min(i.qty, Mathf.FloorToInt(40f / Mathf.Max(0.1f, i.weight_kg))), 1, 10);
        while (l.Qty > 1 && !Enumerable.Range(1, Spec.Levels).Any(lv => { var n = Need(l, lv); return n.Layers > 0 && n.WidthCm <= 45f; })) l.Qty--;
        l.Recorded = i.dims_cm;
        return l;
    }

    /// <summary>물품 두 개씩 주문 세 개. 앞의 두 주문에는 예측이 틀린 물품을 하나씩 넣는다 (MinWrong)</summary>
    bool DrawOrders(ItemDto[] pool, BoxSizeDto[] bySize, System.Random rng)
    {
        var used = new HashSet<string>();
        var wrong = pool.Where(i => MakeLot(i).IsWrong).ToArray();
        Orders = new Order[OrderCount];
        for (int n = 0; n < OrderCount; n++)
        {
            int k = n;
            if (!Repeat(100, () =>
            {
                var from = k < MinWrong ? wrong : pool;
                ItemDto a = from[rng.Next(from.Length)], b = pool[rng.Next(pool.Length)];
                if (a == b || used.Contains(a.item_id) || used.Contains(b.item_id)) return false;
                var o = MakeOrder($"O-{k + 1:00}", MakeLot(a), MakeLot(b), bySize);
                if (o == null) return false;
                Orders[k] = o; used.Add(a.item_id); used.Add(b.item_id);
                return true;
            })) return false;
        }
        Lots = Orders.SelectMany(o => o.Lots).OrderBy(_ => rng.Next()).ToArray();
        return Lots.Count(l => l.IsWrong) <= LotCount - 2;
    }

    /// <summary>과대포장이 아닌 상자가 있는 짝만. 고를 상자 = 딱 맞는 것 + 큰 것들 + 부피는 비슷한데 모양이 안 맞는 것 둘</summary>
    static Order MakeOrder(string id, Lot a, Lot b, BoxSizeDto[] bySize)
    {
        var o = new Order { Id = id, Lots = new[] { a, b } };
        var dims = o.TrueDims;
        var fit = bySize.Where(x => PackingRules.Fits(dims, x.box_size_cm)).ToArray();
        if (fit.Length < 3 || Metrics.PackFillRatio(dims, fit[0].box_size_cm) < Metrics.OverPackFillThreshold) return null;
        o.Best = fit[0];
        var pick = new List<BoxSizeDto> { fit[0] };
        foreach (float times in new[] { 1.5f, 2.3f })
        {
            var x = fit.FirstOrDefault(q => q.volume_cm3 >= fit[0].volume_cm3 * times && !pick.Contains(q));
            if (x != null) pick.Add(x);
        }
        var no = bySize.Where(x => !fit.Contains(x) && x.volume_cm3 < fit[0].volume_cm3 * 1.4f).Reverse().Take(2).ToArray();
        if (no.Length == 0 || pick.Count < 2) return null;
        o.Options = pick.Concat(no).OrderBy(x => x.volume_cm3).ToArray();
        return o;
    }

    /// <summary>선반 세 대의 이미 찬 정도. 실제 치수로 모두 넣을 수 있을 때만</summary>
    bool DrawRacks(System.Random rng)
    {
        string[] names = { "가까운 선반", "중간 선반", "먼 선반" };
        float[] trips = { 8f, 24f, 45f };
        Racks = new Rack[3];
        for (int k = 0; k < 3; k++)
        {
            Racks[k] = new Rack(Spec.Levels) { Name = names[k], TripM = trips[k] };
            for (int lv = 1; lv <= Spec.Levels; lv++)
            {
                Racks[k].UsedWidth[lv - 1] = Mathf.Round(Spec.InnerWidthCm * Mathf.Lerp(0.2f, 0.75f, (float)rng.NextDouble()));
                Racks[k].UsedKg[lv - 1] = Mathf.Round(Spec.LevelLoadKg(lv) * Mathf.Lerp(0.2f, 0.8f, (float)rng.NextDouble()));
            }
        }
        var racks = Racks.Select(r => r.Clone()).ToArray();
        foreach (var l in Lots)
        {
            var probe = new Lot { Item = l.Item, True = l.True, Recorded = l.True, Qty = l.Qty };
            var (r, lv) = AutoSlot(probe, racks);
            if (r < 0) return false;
            Occupy(probe, racks[r], lv);
        }
        return true;
    }

    /// <summary>동료 택배: 큼직한 규격 상자. 알맞게 포장한 내 택배와 함께 위반 없이 다 실릴 때만</summary>
    bool DrawCoworker(BoxSizeDto[] bySize, System.Random rng)
    {
        var big = bySize.Where(b => b.volume_cm3 >= 24000f && b.volume_cm3 <= 95000f && b.box_size_cm[0] <= 60f).ToArray();
        Coworker = Enumerable.Range(0, CoworkerParcels).Select(k =>
        {
            var b = big[rng.Next(big.Length)];
            bool fragile = k % 4 == 3;
            return new ParcelDto
            {
                parcel = $"P-{k + 1:00}", dims_cm = b.box_size_cm, fragile = fragile,
                weight_kg = Mathf.Round(b.volume_cm3 / 1000f * Mathf.Lerp(0.05f, fragile ? 0.1f : 0.25f, (float)rng.NextDouble()) * 10f) / 10f,
            };
        }).ToArray();
        float inner = Container.InnerCm.x * Container.InnerCm.y * Container.InnerCm.z;
        float vol = Coworker.Sum(p => p.dims_cm[0] * p.dims_cm[1] * p.dims_cm[2]);
        if (vol < inner * 0.3f || vol > inner * 0.45f) return false;
        var parcels = Orders.Select(o => o.Pack(o.Best)).Concat(Coworker).ToArray();
        return GreedyPlacementSolver.SolveNow(parcels, Container).placements.Length == parcels.Length;
    }
}
