using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

/// <summary>
/// 실행 기록 CSV (2026-12-16 팀 답변 「Unity_F1_v2」 3절 · templates 폴더 형식).
/// 실행마다 폴더 하나(exports/runs/&lt;run_id&gt;/)에 UTF-8 CSV: runs · blocks · fleet · events · layout · zones_unity.
/// 시각은 2023-01-01 08:00 = 0 (시뮬레이션 경과 초, 비로 멈춘 날도 포함). 아직 안 일어난 값은 빈칸 (0과 구분).
/// 열 이름 · 순서는 팀 양식 그대로, 뒤에 우리가 더한 열이 붙는다 (필드 추가는 괜찮고 이름 변경은 팀 합의 후).
/// 파일은 에디터 · 데스크톱에서만 쓴다 (WebGL은 파일을 쓸 수 없음)
/// </summary>
public class SiteRunLog
{
    public const string Algorithm = "UNITY_NATIVE";   // 팀 답 4절: Unity 자체 정책. F1을 이식하기 전에는 F1으로 쓰지 않는다

    public class BlockRec
    {
        public string Id, Yard = "", Zone = "", Slot = "", Phase = "", FrontIn = "", FrontOut = "";
        public float U = float.NaN, V = float.NaN, W = float.NaN, H = float.NaN, X = float.NaN, Z = float.NaN, Yaw = float.NaN;
        public float Reserve = float.NaN, Hand = float.NaN, Settled = float.NaN, Pickup = float.NaN, Finish = float.NaN, Due = float.NaN;
        public float LoadedIO;   // 입고(IN) + 출고(OUT) 적재 운행 거리 m (팀 v0.5 positions.loaded_m)
        public float WaitS, InS = float.NaN, OutS = float.NaN, SupportT = float.NaN, Area = float.NaN;
        // 우리가 더한 열
        public float AsmDone = float.NaN, TransferWait = float.NaN, PaintDone = float.NaN, LengthM = float.NaN, WidthM = float.NaN;
        public string SizeCode = "", TempReason = "";
        // 2차 요청 (2026-12-16 Unity_Round2 4절): 앞 공정 시각 · 도장 셀 · 받침 산식 · 차량 배정 중량
        public string PaintCell = "", SupportRule = "", Truck = "";
        public float PaintAssign = float.NaN, AsmPick = float.NaN, PaintIn = float.NaN, PaintOut = float.NaN, CarryT = float.NaN, TruckCap = float.NaN;
        public int Keels = -1, Jacks = -1, Shores = -1;
        public float TempS => Yard == ShipyardSiteLayout.TempYardCode && !float.IsNaN(Hand) && !float.IsNaN(Finish) ? Finish - Hand : float.NaN;
    }

    public readonly string RunId;
    public readonly string Folder;
    public readonly string[] Run;
    readonly Dictionary<string, BlockRec> blocks = new();
    readonly List<string> order = new();
    readonly List<string> fleet = new();
    readonly List<string> events = new();
    public int EventCount => events.Count;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public SiteRunLog(string runId, string[] run)
    {
        RunId = runId; Run = run;
        Folder = FolderOverride ?? (CanWrite ? System.IO.Path.Combine(RepoRoot, "exports", "runs", runId) : null);
    }

    /// <summary>기록 폴더를 직접 정함 (팀 v0.5 일괄 실행: -yardRun 폴더). null = 저장소 exports/runs/&lt;run_id&gt;</summary>
    public static string FolderOverride;

    public static bool CanWrite =>
#if UNITY_WEBGL && !UNITY_EDITOR
        false;
#else
        true;
#endif

