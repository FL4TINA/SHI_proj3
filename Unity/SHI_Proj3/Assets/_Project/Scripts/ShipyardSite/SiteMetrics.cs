using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 가상 조선소 지표를 한 곳에서 센다 (시뮬레이션은 사건만 알려 주고, 화면·비교 표는 여기 값만 읽는다).
/// 시간은 시뮬레이션 초, 거리는 m
/// </summary>
public class SiteMetrics
{
    // 트랜스포터
    public float LoadedM, EmptyM;          // 짐 싣고 / 빈 차로 달린 거리
    public readonly float[] TaskTime;      // 차마다 일감(가지러 가기 ~ 내려놓기)에 쓴 시간
    public int Moves;                      // 끝낸 운반 수 (반출대→셀, 셀→칸, 칸→안벽)

    // 블록 흐름
    public int ToYard, Shipped, Late;
    public float LeadSum;                  // 조립 시작 → 적치장에 놓임
    public float WaitTransferSum, WaitCellSum, LateSum;
    public int WaitTransferN, WaitCellN;

    // 적치율 (sampleEvery마다 한 번)
    public const float SampleEvery = 300f;
    public readonly List<float> FillHistory = new();
    public float FillMax;
    float fillSum, nextSample;

    // 배치 방식 비교 (2026-12-16 마스터 명세 7장 · 12장). 도로에서 차끼리 막힌 시간 · 골리앗 기다린 시간은 넣지 않음, 통로 앞에서 기다린 시간은 넣음
    public int TempSent;                   // 임시 야적장으로 간 블록 수
    public float TempSec;                  // 임시 야적장에 머문 시간 합 (인계 완료 → 선행탑재 반입대 인계 완료, 끝난 블록만)
    public float PaintNoSlotSec;           // 도장이 끝났는데 정규 · 임시 모두 자리가 없어 셀에서 기다린 시간 합 (비로 운반이 멈춘 동안 뺌)
    public int RegularNow, RegularMax;     // 정규 야적장 3곳에 놓인 블록 수 · 최대 동시
    public float InSec, OutSec;            // 입고(통로 앞 도착 → 골리앗이 짐칸에서 들어 올림) · 출고(통로 앞 도착 → 짐칸에 실림) 시간 합
    public int InN, OutN;
    public float AisleWaitSec;             // 앞 블록을 빼 둔 통로 앞에서 기다린 시간 합 (입고 · 출고 시간에 들어감)
    public int Relocated;                  // 다시 옮긴 블록 수 (넣거나 꺼낼 때 먼저 뺀 앞 블록 하나 = 1)
    public float CarrySum; public int CarryN;   // 선행탑재 반입대에 넘긴 블록의 짐 싣고 달린 거리 합

    public const float TempPerDay = 1f, PaintWaitPerDay = 10f;   // 벌점 (명세 7장, 10배는 우리가 정한 값)
    public float TempDays(float liveSec) => (TempSec + liveSec) / 86400f;
    public float PaintWaitDays => PaintNoSlotSec / 86400f;
    public float Penalty(float liveTempSec) => TempDays(liveTempSec) * TempPerDay + PaintWaitDays * PaintWaitPerDay;
    public float InAvgMin => InN > 0 ? InSec / InN / 60f : 0f;
    public float OutAvgMin => OutN > 0 ? OutSec / OutN / 60f : 0f;
    public float CarryPerBlock => CarryN > 0 ? CarrySum / CarryN : 0f;

    public SiteMetrics(int transporters) => TaskTime = new float[transporters];

    public void Drive(bool loaded, float meters)
    {
        if (loaded) LoadedM += meters; else EmptyM += meters;
    }

    public void PickedFromTransfer(float wait) { WaitTransferSum += wait; WaitTransferN++; }
    public void PickedFromCell(float wait) { WaitCellSum += wait; WaitCellN++; }
    public void BlockToYard(float lead) { ToYard++; LeadSum += lead; }

    /// <summary>안벽으로 나감. due가 무한대면(계획 없음) 지연을 세지 않음</summary>
    public void ShippedOut(float now, float due)
    {
        Shipped++;
        if (!float.IsInfinity(due) && now > due + 60f) { Late++; LateSum += now - due; }   // 1분까지는 정시로
    }

    public void Sample(float now, float fill)
    {
        if (now < nextSample) return;
        nextSample = now + SampleEvery;
        FillHistory.Add(fill);
        fillSum += fill;
        FillMax = Mathf.Max(FillMax, fill);
    }

    // ───── 화면용 계산 ─────

    public float TotalKm => (LoadedM + EmptyM) / 1000f;
    public float EmptyShare => LoadedM + EmptyM > 0f ? EmptyM / (LoadedM + EmptyM) : 0f;
    public float MetersPerMove => Moves > 0 ? (LoadedM + EmptyM) / Moves : 0f;
    public float FillAvg => FillHistory.Count > 0 ? fillSum / FillHistory.Count : 0f;
    public float LeadAvgMin => ToYard > 0 ? LeadSum / ToYard / 60f : 0f;
    public float WaitTransferAvgMin => WaitTransferN > 0 ? WaitTransferSum / WaitTransferN / 60f : 0f;
    public float WaitCellAvgMin => WaitCellN > 0 ? WaitCellSum / WaitCellN / 60f : 0f;
    public float LateAvgMin => Late > 0 ? LateSum / Late / 60f : 0f;
    public float Utilization(int i, float now) => now > 0f ? Mathf.Clamp01(TaskTime[i] / now) : 0f;
}

/// <summary>규칙 비교 표의 한 줄 (다시 시작해도 남도록 ShipyardSim의 static 목록에 쌓음)</summary>
public class SiteRunSummary
{
    public string Rule;
    public float Hours, MetersPerMove, EmptyShare, FillAvg, WaitCellMin, LateAvgMin;
    public int ToYard, Shipped, Late;
    public float Penalty, TempDays, PaintWaitDays, InMin, OutMin, CarryM;   // 배치 방식 비교 (2026-12-16)
    public int TempSent, RegularMax, Relocated;

    public static SiteRunSummary From(string rule, float simTime, SiteMetrics m) => new()
    {
        Rule = rule, Hours = simTime / 3600f, MetersPerMove = m.MetersPerMove, EmptyShare = m.EmptyShare,
        FillAvg = m.FillAvg, WaitCellMin = m.WaitCellAvgMin, LateAvgMin = m.LateAvgMin,
        ToYard = m.ToYard, Shipped = m.Shipped, Late = m.Late,
    };

    public static SiteRunSummary From(string rule, float simTime, SiteMetrics m, float liveTempSec)
    {
        var r = From(rule, simTime, m);
        r.Penalty = m.Penalty(liveTempSec); r.TempDays = m.TempDays(liveTempSec); r.PaintWaitDays = m.PaintWaitDays;
        r.InMin = m.InAvgMin; r.OutMin = m.OutAvgMin; r.CarryM = m.CarryPerBlock;
        r.TempSent = m.TempSent; r.RegularMax = m.RegularMax; r.Relocated = m.Relocated;
        return r;
    }
}
