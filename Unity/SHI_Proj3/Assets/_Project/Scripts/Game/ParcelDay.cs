using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public enum ShipMode { Land, Air, Sea }
public enum Stamp { None, Approved, Rejected }

/// <summary>검사 기준 한 가지. 날이 갈수록 늘어난다</summary>
public enum ParcelRule { Weight, Dims, Island, Battery, ClosedCamp, HeavyAir }

/// <summary>택배 하나: 라벨에 적힌 값과 실제 값. 라벨 치수 = AI가 잰 값</summary>
public class ParcelCase
{
    public string Id, Contents, Camp;
    public ShipMode Ship;
    public bool Battery;
    public float LabelKg, TrueKg, Confidence;
    public float[] LabelDims, TrueDims;          // [긴, 중간, 짧은] cm

    public static string ShipName(ShipMode m) => m switch { ShipMode.Land => "육상", ShipMode.Air => "항공", _ => "해상" };
}

/// <summary>
/// 하루치 문제: 오늘의 기준과 택배들 (장면과 무관한 순수 C#, 같은 날 · 같은 시드 = 같은 문제).
/// 라벨 치수의 오차는 지어내지 않고, 팀 모델이 실제 물품에서 낸 예측/정답 비율을 규격 상자 크기에 곱해 만든다.
/// </summary>
public class ParcelDay
{
    // TODO(팀 확정) 아래 기준값은 모두 게임용 임시 값
    public const float WeightTolKg = 1f, DimTolCm = 3f, AirMaxKg = 15f;
    public const float Seconds = 360f;
    const float DefectShare = 0.45f;
    const string IslandCamp = "제주";
    static readonly string[] Camps = { "수원", "대전", "대구", "부산", IslandCamp };

    public int Day, Seed;
    public string ClosedCamp;
    public readonly List<ParcelRule> Rules = new();
    public ParcelCase[] Cases;

    /// <summary>날짜별로 켜지는 기준. 새로 생긴 기준은 맨 뒤</summary>
    static readonly (ParcelRule rule, int from)[] Schedule =
        { (ParcelRule.Weight, 1), (ParcelRule.Dims, 1), (ParcelRule.Island, 1), (ParcelRule.Battery, 2), (ParcelRule.ClosedCamp, 3), (ParcelRule.HeavyAir, 4) };
    public bool IsNew(ParcelRule r) => Day > 1 && Schedule.First(s => s.rule == r).from == Day;

    public string Describe(ParcelRule r) => r switch
    {
        ParcelRule.Weight => $"무게: 저울과 {WeightTolKg:0} kg 넘게 다르면 거부",
        ParcelRule.Dims => $"치수: 한 변이라도 {DimTolCm:0} cm 넘게 다르면 거부",
        ParcelRule.Island => $"{IslandCamp}행은 육상으로 못 보냄",
        ParcelRule.Battery => "배터리는 항공으로 못 보냄",
        ParcelRule.ClosedCamp => $"{ClosedCamp} 캠프는 오늘 접수 중지",
        _ => $"항공은 라벨 무게 {AirMaxKg:0} kg까지",
    };

    /// <summary>이 택배가 어긴 오늘의 기준들. 비어 있으면 승인이 정답</summary>
    public List<ParcelRule> Broken(ParcelCase c) => Rules.Where(r => Breaks(r, c)).ToList();

    bool Breaks(ParcelRule r, ParcelCase c) => r switch
    {
        ParcelRule.Weight => Mathf.Abs(c.LabelKg - c.TrueKg) > WeightTolKg,
        ParcelRule.Dims => Metrics.WorstDimErrorCm(c.LabelDims, c.TrueDims) > DimTolCm,
        ParcelRule.Island => c.Camp == IslandCamp && c.Ship == ShipMode.Land,
        ParcelRule.Battery => c.Battery && c.Ship == ShipMode.Air,
        ParcelRule.ClosedCamp => c.Camp == ClosedCamp,
        _ => c.Ship == ShipMode.Air && c.LabelKg > AirMaxKg,
    };

