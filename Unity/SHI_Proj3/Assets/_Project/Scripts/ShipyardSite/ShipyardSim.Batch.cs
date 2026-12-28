using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Shipyard.V05;
using UnityEngine;

// ─────────────────────────────────────────────────────────────────────────────
//  팀 v0.5 비교 시험 (2026-12-21 「Unity_Handoff_v05_SkipDeadlock」)
//   - 배치 방식 6종 (BatchMethod): slot_near · slot_round · slot_due · slot_proposed · area_corner · area_proposed.
//     자리는 팀 코드 YardPlacementV05.Choose가 고르고, 차량 · 골리앗 · 통로 잠금 · 앞 블록 빼기는 지금 제어기를 그대로 씀
//   - 일괄 실행 (독립 Player, -yardRun <폴더>): job.json 한 줄 = 한 실행. 일정은 job의 blocks_v05.csv, 초기 야적장 비움,
//     실측 날씨 대신 job의 야외 중단 구간 하나만, 검증 모드(강제 통과 없음, 1,800초 넘게 안 풀리면 교착 확정) →
//     교착이면 기록 후 YardBatchV05.Deadlock, 2,200개 반입대 인계가 끝나면 YardBatchV05.Complete. 재시도 · 재시작 없음
//   - Editor Play에서는 일괄 실행을 켜지 않음 (팀 지시). BatchMethod만 정적으로 넣으면 Play에서 배치 방식만 시험할 수 있음
// ─────────────────────────────────────────────────────────────────────────────
public partial class ShipyardSim
{
    public static readonly string[] V05Methods = { "slot_near", "slot_round", "slot_due", "slot_proposed", "area_corner", "area_proposed" };
    /// <summary>팀 v0.5 배치 방식 (null = 끔, 지금 실험 버튼대로)</summary>
    public static string BatchMethod;
    /// <summary>일괄 실행 중 (독립 Player + -yardRun)</summary>
    public static bool Batch => YardBatchV05.Current != null;
    public const int BatchSeed = 20261221;   // 같은 조건 안에서 같은 시드 (모든 실행 공통)
    public const float BatchStep = 5f;       // 고정 걸음 (초). 예전 가변 걸음의 최대값과 같음
    static bool batchTried;
    StreamWriter batchCombined, batchPositions;
    float batchGiveUpAt = float.PositiveInfinity;
    readonly System.Diagnostics.Stopwatch batchWall = new();

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Start 맨 앞에서 한 번: -yardRun이 있으면 일괄 실행 설정</summary>
    static void TryBeginBatch()
    {
        if (batchTried) return;
        batchTried = true;
        if (Application.isEditor) return;
        try
        {
            if (!YardBatchV05.Begin()) return;
        }
        catch (System.Exception e)
        {
            Debug.LogError("YardBatchV05.Begin 실패: " + e);
            Application.Quit(21);
            return;
        }
        var job = YardBatchV05.Current;
        if (System.Array.IndexOf(V05Methods, job.method) < 0)
        {
            Debug.LogError("모르는 방식: " + job.method);
            YardBatchV05.Complete(0, 0);
            return;
        }
        BatchMethod = job.method;
        VerifyOverride = 1; E2ProtectOverride = 0; SeedOverride = BatchSeed;
        FixedStepOverride = BatchStep; StartDay = 0; StartPercent = 0f;
        ForceWeatherCalendar = false;
        // v0.5 교착 수정 (2026-12-21 팀 요청): 일괄 실행에서는 켬. 「-segFix 0」이면 꺼서 앞 42회와 같게
        SegFixOverride = 1;
        var args = System.Environment.GetCommandLineArgs();
        // 2026-12-22 팀 검증 요청: 빼 둘 자리 검사 · 후진 때 놓인 블록 검사도 켬 (「-asideFix 0」 「-backCheck 0」으로 하나씩 끔)
        AsideFixOverride = 1; BackCheckOverride = 1; StaticGuardOverride = 1;
        JamClearOverride = 1;   // 2026-12-23 팀 요청: 교착 3곳 차량 제어 (「-jamClear 0」으로 끔)
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "-segFix") SegFixOverride = args[i + 1] == "0" ? 0 : 1;
            if (args[i] == "-asideFix") AsideFixOverride = args[i + 1] == "0" ? 0 : 1;
            if (args[i] == "-staticGuard") StaticGuardOverride = args[i + 1] == "0" ? 0 : 1;
            if (args[i] == "-jamClear") JamClearOverride = args[i + 1] == "0" ? 0 : 1;
            if (args[i] == "-backCheck") BackCheckOverride = args[i + 1] == "0" ? 0 : 1;
        }
        SiteRunLog.FolderOverride = YardBatchV05.Folder;
        Application.targetFrameRate = -1;
        QualitySettings.vSyncCount = 0;
        Debug.Log($"[v05 batch] {job.condition} {job.method} margin {job.margin_s} stop {job.stop_start_s}..{job.stop_end_s} input {job.input}");
    }

    /// <summary>일괄 실행의 야외 중단 (시작 초 이상 끝 초 미만). 둘 다 0이면 없음</summary>
    bool BatchStopNow
    {
        get
        {
            var j = YardBatchV05.Current;
            return j != null && j.stop_end_s > j.stop_start_s && clock >= j.stop_start_s && clock < j.stop_end_s;
        }
    }

    /// <summary>blocks_v05.csv → 계획 (생산 일정 시트에서 필요한 열만 옮긴 파일, 2,200행)</summary>
    static SitePlanDto LoadCsvPlan(string path)
    {
        var lines = File.ReadAllLines(path, new UTF8Encoding(false));
        var head = lines[0].TrimStart('\uFEFF').Split(',');
        int Col(string n) { int i = System.Array.IndexOf(head, n); if (i < 0) throw new InvalidDataException("열 없음: " + n); return i; }
        int id = Col("block_id"), L = Col("length_m"), B = Col("breadth_m"), H = Col("height_m"), W = Col("weight_t"), ay = Col("allowed_yards"),
            wip = Col("initial_wip"), ready = Col("asm_ready_s"), ah = Col("asm_hours"), ph = Col("paint_hours"), so = Col("ship_out_s");
        float P(string s) => float.Parse(s, Inv);
        var list = new List<SitePlanBlockDto>();
        var seen = new HashSet<string>();
        for (int r = 1; r < lines.Length; r++)
        {
            if (string.IsNullOrWhiteSpace(lines[r])) continue;
            var c = lines[r].Split(',');
            if (!seen.Add(c[id])) throw new InvalidDataException("중복 ID " + c[id]);
            float l = P(c[L]), b = P(c[B]);
            list.Add(new SitePlanBlockDto
            {
                block_id = c[id], in_yard_at_start = false, yard_slot = "",
                release_min = P(c[ready]) / 60f, ship_out_min = P(c[so]) / 60f,
                length_m = l, breadth_m = b, height_m = P(c[H]), weight_t = P(c[W]),
                allowed_yards = c[ay], initial_wip = c[wip].Trim() == "1",
                asm_hours = P(c[ah]), paint_hours = P(c[ph]),
                size_class = l * b < 180f ? "S" : l * b < 300f ? "M" : "L", size_code = "", load_phase = "",
            });
        }
        return new SitePlanDto { plan_id = Path.GetFileName(path), start_date = "2023-01-01", start_hour = 8f, blocks = list.ToArray() };
    }

    // ───────────── 배치 방식 6종 → YardPlacementV05.Choose ─────────────

    static YardPlacementV05.Box BoxOf(YardArea.Strip s, Rect foot, bool turned, float due, YardPlacementV05.Strip row)
    {
        float v = s.AisleNorth ? foot.yMin - s.R.yMin : s.R.yMax - foot.yMax;   // 뒷벽에서 통로 쪽으로
        return new YardPlacementV05.Box
        {
            Row = row, X = Mathf.RoundToInt((foot.xMin - s.R.xMin) * 100f), Y = Mathf.RoundToInt(v * 100f),
            W = Mathf.RoundToInt(foot.width * 100f), H = Mathf.RoundToInt(foot.height * 100f), Rot = turned ? 1 : 0, Due = due,
        };
    }

    static Rect FootOf(YardArea.Strip s, YardPlacementV05.Box b)
    {
        float x = s.R.xMin + b.X / 100f, w = b.W / 100f, h = b.H / 100f;
        float z = s.AisleNorth ? s.R.yMin + b.Y / 100f : s.R.yMax - (b.Y + b.H) / 100f;
        return new Rect(x, z, w, h);
    }

    int ChooseV05(SiteStand from, SiteBlock b)
    {
        var A = AreaMode ? area : (layoutArea ??= YardArea.Build());
        var info = InfoOf(b);
        float Lm = info != null ? Mathf.Max(info.LengthM, info.WidthM) : BlockCatalog.MaxLength;
        float Bm = info != null ? Mathf.Min(info.LengthM, info.WidthM) : BlockCatalog.MaxWidth;
        // 야적장 왕복 거리 = 이 도장 셀 → 정차점 + 정차점 → 반입대의 야적장별 최솟값
        var round = new Dictionary<string, double>();
        foreach (var s in A.Strips)
            foreach (int k in s.Slots)
            {
                string n = SiteRoutes.YardSlots[k].Node;
                float di = Dist(from.Node, n), dout = Dist(n, OutboundNode);
                if (di < 0f || dout < 0f) continue;
                if (!round.TryGetValue(s.YardCode, out double m) || di + dout < m) round[s.YardCode] = di + dout;
            }
        var rows = new List<YardPlacementV05.Strip>();
        for (int si = 0; si < A.Strips.Count; si++)
        {
            var s = A.Strips[si];
            var row = new YardPlacementV05.Strip
            {
                Yard = s.YardCode, Id = si, Cells = s.Slots.Count, LeftM = s.R.xMin,
                YardRoundM = round.TryGetValue(s.YardCode, out double yr) ? yr : 1e7,
            };
            if (AreaMode)
                foreach (var p in s.Spots) row.Active.Add(BoxOf(s, p.Foot, p.Turned, p.Due, row));
            else
                for (int j = 0; j < s.Slots.Count; j++)
                {
                    int k = s.Slots[j];
                    if (!SlotFree(k)) row.Active.Add(new YardPlacementV05.Box { Row = row, Slot = j, Due = slotBlock[k] != null ? slotBlock[k].Due : 0 });
                }
            rows.Add(row);
        }
        void Route(YardPlacementV05.Strip row, double centerU, out double inM, out double outM)
        {
            var s = A.Strips[row.Id];
            string n = NodeFor(s, s.R.xMin + (float)centerU);
            float di = Dist(from.Node, n), dout = Dist(n, OutboundNode);
            inM = di < 0f ? 1e7 : di; outM = dout < 0f ? 1e7 : dout;   // 정적으로 못 가는 자리는 배치도 오류 → 아주 먼 자리로 둠 (geometry 검사에서 확인)
        }
        YardPlacementV05.Box box;
        try
        {
            box = YardPlacementV05.Choose(BatchMethod, Mathf.RoundToInt(Lm * 100f), Mathf.RoundToInt(Bm * 100f), b.Due, clock,
                string.IsNullOrEmpty(b.AllowedYards) ? "W|E1|E2|T" : b.AllowedYards, rows, Route);
        }
        catch (System.ArgumentException e)
        {
            Debug.LogError($"[v05] Choose 실패 {b.Id}: {e.Message}");
            return -1;
        }
        if (box == null) return -1;
        var strip = A.Strips[box.Row.Id];
        if (!AreaMode) return strip.Slots[box.Slot];
        var foot = FootOf(strip, box);
        bool turned = box.Rot == 1;
        var sp = new YardArea.Spot { S = strip, Foot = foot, Turned = turned, Owner = b, Due = b.Due };
        strip.Spots.Add(sp);
        var st = new SiteStand
        {
            Name = $"{strip.YardCode}-a{++areaSeq}", Node = NodeFor(strip, foot.center.x), Pos = new Vector3(foot.center.x, 0f, foot.center.y),
            Yaw = turned ? 90f : strip.AisleNorth ? 180f : 0f, Zone = strip.Zone, OnGround = true,
        };
        return AddSpot(st, sp);
    }

    // ───────────── 일괄 실행 기록 · 종료 ─────────────

    static string N(double v) => double.IsNaN(v) || double.IsInfinity(v) ? "" : v.ToString("0.###", Inv);

    void BatchOpen()
    {
        if (!Batch) return;
        var j = YardBatchV05.Current;
        string dir = YardBatchV05.Folder;
        batchCombined = new StreamWriter(Path.Combine(dir, "combined.csv"), false, new UTF8Encoding(true));
        batchCombined.WriteLine("condition,method,margin_s,block_id,yard,hand_s,finish_s,wait_s,in_s,out_s,moves");
        batchCombined.Flush();
        batchPositions = new StreamWriter(Path.Combine(dir, "positions.csv"), false, new UTF8Encoding(true));
        batchPositions.WriteLine("condition,method,block_id,yard,strip,slot,rot90,u_m,v_m,buffer_w_m,buffer_h_m,reserve_s,settled_s,pickup_s,in_blockers,out_blockers,loaded_m");
        batchPositions.Flush();
        WriteGeometry(Path.Combine(dir, "geometry.csv"));
        float last = 0f;
        foreach (var pb in planNew) last = Mathf.Max(last, pb.ship_out_min * 60f);
        batchGiveUpAt = last + 365f * 86400f;   // 마지막 반출 목표 뒤 1년이 지나도 안 끝나면 FAILED (교착 판정 아님, 안전장치)
        batchWall.Start();
        File.WriteAllText(Path.Combine(dir, "run_info.json"), "{\n"
            + $" \"build\": \"{Application.version}\",\n \"unity\": \"{Application.unityVersion}\",\n \"seed\": {Seed},\n \"step_s\": {BatchStep},\n"
            + $" \"condition\": \"{j.condition}\",\n \"method\": \"{j.method}\",\n \"margin_s\": {j.margin_s},\n \"stop_start_s\": {j.stop_start_s},\n \"stop_end_s\": {j.stop_end_s},\n"
            + $" \"plan\": \"{Plan?.plan_id}\",\n \"plan_blocks\": {PlanTotal},\n \"fleet_t\": [{string.Join(",", FleetCaps())}],\n"
            + $" \"strips\": {layoutArea.Strips.Count},\n \"regular_slots\": {RegularSlots()},\n \"verify\": true,\n \"seg_fix\": {(SegFix ? "true" : "false")},\n \"aside_fix\": {(AsideFix ? "true" : "false")},\n \"backoff_block_check\": {(BackCheck ? "true" : "false")},\n \"static_guard\": {(StaticGuard ? "true" : "false")},\n \"jam_clear\": {(JamClear ? "true" : "false")},\n \"build_id\": \"{Application.version}|{Application.buildGUID}\",\n \"deadlock_s\": {deadlockSec},\n"
            + " \"weather\": \"no record; only the job stop window stops outdoor work\",\n \"initial_yard\": \"empty\"\n}\n", new UTF8Encoding(false));
    }

    IEnumerable<string> FleetCaps() { foreach (var t in rig.Transporters) yield return CapacityOf(t).ToString("0", Inv); }

    int RegularSlots()
    {
        int n = 0;
        foreach (var s in SiteRoutes.YardSlots) if (ShipyardSiteLayout.YardCodeOfSlot(s.Name) != ShipyardSiteLayout.TempYardCode) n++;
        return n;
    }

    void WriteGeometry(string path)
    {
        var sb = new StringBuilder("yard,strip,slot_count,origin_x_m,origin_z_m,u_axis_x,u_axis_z,v_axis_x,v_axis_z,length_u_m,depth_v_m,lane_m,gate_ids\n");
        var A = layoutArea;
        for (int i = 0; i < A.Strips.Count; i++)
        {
            var s = A.Strips[i];
            float oz = s.AisleNorth ? s.R.yMin : s.R.yMax;   // 원점 = 뒷벽 왼쪽 끝, u = +x, v = 뒷벽 → 통로
            var nodes = new List<string>();
            foreach (int k in s.Slots) nodes.Add(SiteRoutes.YardSlots[k].Node);
            sb.Append(SiteRunLog.Row(s.YardCode, i.ToString(Inv), s.Slots.Count.ToString(Inv), N(s.R.xMin), N(oz), "1", "0", "0", s.AisleNorth ? "1" : "-1",
                N(s.R.width), N(s.R.height), N(s.LaneW), string.Join("+", nodes))).Append('\n');
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    static int CountIds(string ids) => string.IsNullOrEmpty(ids) ? 0 : ids.Split('+').Length;

    /// <summary>블록이 선행탑재 반입대에 인계됨 → combined · positions 한 줄씩 (바로 flush)</summary>
    void BatchFinished(SiteBlock b)
    {
        if (!Batch || YardBatchV05.Finished || batchCombined == null) return;
        var j = YardBatchV05.Current;
        var r = Log?.B(b.Id);
        if (r != null)
        {
            batchCombined.WriteLine(SiteRunLog.Row(j.condition, j.method, j.margin_s.ToString(Inv), b.Id, r.Yard,
                SiteRunLog.F(r.Hand), SiteRunLog.F(r.Finish), SiteRunLog.F(r.WaitS), SiteRunLog.F(r.InS), SiteRunLog.F(r.OutS),
                (CountIds(r.FrontIn) + CountIds(r.FrontOut)).ToString(Inv)));
            batchCombined.Flush();
            int zone = int.TryParse(r.Zone, out int z) ? z : -1;
            string slot = "-1";
            if (r.Slot != "-1" && zone >= 0 && zone < layoutArea.Strips.Count)
            {
                int si = SiteRoutes.YardSlots.FindIndex(x => x.Name == r.Slot);
                slot = layoutArea.Strips[zone].Slots.IndexOf(si).ToString(Inv);
            }
            batchPositions.WriteLine(SiteRunLog.Row(j.condition, j.method, b.Id, r.Yard, r.Zone, slot, r.Yaw == 90f ? "1" : "0",
                SiteRunLog.F(r.U), SiteRunLog.F(r.V), SiteRunLog.F(r.W), SiteRunLog.F(r.H),
                SiteRunLog.F(r.Reserve), SiteRunLog.F(r.Settled), SiteRunLog.F(r.Pickup), r.FrontIn, r.FrontOut, SiteRunLog.F(r.LoadedIO)));
            batchPositions.Flush();
        }
        if (ShippedOut >= PlanTotal) BatchEnd("end");
    }

    void BatchCloseFiles()
    {
        batchCombined?.Dispose(); batchCombined = null;
        batchPositions?.Dispose(); batchPositions = null;
        if (!Batch) return;
        File.WriteAllText(Path.Combine(YardBatchV05.Folder, "player_metrics.json"), "{\n"
            + $" \"sim_s\": {N(clock)},\n \"wall_s\": {N(batchWall.Elapsed.TotalSeconds)},\n \"shipped\": {ShippedOut},\n"
            + $" \"peak_regular\": {Metrics.RegularMax},\n \"mean_loaded_m\": {N(MeanLoaded())},\n \"overlap_count\": {OverlapEvents},\n \"static_hit_count\": {StaticHits},\n"
            + $" \"deadlock_count\": {DeadlockCount},\n \"forced_pass_count\": {TimeoutPasses + WideGiveUps},\n \"held_pass_count\": {HeldPasses},\n \"segment_backoffs\": {SegBackOffs},\n \"end_node_holds\": {EndNodeHolds},\n \"backoff_swaps\": {BackoffSwaps},\n \"aside_shifts\": {AsideShifts},\n \"aside_kept\": {AsideKept},\n \"backoff_block_stops\": {BackBlockStops},\n \"guard_stops\": {GuardStops},\n \"guard_turn_alts\": {GuardTurnAlts},\n \"guard_no_turn\": {GuardNoTurn},\n \"guard_skews\": {GuardSkews},\n \"guard_unback\": {GuardUnback},\n \"guard_wait_s\": {GuardWaitSec:0},\n \"jam_clears\": {JamClears},\n \"jam_fresh_paths\": {JamFreshPaths},\n \"jam_no_escape\": {JamNoEscape},\n \"jam_hold_s\": {JamHoldSec:0},\n"
            + ProfJson()
            + $" \"relocated\": {Metrics.Relocated},\n \"temp_sent\": {Metrics.TempSent},\n \"weather_stop_s\": {N(WorkStopTime)}\n}}\n", new UTF8Encoding(false));
    }

    string ProfJson()
    {
        double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        var sb = new StringBuilder(" \"prof_ms\": {");
        for (int k = 0; k < ProfNames.Length; k++) sb.Append(k > 0 ? ", " : "").Append('"').Append(ProfNames[k]).Append("\": ").Append(N(ProfTicks[k] * f));
        sb.Append("},\n \"prof_calls\": {");
        for (int k = 0; k < ProfNames.Length; k++) sb.Append(k > 0 ? ", " : "").Append('"').Append(ProfNames[k]).Append("\": ").Append(ProfCalls[k]);
        return sb.Append("},\n").ToString();
    }

    double MeanLoaded()
    {
        if (Log == null) return double.NaN;
        double s = 0; int n = 0;
        foreach (var pb in planNew) { var r = Log.B(pb.block_id); if (!float.IsNaN(r.Finish)) { s += r.LoadedIO; n++; } }
        return n > 0 ? s / n : double.NaN;
    }

    /// <summary>정상 종료 (2,200개 인계) 또는 안전장치 종료. CSV를 먼저 닫고 Complete</summary>
    void BatchEnd(string why)
    {
        if (!Batch || YardBatchV05.Finished) return;
        EndReason = why;
        FlushLog(why);
        BatchCloseFiles();
        Ready = false; Speed = 0f;
        YardBatchV05.Complete(clock, ShippedOut);
    }

    /// <summary>교착 확정 (검증 모드 deadlockSec) → 기록 한 번, 재시도 · 강제 통과 없이 이 실행 끝</summary>
    void BatchDeadlock(SiteTransporter t, SiteTransporter by, string where, float waited)
    {
        EndReason = "deadlock";
        FlushLog("deadlock");
        BatchCloseFiles();
        Ready = false; Speed = 0f;
        YardBatchV05.Deadlock(clock, ShippedOut, TruckNo(t), t.Load != null ? t.Load.Id : "", where, by != null ? "truck" + TruckNo(by) : "",
            waited, $"{t.State} · node {t.Node} · {Why(t, by)}");
    }

    /// <summary>Tick 끝에서: 안전장치 (마지막 목표 + 1년)</summary>
    void BatchTick()
    {
        if (Batch && !YardBatchV05.Finished && clock >= batchGiveUpAt) BatchEnd("give_up_after_last_due_plus_365d");
    }
}
