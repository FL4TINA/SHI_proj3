using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>한 판 동안 센 것. 지표 계산은 Metrics가 한다</summary>
public class GameStats
{
    public int InspectRight, InspectMissed, Remeasured;
    public int SlotFails, SlotGood;            // 적치 실패 횟수 · 등급에 맞는 선반에 놓은 수
    public int PackFails;                      // 안 들어가는 상자를 고른 횟수
    public readonly List<PackingDto> Packed = new();
    public float Seconds;                      // 작업 시간 (다시 측정 등으로 더해진 시간 포함)
}

/// <summary>정산 (CLAUDE.md 2단계: 처리량 + 효율 + 정확도 − 파손 · 붕괴 · 과대포장 · 적치 실패). 순수 계산</summary>
public static class GameScoring
{
    // TODO(팀 확정) 금액은 모두 임시 밸런스 값 (원)
    public const int PerParcel = 1000, InspectOk = 200, InspectMiss = -400, SlotOk = 300, SlotFail = -500, PackGood = 300,
        OverPack = -500, PackFail = -300, Collapse = -1500, Crushed = -1000, HeavyTop = -300, PerSecond = 10, TimeCap = 2000;
    public const float ParSeconds = 420f;      // 이보다 빨리 끝내면 초마다 보너스
    public const float RemeasureSeconds = 15f, FailSeconds = 10f;

    public readonly struct Row { public readonly string Label; public readonly int Count, Won; public Row(string l, int c, int w) { Label = l; Count = c; Won = w; } }

    public class Settlement
    {
        public readonly List<Row> Rows = new();
        public int Total, Max;
        public float FillRatio;
        public int Loaded, Parcels;
        public List<string> AtRisk = new();
        public string Grade => Max <= 0 ? "-" : Total >= Max * 0.9f ? "S" : Total >= Max * 0.75f ? "A" : Total >= Max * 0.55f ? "B" : Total >= Max * 0.35f ? "C" : "D";
    }

    /// <summary>등급에 맞는 선반인가: 자주 나가는 A는 가까운 선반, 드문 C는 먼 선반, B는 가까운 선반만 아니면 됨</summary>
    public static bool GoodRack(string grade, int rack) => grade == "A" ? rack == 0 : grade == "C" ? rack == 2 : rack != 0;

    public static Settlement Settle(GameStats s, LoadingPlanDto plan, int parcels)
    {
        var p = plan.placements;
        var r = new Settlement
        {
            Loaded = p.Length, Parcels = parcels, AtRisk = Metrics.FindAtRisk(p),
            FillRatio = Metrics.FillRatio(p, Units.ToVector3(plan.container_inner_cm)),
        };
        void Add(string label, int count, int won) { if (count > 0) { r.Rows.Add(new Row(label, count, count * won)); r.Total += count * won; } }

        Add("적재한 택배", r.Loaded, PerParcel);
        Add("검수 판단 맞음", s.InspectRight, InspectOk);
        Add("등급에 맞는 선반", s.SlotGood, SlotOk);
        int over = Metrics.CountOverPacked(s.Packed);
        Add("알맞은 포장", s.Packed.Count - over, PackGood);
        int bonus = Mathf.Clamp(Mathf.RoundToInt((ParSeconds - s.Seconds) * PerSecond), 0, TimeCap);
        if (bonus > 0) { r.Rows.Add(new Row("시간 보너스", 1, bonus)); r.Total += bonus; }
        Add("검수에서 놓침", s.InspectMissed, InspectMiss);
        Add("적치 실패", s.SlotFails, SlotFail);
        Add("안 맞는 상자 고름", s.PackFails, PackFail);
        Add("과대포장", over, OverPack);
        Add("무너질 상자", r.AtRisk.Count, Collapse);
        Add("눌린 파손주의", Metrics.FindLoadedFragile(p).Select(x => x.fragile).Distinct().Count(), Crushed);
        Add("가벼운 상자 위 무거운 상자", Metrics.FindHeavyOnLight(p).Select(x => x.upper).Distinct().Count(), HeavyTop);
        r.Max = parcels * PerParcel + GameRound.LotCount * (InspectOk + SlotOk) + GameRound.OrderCount * PackGood + TimeCap;
        return r;
    }
}