    public static ParcelDay Generate(ItemDto[] items, BoxSizeDto[] boxes, int day, int seed)
    {
        var rng = new System.Random(seed * 397 + day);
        var d = new ParcelDay { Day = day, Seed = seed };
        d.Rules.AddRange(Schedule.Where(s => s.from <= day).Select(s => s.rule));
        d.ClosedCamp = d.Rules.Contains(ParcelRule.ClosedCamp) ? Camps[rng.Next(4)] : null;

        // 손에 들고 재기 좋은 크기만
        var sizes = boxes.Select(b => b.box_size_cm).Where(b => b[2] >= 10f && b[0] <= 50f).ToArray();
        var preds = items.Where(i => i.dims_true_cm != null && i.dims_true_cm.Length == 3 && i.dims_true_cm.Min() > 0f && i.dims_cm != null && i.dims_cm.Length == 3).ToArray();
        if (sizes.Length == 0 || preds.Length == 0) throw new Exception("택배를 만들 데이터가 없음 (상자 규격 · 정답 치수)");

        int count = Mathf.Min(8 + (day - 1) * 2, 14), bad = Mathf.Max(d.Rules.Count, Mathf.RoundToInt(count * DefectShare));
        var cases = new List<ParcelCase>();
        for (int k = 0; k < count; k++)
        {
            // 켜진 기준마다 어긴 택배가 하나는 나오게 돌아가며 고른다. 나머지는 문제없는 택배
            ParcelRule? want = k < bad ? d.Rules[k % d.Rules.Count] : null;
            cases.Add(d.Draw(want, sizes, preds, rng));
        }
        d.Cases = cases.OrderBy(_ => rng.Next()).ToArray();
        for (int k = 0; k < count; k++) d.Cases[k].Id = $"P-{day:00}{k + 1:00}";
        return d;
    }

    /// <summary>want만 어기는 (null이면 하나도 안 어기는) 택배가 나올 때까지 뽑는다</summary>
    ParcelCase Draw(ParcelRule? want, float[][] sizes, ItemDto[] preds, System.Random rng)
    {
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        for (int t = 0; t < 5000; t++)
        {
            var size = sizes[rng.Next(sizes.Length)];
            var p = preds[rng.Next(preds.Length)];
            var c = new ParcelCase
            {
                TrueDims = size.ToArray(), Confidence = p.confidence, Contents = p.category_name,
                LabelDims = size.Select((v, i) => Mathf.Round(v * p.dims_cm[i] / p.dims_true_cm[i] * 10f) / 10f).ToArray(),
                Camp = Camps[rng.Next(Camps.Length)], Ship = (ShipMode)rng.Next(3), Battery = Rules.Contains(ParcelRule.Battery) && rng.Next(4) == 0,
            };
            if (c.Battery) c.Contents = "리튬 배터리";
            // 눈금으로 재서 헷갈리는 크기(허용값 근처)는 문제로 내지 않는다
            float err = Metrics.WorstDimErrorCm(c.LabelDims, c.TrueDims);
            if (err > DimTolCm - 1f && err < DimTolCm + 1.5f || err > 15f) continue;
            float liters = size[0] * size[1] * size[2] / 1000f;
            c.TrueKg = Mathf.Round(Mathf.Clamp(liters * R(0.12f, 0.45f), 0.8f, 24f) * 10f) / 10f;
            float off = want == ParcelRule.Weight ? R(2f, 6f) * (rng.Next(2) == 0 && c.TrueKg > 7f ? -1f : 1f) : R(-0.3f, 0.3f);
            c.LabelKg = Mathf.Round(Mathf.Max(0.5f, c.TrueKg + off) * 10f) / 10f;
            var broken = Broken(c);
            if (want == null ? broken.Count == 0 : broken.Count == 1 && broken[0] == want) return c;
        }
        throw new Exception($"조건에 맞는 택배를 못 만듦 (날 {Day}, 시드 {Seed}, 기준 {want})");
    }

    // ───────────── 채점 ─────────────

    public enum Outcome { Correct, WrongApprove, WrongReject, WrongBin, Left }

    /// <summary>bin: 들어 있는 곳 (null = 어디에도 안 넣음), reject = 거부함</summary>
    public (Outcome outcome, string why) Judge(ParcelCase c, Stamp stamp, ShipMode? bin, bool reject)
    {
        var broken = Broken(c);
        if (stamp == Stamp.None) return (Outcome.Left, "도장을 안 찍음");
        if (bin == null && !reject) return (Outcome.Left, "분류함에 안 넣음");
        if (stamp == Stamp.Approved && broken.Count > 0) return (Outcome.WrongApprove, "거부해야 함 · " + Explain(broken[0], c));
        if (stamp == Stamp.Rejected && broken.Count == 0) return (Outcome.WrongReject, "문제없는 택배를 거부함");
        if (stamp == Stamp.Rejected != reject) return (Outcome.WrongBin, reject ? "승인한 택배를 거부함에 넣음" : "거부한 택배를 롤테이너에 넣음");
        if (!reject && bin != c.Ship) return (Outcome.WrongBin, $"{ParcelCase.ShipName(c.Ship)} 택배를 {ParcelCase.ShipName(bin.Value)}에 넣음");
        return (Outcome.Correct, null);
    }

    string Explain(ParcelRule r, ParcelCase c) => r switch
    {
        ParcelRule.Weight => $"라벨 {c.LabelKg:0.0} kg, 실제 {c.TrueKg:0.0} kg",
        ParcelRule.Dims => $"라벨 {Dims(c.LabelDims)}, 실제 {Dims(c.TrueDims)} cm",
        _ => Describe(r),
    };

    public static string Dims(float[] d) => $"{d[0]:0.#} × {d[1]:0.#} × {d[2]:0.#}";
}