    /// <summary>저장소 루트 (Assets → Unity/SHI_Proj3 → Unity → 루트)</summary>
    public static string RepoRoot => System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "..", ".."));

    /// <summary>지금 커밋 (에디터: .git/HEAD를 읽음, 빌드: Application.version)</summary>
    /// <summary>
    /// 스크립트 폴더에 커밋하지 않은 변경이 있나 (에디터만, git status). "clean" · "dirty: 파일 …" · "unknown".
    /// 2차 요청 4절 「커밋과 미커밋 변경 여부」
    /// </summary>
    public static string Dirty()
    {
#if UNITY_EDITOR
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("git", "status --porcelain -- Unity/SHI_Proj3/Assets/_Project/Scripts")
            { WorkingDirectory = RepoRoot, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = System.Diagnostics.Process.Start(psi);
            string o = p.StandardOutput.ReadToEnd().Trim();
            p.WaitForExit(5000);
            if (o.Length == 0) return "clean";
            var names = new List<string>();
            foreach (var line in o.Split('\n')) { var n = line.Trim(); int sl = n.LastIndexOf('/'); names.Add(sl >= 0 ? n.Substring(sl + 1) : n); }
            return "dirty: " + string.Join(" ", names);
        }
        catch (System.Exception) { return "unknown"; }
#else
        return "unknown";
#endif
    }

    public static string Build()
    {
#if UNITY_EDITOR
        try
        {
            string git = System.IO.Path.Combine(RepoRoot, ".git");
            string head = System.IO.File.ReadAllText(System.IO.Path.Combine(git, "HEAD")).Trim();
            if (!head.StartsWith("ref: ")) return head.Substring(0, Mathf.Min(7, head.Length));
            string rf = System.IO.Path.Combine(git, head.Substring(5).Replace('/', System.IO.Path.DirectorySeparatorChar));
            if (System.IO.File.Exists(rf)) return System.IO.File.ReadAllText(rf).Trim().Substring(0, 7);
            string packed = System.IO.Path.Combine(git, "packed-refs");
            if (System.IO.File.Exists(packed))
                foreach (var line in System.IO.File.ReadAllLines(packed))
                    if (line.EndsWith(head.Substring(5))) return line.Substring(0, 7);
        }
        catch (System.Exception) { }
        return "editor";
#else
        return Application.version;
#endif
    }

    public BlockRec B(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (!blocks.TryGetValue(id, out var r)) { r = new BlockRec { Id = id }; blocks[id] = r; order.Add(id); }
        return r;
    }

    public bool Has(string id) => id != null && blocks.ContainsKey(id);

    // 별도 파일 (road_departures.csv · static_hits.csv …): 이름 → (머리글, 줄)
    readonly Dictionary<string, (string header, List<string> rows)> extra = new();
    public void Extra(string file, string header, params string[] cells)
    {
        if (!extra.TryGetValue(file, out var e)) extra[file] = e = (header, new List<string>());
        e.rows.Add(Row(cells));
    }

    public void Event(float t, string ev, string id = "", string truck = "", string other = "", string yard = "", string zone = "",
        float x = float.NaN, float z = float.NaN, float yaw = float.NaN, string reason = "")
    {
        events.Add(Row(RunId, F(t), ev, id, truck, other, yard, zone, F(x), F(z), F(yaw), reason));
    }

    public void Fleet(int attempt, string id, string leg, int truck, float capacity, float mass, float start, float loaded, float finish,
        float emptyM, float loadedM, float accessWait, string from, string to)
    {
        if ((leg == "IN" || leg == "OUT") && !string.IsNullOrEmpty(id) && !float.IsNaN(loadedM)) B(id).LoadedIO += loadedM;
        fleet.Add(Row(RunId, attempt.ToString(Inv), id, leg, truck.ToString(Inv), F(capacity), F(mass), F(start), F(loaded), F(finish),
            F(emptyM), F(loadedM), F(accessWait), from, to));
    }

    public void Flush(float simTime, string extraRunNote = "")
    {
        if (Folder == null) return;
        try
        {
            System.IO.Directory.CreateDirectory(Folder);
            var run = new List<string>(Run) { F(simTime), extraRunNote };
            Write("runs.csv", "run_id,build,seed,schedule,algorithm,mode,weather,speed,margin_s,force_allowed,experiment,collision,start_date,"
                + "dirty,verify,e2_protect,step_s,timer_pause,sim_end_s,note",
                new[] { Row(run.ToArray()) });
            var rows = new List<string>();
            foreach (var id in order)
            {
                var b = blocks[id];
                rows.Add(Row(RunId, b.Id, b.Yard, b.Zone, b.Slot, F(b.U), F(b.V), F(b.W), F(b.H), F(b.X), F(b.Z), F(b.Yaw),
                    F(b.Reserve), F(b.Hand), F(b.Settled), F(b.Pickup), F(b.Finish), F(b.Due), F(b.WaitS), F(b.TempS), F(b.InS), F(b.OutS),
                    b.FrontIn, b.FrontOut, b.Phase, F(b.SupportT), F(b.Area),
                    b.SizeCode, F(b.LengthM), F(b.WidthM), F(b.AsmDone), F(b.TransferWait), F(b.PaintDone), b.TempReason,
                    b.PaintCell, F(b.PaintAssign), F(b.AsmPick), F(b.PaintIn), F(b.PaintOut),
                    b.Keels < 0 ? "" : b.Keels.ToString(Inv), b.Jacks < 0 ? "" : b.Jacks.ToString(Inv), b.Shores < 0 ? "" : b.Shores.ToString(Inv), b.SupportRule,
                    F(b.CarryT), b.Truck, F(b.TruckCap)));
            }
            Write("blocks.csv", "run_id,id,yard,zone,slot,u,v,w,h,x,z,yaw,reserve,hand,settled,pickup,finish,due,wait_s,temp_s,in_s,out_s,front_in,front_out,phase,support_t,area,"
                + "size_code,length_m,width_m,asm_done,transfer_wait,paint_done,temp_reason,"
                + "paint_cell,paint_assign,asm_pick,paint_in,paint_out,keels,jacks,shores,support_rule,carry_t,truck,truck_capacity", rows);
            Write("fleet.csv", "run_id,attempt,id,leg,truck,capacity,mass,start,loaded,finish,empty_m,loaded_m,access_wait_s,from,to", fleet);
            Write("events.csv", "run_id,time_s,event,id,truck,other_id,yard,zone,x,z,yaw,reason", events);
            foreach (var kv in extra) Write(kv.Key, kv.Value.header, kv.Value.rows);
        }
        catch (System.Exception e) { Debug.LogWarning($"SiteRunLog: 기록을 쓰지 못함 ({e.Message})"); }
    }

    void Write(string name, string header, IList<string> rows)
    {
        var sb = new StringBuilder(header.Length + rows.Count * 96);
        sb.Append(header).Append('\n');
        foreach (var r in rows) sb.Append(r).Append('\n');
        System.IO.File.WriteAllText(System.IO.Path.Combine(Folder, name), sb.ToString(), new UTF8Encoding(true));   // BOM: 팀 양식 · 엑셀
    }

    public static string F(float v) => float.IsNaN(v) || float.IsInfinity(v) ? "" : v.ToString(Mathf.Abs(v - Mathf.Round(v)) < 1e-4f ? "0" : "0.###", Inv);

    public static string Row(params string[] cells)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < cells.Length; i++)
        {
            if (i > 0) sb.Append(',');
            string c = cells[i] ?? "";
            if (c.IndexOfAny(new[] { ',', '"', '\n' }) >= 0) sb.Append('"').Append(c.Replace("\"", "\"\"")).Append('"');
            else sb.Append(c);
        }
        return sb.ToString();
    }

    // ───────────── 실측 배치도 (팀 답 3절 layout.csv · 1절 「실제 칸 40개와 구역 경계」) ─────────────

    /// <summary>
    /// layout.csv (칸 40개, 월드 좌표 m) · zones_unity.csv (면적 배치 구역 · 통로 · 금지 영역 사각형).
    /// 칸 크기 = 칸 간격(가장 넓은 블록 + 1 m) × 깊이(가장 긴 블록 30 m + 1 m). yaw_deg는 칸 긴 변 방향 (0 = Z축, 팀 5절 정의)
    /// </summary>
    public void WriteLayout(YardArea area, string paintNode, string outNode)
    {
        if (Folder == null) return;
        try
        {
            System.IO.Directory.CreateDirectory(Folder);
            var G = SiteRoutes.Graph;
            var slots = SiteRoutes.YardSlots;
            var rows = new List<string>();
            foreach (var st in ShipyardSiteLayout.Stations)
            {
                if (st.Role != SiteRole.Yard) continue;
                var walls = WallSides(st);
                for (int k = 0; k < slots.Count; k++)
                {
                    var s = slots[k];
                    if (ShipyardSiteLayout.YardCodeOfSlot(s.Name) != st.Code) continue;
                    int zi = area.Strips.FindIndex(x => x.Slots.Contains(k));
                    var strip = zi >= 0 ? area.Strips[zi] : null;
                    float pitch = st.YardMaxBlockWidth + ShipyardSiteLayout.BlockGap, depth = BlockCatalog.MaxLength + ShipyardSiteLayout.BlockGap;
                    var cell = new Rect(s.Pos.x - pitch / 2f, s.Pos.z - depth / 2f, pitch, depth);
                    float adz = strip != null ? (strip.AisleNorth ? 1f : -1f) : 0f;
                    Vector2 stop = new(float.NaN, float.NaN);
                    foreach (var n in G.Neighbors(s.Node)) if (G.Pos.TryGetValue(n, out var p)) { stop = p; break; }
                    var gIn = GateOf(st.Area, G.Path(s.Node, paintNode));
                    var gOut = GateOf(st.Area, G.Path(s.Node, outNode));
                    // 칸 경계(블록 + 사방 0.5 m)가 야적장 가장자리에서 1 m 안: 공장 벽 쪽이면 예외(벽에 닿아도 됨), 아니면 울타리 이격 부족
                    var blockRect = new Rect(cell.xMin + 0.5f, cell.yMin + 0.5f, cell.width - 1f, cell.height - 1f);
                    string wall = "", fenceShort = "";
                    foreach (var (side, gap) in EdgeGaps(st.Area, blockRect))
                    {
                        if (gap >= 1f - 1e-3f) continue;
                        if (walls.Contains(side)) wall += side; else fenceShort += $"{side}{gap:0.##}";
                    }
                    rows.Add(Row(st.Code, zi.ToString(Inv), s.Name, F(s.Pos.x), F(s.Pos.z), F(depth), F(pitch), "0", "0", F(adz), F(stop.x), F(stop.y),
                        F(gIn.x), F(gIn.y), wall, F(gOut.x), F(gOut.y), s.Node, strip != null ? F(strip.LaneZ) : "", strip != null ? F(strip.LaneW) : "",
                        F(Mathf.Min(MinGap(st.Area, blockRect, walls), 99f)), fenceShort,
                        F(cell.xMin), F(cell.xMax), F(cell.yMin), F(cell.yMax)));
                }
            }
            Write("layout.csv", "yard,zone,slot,center_x,center_z,length_m,width_m,yaw_deg,aisle_dx,aisle_dz,stop_x,stop_z,gate_x,gate_z,wall_exception,"
                + "gate_out_x,gate_out_z,node,lane_z,lane_w,fence_gap_m,fence_short,cell_x_min,cell_x_max,cell_z_min,cell_z_max", rows);

            var z = new List<string>();
            for (int i = 0; i < area.Strips.Count; i++)
            {
                var s = area.Strips[i];
                var names = new List<string>();
                foreach (int k in s.Slots) names.Add(slots[k].Name);
                z.Add(Row("strip", i.ToString(Inv), s.YardCode, F(s.R.xMin), F(s.R.xMax), F(s.R.yMin), F(s.R.yMax), s.AisleNorth ? "N" : "S",
                    F(s.LaneZ), F(s.LaneW), string.Join("+", names), F(s.R.width * s.R.height), "고정 칸이 맞닿은 줄을 합친 면적 배치 구역 (칸 경계 포함)"));
            }
            var lanes = new HashSet<string>();
            foreach (var s in area.Strips)
            {
                string key = s.YardCode + F(s.LaneZ);
                if (!lanes.Add(key)) continue;
                float x0 = float.MaxValue, x1 = float.MinValue;
                foreach (var o in area.Strips) if (o.YardCode == s.YardCode && Mathf.Abs(o.LaneZ - s.LaneZ) < 0.01f) { x0 = Mathf.Min(x0, o.R.xMin); x1 = Mathf.Max(x1, o.R.xMax); }
                z.Add(Row("aisle", "", s.YardCode, F(x0), F(x1), F(s.LaneZ - s.LaneW / 2f), F(s.LaneZ + s.LaneW / 2f), "", F(s.LaneZ), F(s.LaneW), "", "",
                    "줄 통로 (배치 금지, 1차로)"));
            }
            foreach (var st in ShipyardSiteLayout.Stations)
            {
                if (st.Role != SiteRole.Yard) continue;
                z.Add(Row("yard", "", st.Code, F(st.Area.xMin), F(st.Area.xMax), F(st.Area.yMin), F(st.Area.yMax), "", "", F(st.YardAisleWidth), "", F(st.Area.width * st.Area.height),
                    "야적장 울타리 · 벽 경계. 벽 쪽: " + string.Join("", WallSides(st))));
                var cb = st.CenterBuildingRect;
                if (cb.width > 0f)
                    z.Add(Row("forbidden", "", st.Code, F(cb.xMin), F(cb.xMax), F(cb.yMin), F(cb.yMax), "", "", "", "", F(cb.width * cb.height), "관측 건물 (배치 금지)"));
            }
            Write("zones_unity.csv", "kind,zone,yard,x_min,x_max,z_min,z_max,aisle_side,lane_z,lane_w,slots,area_m2,note", z);
        }
        catch (System.Exception e) { Debug.LogWarning($"SiteRunLog: 배치도를 쓰지 못함 ({e.Message})"); }
    }

    /// <summary>야적장 가장자리 중 공장 건물이 맞닿은 쪽 (N · S · E · W)</summary>
    static HashSet<string> WallSides(SiteStation yard)
    {
        var set = new HashSet<string>();
        var a = yard.Area;
        foreach (var b in ShipyardSiteLayout.Stations)
        {
            if (b.Kind != SiteKind.Building) continue;
            var r = b.Area;
            bool xOver = r.xMin < a.xMax - 1f && r.xMax > a.xMin + 1f, zOver = r.yMin < a.yMax - 1f && r.yMax > a.yMin + 1f;
            if (xOver && Mathf.Abs(r.yMax - a.yMin) < 0.6f) set.Add("S");
            if (xOver && Mathf.Abs(r.yMin - a.yMax) < 0.6f) set.Add("N");
            if (zOver && Mathf.Abs(r.xMax - a.xMin) < 0.6f) set.Add("W");
            if (zOver && Mathf.Abs(r.xMin - a.xMax) < 0.6f) set.Add("E");
        }
        return set;
    }

    static IEnumerable<(string side, float gap)> EdgeGaps(Rect yard, Rect r)
    {
        yield return ("S", r.yMin - yard.yMin);
        yield return ("N", yard.yMax - r.yMax);
        yield return ("W", r.xMin - yard.xMin);
        yield return ("E", yard.xMax - r.xMax);
    }

    static float MinGap(Rect yard, Rect r, HashSet<string> walls)
    {
        float m = float.MaxValue;
        foreach (var (side, gap) in EdgeGaps(yard, r)) if (!walls.Contains(side)) m = Mathf.Min(m, gap);
        return m;
    }

    /// <summary>칸에서 나가는 길이 야적장 경계를 처음 벗어나는 노드 (출입구)</summary>
    static Vector2 GateOf(Rect yard, List<string> path)
    {
        if (path == null) return new Vector2(float.NaN, float.NaN);
        var G = SiteRoutes.Graph;
        var big = new Rect(yard.xMin - 0.5f, yard.yMin - 0.5f, yard.width + 1f, yard.height + 1f);
        foreach (var n in path)
            if (G.Pos.TryGetValue(n, out var p) && !big.Contains(p)) return p;
        return new Vector2(float.NaN, float.NaN);
    }
}
