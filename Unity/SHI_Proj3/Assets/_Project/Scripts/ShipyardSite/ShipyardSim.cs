using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 가상 조선소 블록 흐름 시뮬레이션. 시간은 "시뮬레이션 초"로 세고, 화면 속도(Speed)를 곱해 흐른다.
///
///   1 조립   대조립 칸 2개에서 블록이 납작한 판부터 제 높이로 자란다 (assemblyTime)
///   2 크레인  다 된 블록을 천장 크레인이 들어 동문 안 반출대에 내려놓는다 (반출대가 비어 있을 때만)
///   3 운반   빈 도장 셀이 있으면 트랜스포터가 반출대 → 셀로 나른다
///   4 도장   셀에서 프라이머색 → 도장색 (paintTime). 표시등: 회색 빔 · 파랑 들어오는 중 · 주황 도장 중 · 초록 끝
///   5 운반   빈 적치장 칸이 있으면 셀 → 칸으로 나른다 (칸은 계획 JSON의 yard_slot, 없으면 칸 고르기 규칙 SlotRule)
///   6 반출   계획이 있으면 반출 시각(ship_out_min)이 된 블록을, 없으면 적치율이 shipOutAbove를 넘을 때 가장 오래 둔 블록을
///            안벽(OUT)으로 내보낸다 (탑재로 나감)
///
/// C 단계 (데이터 연동): 계획 JSON(StreamingAssets/shipyard/site_plan.json, SitePlanDto)을 읽어 블록 번호·조립 시작 가능 시각·
/// 반출 시각·지정 칸을 따른다. 지표는 SiteMetrics 한 곳에서 센다. 칸 고르기 규칙을 바꾸면 장면을 처음부터 다시 돌리고,
/// 바꾸기 전 결과는 비교 표(History)에 남는다.
///
/// 트랜스포터는 SiteRoutes 길 그래프로 최단 경로를 찾고, 꺾이는 곳에서 제자리 회전, 반대 방향이면 후진한다.
/// 앞 26 m 안에 다른 차가 있으면 멈추고, 10초 넘게 막히면 그냥 지나간다 (교착 방지, 그레이박스라 겹침 허용).
/// </summary>
public class ShipyardSim : MonoBehaviour
{
    [SerializeField] ShipyardSiteBuilder builder;
    [SerializeField] int seed = 7;

    [Header("공정 시간 (시뮬레이션 초)")]
    [SerializeField] float assemblyTime = 600f;
    [SerializeField] float paintTime = 900f;
    [SerializeField] float respawnDelay = 60f;
    [SerializeField] float startHour = 8f;

    [Header("장비 속도")]
    [SerializeField] float loadedSpeed = 2f;      // m/s (실제 SPMT는 짐 싣고 시속 5 km 안팎)
    [SerializeField] float emptySpeed = 3f;
    [SerializeField] float turnSpeed = 12f;       // 도/s
    [SerializeField] float liftSpeed = 0.1f;      // m/s
    [SerializeField] float bridgeSpeed = 0.8f;    // 천장 크레인 다리 m/s
    [SerializeField] float trolleySpeed = 0.6f;
    [SerializeField] float hoistSpeed = 0.4f;

    [Header("적치장")]
    [SerializeField, Range(0f, 1f)] float initialYardFill = 0.45f;
    [Tooltip("계획이 없을 때만: 적치율이 이 값을 넘으면 가장 오래 둔 블록을 반출")]
    [SerializeField, Range(0f, 1f)] float shipOutAbove = 0.6f;

    [Header("계획 (C 단계)")]
    [Tooltip("StreamingAssets/shipyard/ 아래 파일. 없으면 계획 없이 B 단계 규칙대로")]
    [SerializeField] string planFile = SitePlan.DefaultFile;
    [Tooltip("반출일 고려 규칙: 반출까지 이만큼(초) 이상 남은 블록은 가장 불리한 칸으로")]
    [SerializeField] float dueHorizon = 6f * 3600f;
    [Tooltip("계획이 있을 때 동시에 반출하러 가는 블록 수")]
    [SerializeField] int maxOutgoing = 2;
    [Tooltip("반출 출발 여유(초): 빈 차가 칸까지 오고 싣는 시간. 칸 → 안벽 운반 시간에 더해 그만큼 납기보다 먼저 출발")]
    [SerializeField] float shipOutMargin = 300f;

    /// <summary>적치장 칸 고르기 규칙 (계획 JSON이 칸을 정하지 않은 블록에 씀)</summary>
    public enum SlotRule { Nearest, RoundTrip, DueAware }
    public static readonly string[] RuleNames = { "가까운 칸", "왕복 최단", "반출일 고려" };
    public static readonly string[] RuleDescs =
    {
        "도장 셀에서 길 따라 가장 가까운 빈 칸",
        "셀 → 칸 + 칸 → 안벽 거리 합이 가장 짧은 빈 칸",
        "왕복 거리 순으로 줄 세운 빈 칸 중, 곧 나갈 블록일수록 앞쪽(좋은 칸), 오래 둘 블록은 뒤쪽",
    };
    // static: 규칙을 바꿔 장면을 다시 불러도 남는 값
    public static SlotRule SelectedRule = SlotRule.Nearest;
    public static readonly List<SiteRunSummary> History = new();
    static float keepSpeed = -1f;

    public SlotRule Rule { get; private set; }
    public SitePlanDto Plan { get; private set; }
    public int PlanStarted, PlanTotal, PlanSlotUsed;
    public SiteMetrics Metrics { get; private set; }
    public bool Ready { get; private set; }
    readonly List<SitePlanBlockDto> planNew = new();
    readonly Dictionary<(string, string), float> distCache = new();

    /// <summary>화면 속도: 1초에 시뮬레이션 몇 초가 흐르는지 (0 = 멈춤)</summary>
    public float Speed = 5f;
    public float SimTime { get; private set; }
    public int Made, PaintedCount, ShippedOut;
    public readonly List<SiteBlock> Blocks = new();

    float dt;
    System.Random rng;
    ShipyardSiteBuilder.SiteRig rig;
    BridgeCrane crane;
    int nextId = 1;

    // 자리마다 놓인 블록과 예약 상태
    SiteBlock[] asmBlock;
    float[] asmProgress, asmEmptySince;
    SiteBlock transferBlock;
    bool transferIncoming, transferTaken;
    SiteBlock[] cellBlock;
    float[] cellProgress;
    bool[] cellReserved, cellTaken;
    SiteBlock[] slotBlock;
    bool[] slotReserved, slotTaken;
    readonly List<Task> pending = new();
    readonly Dictionary<SiteTransporter, float> idleSince = new();

    class Task
    {
        public SiteBlock Block;
        public SiteStand From, To;    // To == null → 안벽 OUT으로 반출
        public System.Action OnPicked, OnDropped;
    }

    static readonly Color LampOff = new(0.35f, 0.35f, 0.35f), LampIncoming = new(0.2f, 0.45f, 0.95f),
        LampWork = new(0.95f, 0.45f, 0.1f), LampDone = new(0.2f, 0.85f, 0.3f);

    async void Start()
    {
        if (builder == null) builder = GetComponent<ShipyardSiteBuilder>();
        Rule = SelectedRule;
        if (keepSpeed >= 0f) Speed = keepSpeed;
        Plan = string.IsNullOrEmpty(planFile) ? null : await SitePlan.Load(planFile);
        if (this == null) return;   // 읽는 동안 장면이 바뀜

        rig = builder.Rig;
        Metrics = new SiteMetrics(rig.Transporters.Count);
        crane = rig.Crane;
        crane.Load = null;
        crane.State = "대기";
        foreach (var t in rig.Transporters) t.Reset();
        rng = new System.Random(seed);

        int na = SiteRoutes.Assembly.Count, nc = SiteRoutes.PaintCells.Count, ny = SiteRoutes.YardSlots.Count;
        asmBlock = new SiteBlock[na]; asmProgress = new float[na]; asmEmptySince = new float[na];
        for (int i = 0; i < na; i++) asmEmptySince[i] = -respawnDelay * (1f - i * 0.5f);   // 두 칸이 엇갈려 시작
        cellBlock = new SiteBlock[nc]; cellProgress = new float[nc]; cellReserved = new bool[nc]; cellTaken = new bool[nc];
        slotBlock = new SiteBlock[ny]; slotReserved = new bool[ny]; slotTaken = new bool[ny];

        // 적치장에 처음부터 있는 블록: 구운 장면이면 장면의 블록을 쓰고, 아니면 여기서 만든다. 놓인 지 0 ~ 2시간으로 둔다
        var infos = rig.Dynamic.GetComponentsInChildren<SiteBlockInfo>();
        if (infos.Length == 0)
        {
            SpawnInitialYard(rig);
            infos = rig.Dynamic.GetComponentsInChildren<SiteBlockInfo>();
        }
        // 계획: 처음부터 적치장에 있는 블록은 block_id로 반출 시각을 맞추고, 나머지는 조립 시작 가능 시각 순으로 줄 세움
        var planById = new Dictionary<string, SitePlanBlockDto>();
        if (Plan != null)
        {
            foreach (var pb in Plan.blocks)
            {
                if (pb.in_yard_at_start) planById[pb.block_id] = pb;
                else planNew.Add(pb);
            }
            planNew.Sort((a, c) => a.release_min.CompareTo(c.release_min));
            PlanTotal = planNew.Count;
        }
        foreach (var info in infos)
        {
            if (info.Slot < 0 || info.Slot >= ny || slotBlock[info.Slot] != null) continue;
            var b = SiteBlock.From(info);
            if (planById.TryGetValue(info.Id, out var pb)) b.Due = pb.ship_out_min * 60f;
            b.YardTime = -(float)rng.NextDouble() * 7200f;
            b.State = $"적치 {SiteRoutes.YardSlots[info.Slot].Name}";
            slotBlock[info.Slot] = b;
            Blocks.Add(b);
            if (int.TryParse(info.Id.Replace("B-", ""), out int n)) nextId = Mathf.Max(nextId, n + 1);
        }
        for (int i = 0; i < nc; i++) SetLamp(i, LampOff);
        StartCoroutine(CraneLoop());
        Ready = true;
    }

    /// <summary>
    /// 칸 고르기 규칙을 바꾸고 처음부터 다시 돌린다. 지금 결과는 비교 표에 남긴다 (10분 넘게 돌았을 때만).
    /// 장면을 다시 불러야 구워 둔 처음 적치장 블록·트랜스포터 위치까지 처음 상태로 돌아간다
    /// </summary>
    public void Restart(SlotRule rule)
    {
        if (Ready && SimTime > 600f) History.Add(SiteRunSummary.From(RuleNames[(int)Rule], SimTime, Metrics));
        SelectedRule = rule;
        keepSpeed = Speed;
#if UNITY_EDITOR
        // 에디터 Play에서는 장면이 빌드 목록에 없어도 되게 경로로 불러온다
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(gameObject.scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        SceneManager.LoadScene(gameObject.scene.buildIndex);
#endif
    }

    /// <summary>
    /// 적치장에 처음부터 있는 블록 (도장 끝, 칸의 initialYardFill 비율). 굽기(편집 모드)에서도 부른다 → 블록이 장면에 저장됨.
    /// 블록마다 SiteBlockInfo.Slot에 칸 번호를 적어 두어 Play 때 다시 알아본다
    /// </summary>
    public void SpawnInitialYard(ShipyardSiteBuilder.SiteRig r)
    {
        var rnd = new System.Random(seed);
        int id = 1;
        for (int i = 0; i < SiteRoutes.YardSlots.Count; i++)
        {
            if (rnd.NextDouble() > initialYardFill) continue;
            var st = SiteRoutes.YardSlots[i];
            var b = SiteBlock.Create(r.Dynamic, $"B-{id++:000}", rnd, r.BlockPainted);
            b.T.SetPositionAndRotation(st.Pos + Vector3.up * SiteRoutes.StandTop, Quaternion.Euler(0f, st.Yaw, 0f));
            b.Go.GetComponent<SiteBlockInfo>().Slot = i;
        }
    }

    /// <summary>새 블록 (조립 칸에서 프라이머색으로 시작). 계획이 있으면 번호·반출 시각·지정 칸을 계획에서</summary>
    SiteBlock NewBlock(SiteStand at, SitePlanBlockDto pb)
    {
        string id = pb != null && !string.IsNullOrEmpty(pb.block_id) ? pb.block_id : $"B-{nextId++:000}";
        var b = SiteBlock.Create(rig.Dynamic, id, rng, rig.BlockPrimer);
        if (pb != null)
        {
            b.Due = pb.ship_out_min * 60f;
            b.PlanSlot = string.IsNullOrEmpty(pb.yard_slot) ? null : pb.yard_slot;
        }
        b.T.SetPositionAndRotation(at.Pos + Vector3.up * SiteRoutes.StandTop, Quaternion.Euler(0f, at.Yaw, 0f));
        b.BornTime = SimTime;
        Blocks.Add(b);
        return b;
    }

    void Update()
    {
        if (!Ready) return;
        dt = Time.deltaTime * Speed;
        SimTime += dt;
        for (int i = 0; i < rig.Transporters.Count; i++)
            if (onTask.Contains(rig.Transporters[i])) Metrics.TaskTime[i] += dt;
        Metrics.Sample(SimTime, YardCount / (float)slotBlock.Length);
        Assembly();
        Painting();
        MakeTasks();
        AssignTasks();
    }

    // ───────────────────────── 조립 ─────────────────────────

    void Assembly()
    {
        for (int i = 0; i < asmBlock.Length; i++)
        {
            var st = SiteRoutes.Assembly[i];
            if (asmBlock[i] == null)
            {
                if (SimTime - asmEmptySince[i] < respawnDelay) continue;
                SitePlanBlockDto pb = null;
                if (Plan != null)
                {
                    // 계획 순서대로, 조립 시작 가능 시각이 된 블록만. 계획이 끝나면 더 만들지 않음
                    if (PlanStarted >= planNew.Count || SimTime < planNew[PlanStarted].release_min * 60f) continue;
                    pb = planNew[PlanStarted++];
                }
                var b = NewBlock(st, pb);
                asmBlock[i] = b;
                asmProgress[i] = 0f;
                b.SetGrowth(0f);
                Made++;
                continue;
            }
            if (asmProgress[i] >= 1f) continue;
            asmProgress[i] = Mathf.Min(1f, asmProgress[i] + dt / assemblyTime);
            asmBlock[i].SetGrowth(asmProgress[i]);
            asmBlock[i].State = asmProgress[i] < 1f ? $"조립 중 {asmProgress[i]:P0}" : "조립 끝 · 크레인 대기";
        }
    }

    /// <summary>천장 크레인: 조립 끝난 블록을 반출대가 비면 옮긴다 (한 번에 하나)</summary>
    IEnumerator CraneLoop()
    {
        const float carryHook = 14f;   // 들고 다닐 때 훅 높이: 블록 밑면이 비계(6 m) 위로
        while (true)
        {
            int i = -1;
            for (int k = 0; k < asmBlock.Length; k++)
                if (asmBlock[k] != null && asmProgress[k] >= 1f) { i = k; break; }
            if (i < 0 || transferBlock != null || transferIncoming) { crane.State = "대기"; yield return null; continue; }

            transferIncoming = true;
            var b = asmBlock[i];
            crane.State = $"{b.Id} 집으러 감";
            yield return CraneMove(b.T.position.x, b.T.position.z);
            yield return Hoist(b.T.position.y + b.Height + 0.6f);
            crane.Load = b;
            asmBlock[i] = null;
            asmEmptySince[i] = SimTime;
            b.State = "크레인으로 운반 중";
            crane.State = $"{b.Id} → 반출대";
            yield return Hoist(carryHook);
            yield return CraneMove(SiteRoutes.Transfer.Pos.x, SiteRoutes.Transfer.Pos.z);
            yield return Hoist(SiteRoutes.StandTop + b.Height + 0.6f);
            crane.Load = null;
            transferBlock = b;
            b.WaitSince = SimTime;
            transferIncoming = false;
            transferTaken = false;
            b.State = "반출대 · 운반 대기";
            crane.State = "복귀";
            yield return Hoist(carryHook);
        }
    }

    IEnumerator CraneMove(float x, float z)
    {
        while (true)
        {
            float cx = Mathf.MoveTowards(crane.X, x, bridgeSpeed * dt);
            float cz = Mathf.MoveTowards(crane.Z, z, trolleySpeed * dt);
            crane.Set(cx, cz, crane.HookY);
            if (Mathf.Abs(cx - Mathf.Clamp(x, crane.XMin, crane.XMax)) < 0.01f && Mathf.Abs(cz - Mathf.Clamp(z, crane.ZMin, crane.ZMax)) < 0.01f) yield break;
            yield return null;
        }
    }

    IEnumerator Hoist(float y)
    {
        while (Mathf.Abs(crane.HookY - y) > 0.005f)
        {
            crane.Set(crane.X, crane.Z, Mathf.MoveTowards(crane.HookY, y, hoistSpeed * dt));
            yield return null;
        }
    }

    // ───────────────────────── 도장 ─────────────────────────

    void Painting()
    {
        for (int i = 0; i < cellBlock.Length; i++)
        {
            var b = cellBlock[i];
            if (b == null) { SetLamp(i, cellReserved[i] ? LampIncoming : LampOff); continue; }
            if (cellProgress[i] < 1f)
            {
                cellProgress[i] = Mathf.Min(1f, cellProgress[i] + dt / paintTime);
                b.SetColor(Color.Lerp(SiteBlock.Primer, SiteBlock.Painted, cellProgress[i]));
                b.State = $"도장 중 {cellProgress[i]:P0}";
                SetLamp(i, LampWork);
                if (cellProgress[i] >= 1f) { PaintedCount++; b.WaitSince = SimTime; }
            }
            else
            {
                if (!cellTaken[i]) b.State = "도장 끝 · 운반 대기";
                SetLamp(i, LampDone);
            }
        }
    }

    void SetLamp(int i, Color c)
    {
        var r = rig.CellLamps[i];
        if (r == null) return;
        var mpb = new MaterialPropertyBlock();
        mpb.SetColor("_BaseColor", c);
        mpb.SetColor("_EmissionColor", c);
        r.SetPropertyBlock(mpb);
    }

    // ───────────────────────── 운반 일감 ─────────────────────────

    /// <summary>자리 상태를 보고 운반 일감을 만든다. 도착할 자리는 일감을 만들 때 예약한다</summary>
    void MakeTasks()
    {
        // 반출대 → 빈 도장 셀
        if (transferBlock != null && !transferTaken)
        {
            int c = -1;
            for (int k = 0; k < cellBlock.Length; k++) if (cellBlock[k] == null && !cellReserved[k]) { c = k; break; }
            if (c >= 0)
            {
                var b = transferBlock;
                int cell = c;
                transferTaken = true;
                cellReserved[cell] = true;
                pending.Add(new Task
                {
                    Block = b, From = SiteRoutes.Transfer, To = SiteRoutes.PaintCells[cell],
                    OnPicked = () => { transferBlock = null; Metrics.PickedFromTransfer(SimTime - b.WaitSince); },
                    OnDropped = () => { cellBlock[cell] = b; cellProgress[cell] = 0f; cellReserved[cell] = false; cellTaken[cell] = false; },
                });
            }
        }

        // 도장 끝난 셀 → 적치장 빈 칸 (계획이 정한 칸, 없으면 규칙)
        for (int k = 0; k < cellBlock.Length; k++)
        {
            if (cellBlock[k] == null || cellProgress[k] < 1f || cellTaken[k]) continue;
            var b = cellBlock[k];
            int slot = ChooseSlot(SiteRoutes.PaintCells[k], b);
            if (slot < 0) break;
            int cell = k;
            cellTaken[cell] = true;
            slotReserved[slot] = true;
            pending.Add(new Task
            {
                Block = b, From = SiteRoutes.PaintCells[cell], To = SiteRoutes.YardSlots[slot],
                OnPicked = () => { cellBlock[cell] = null; cellTaken[cell] = false; Metrics.PickedFromCell(SimTime - b.WaitSince); },
                OnDropped = () =>
                {
                    slotBlock[slot] = b; slotReserved[slot] = false; slotTaken[slot] = false;
                    b.YardTime = SimTime; b.State = $"적치 {SiteRoutes.YardSlots[slot].Name}";
                    Metrics.BlockToYard(SimTime - b.BornTime);
                },
            });
        }

        // 반출: 계획이 있으면 반출 시각이 된 블록(이른 것부터, 동시에 maxOutgoing개까지),
        //       없으면 적치율이 shipOutAbove를 넘을 때 가장 오래 둔 블록 (한 번에 하나)
        int outgoing = 0;
        for (int k = 0; k < slotTaken.Length; k++) if (slotTaken[k]) outgoing++;
        while (outgoing < (Plan != null ? maxOutgoing : 1))
        {
            int pick = -1;
            for (int k = 0; k < slotBlock.Length; k++)
            {
                var c = slotBlock[k];
                if (c == null || slotTaken[k]) continue;
                if (Plan != null)
                {
                    // 납기에 안벽에 닿도록: 칸 → 안벽 운반 시간 + 여유만큼 먼저 출발
                    float leave = c.Due - Dist(SiteRoutes.YardSlots[k].Node, SiteRoutes.OutNode) / loadedSpeed - shipOutMargin;
                    if (leave <= SimTime && (pick < 0 || c.Due < slotBlock[pick].Due)) pick = k;
                }
                else if (YardFill >= shipOutAbove && (pick < 0 || c.YardTime < slotBlock[pick].YardTime)) pick = k;
            }
            if (pick < 0) break;
            var b = slotBlock[pick];
            int slot = pick;
            slotTaken[slot] = true;
            outgoing++;
            b.State = "반출 대기";
            pending.Add(new Task
            {
                Block = b, From = SiteRoutes.YardSlots[slot], To = null,
                OnPicked = () => { slotBlock[slot] = null; slotTaken[slot] = false; },
                OnDropped = () => { ShippedOut++; Metrics.ShippedOut(SimTime, b.Due); Blocks.Remove(b); Destroy(b.Go); },
            });
        }
    }

    /// <summary>
    /// 적치장 칸 고르기. 1) 계획 JSON이 정한 칸(yard_slot)이 비어 있으면 그 칸 2) 아니면 규칙(Rule)대로.
    /// TODO(팀 확정): 팀 적치 최적화 엔진은 yard_slot으로 칸을 넘겨주면 된다 (탑재 순서·꺼낼 때 치울 블록 수를 반영한 결과).
    /// 지금 적치장은 칸마다 통로에서 바로 들어가므로 "앞 블록 치우기"는 없다
    /// </summary>
    int ChooseSlot(SiteStand from, SiteBlock b)
    {
        var slots = SiteRoutes.YardSlots;
        if (b.PlanSlot != null)
        {
            int k = slots.FindIndex(s => s.Name == b.PlanSlot || s.Node == b.PlanSlot);
            if (k >= 0 && SlotFree(k)) { PlanSlotUsed++; return k; }
        }
        var free = new List<(int k, float cost)>();
        for (int k = 0; k < slots.Count; k++)
        {
            if (!SlotFree(k)) continue;
            float dIn = Dist(from.Node, slots[k].Node);
            if (dIn < 0f) continue;
            float cost = Rule == SlotRule.Nearest ? dIn : dIn + Dist(slots[k].Node, SiteRoutes.OutNode);
            free.Add((k, cost));
        }
        if (free.Count == 0) return -1;
        free.Sort((a, c) => a.cost.CompareTo(c.cost));
        if (Rule != SlotRule.DueAware || float.IsInfinity(b.Due)) return free[0].k;
        // 반출까지 남은 시간이 짧을수록 줄 앞(왕복 거리 짧은 칸), 길수록 뒤 → 좋은 칸을 곧 나갈 블록에게 아껴 둠
        float u = Mathf.Clamp01((b.Due - SimTime) / dueHorizon);
        return free[Mathf.RoundToInt(u * (free.Count - 1))].k;
    }

    bool SlotFree(int k) => slotBlock[k] == null && !slotReserved[k];

    /// <summary>길 그래프 위 거리 (캐시). 길이 없으면 −1</summary>
    float Dist(string a, string b)
    {
        if (distCache.TryGetValue((a, b), out float d)) return d;
        var path = SiteRoutes.Graph.Path(a, b);
        d = path == null ? -1f : SiteRoutes.Graph.Length(path);
        distCache[(a, b)] = d;
        return d;
    }

    public float YardFill
    {
        get
        {
            if (slotBlock == null) return 0f;
            int n = 0;
            for (int k = 0; k < slotBlock.Length; k++) if (slotBlock[k] != null || slotReserved[k]) n++;
            return n / (float)slotBlock.Length;
        }
    }

    public int YardCount
    {
        get { int n = 0; if (slotBlock != null) foreach (var b in slotBlock) if (b != null) n++; return n; }
    }

    /// <summary>먼저 생긴 일감부터, 출발지까지 길이 가장 짧은 빈 트랜스포터에게. 일 없는 차는 30초 뒤 대기 자리로</summary>
    void AssignTasks()
    {
        while (pending.Count > 0)
        {
            var task = pending[0];
            SiteTransporter best = null;
            float bestD = float.MaxValue;
            foreach (var t in rig.Transporters)
            {
                if (t.Busy) continue;
                var p = SiteRoutes.Graph.Path(t.Node, task.From.Node);
                if (p == null) continue;
                float d = SiteRoutes.Graph.Length(p);
                if (d < bestD) { bestD = d; best = t; }
            }
            if (best == null) break;
            pending.RemoveAt(0);
            best.Busy = true;
            StartCoroutine(RunTask(best, task));
        }
        foreach (var t in rig.Transporters)
        {
            if (t.Busy) { idleSince.Remove(t); continue; }
            if (!idleSince.ContainsKey(t)) idleSince[t] = SimTime;
            if (t.Node != t.Home && SimTime - idleSince[t] > 30f && pending.Count == 0)
            {
                t.Busy = true;
                StartCoroutine(GoHome(t));
            }
        }
    }

    readonly HashSet<SiteTransporter> onTask = new();

    IEnumerator RunTask(SiteTransporter t, Task task)
    {
        onTask.Add(t);
        string dest = task.To != null ? task.To.Name : "안벽 (탑재)";
        t.State = $"{task.Block.Id} 가지러 {task.From.Name}";
        yield return Drive(t, SiteRoutes.Graph.Path(t.Node, task.From.Node));
        t.State = $"{task.Block.Id} 싣는 중";
        yield return Deck(t, up: true, task.Block);
        task.OnPicked?.Invoke();
        task.Block.State = $"운반 중 → {dest}";
        t.State = $"{task.Block.Id} → {dest}";
        string to = task.To != null ? task.To.Node : SiteRoutes.OutNode;
        yield return Drive(t, SiteRoutes.Graph.Path(t.Node, to));
        if (task.To != null)
        {
            t.State = $"{task.Block.Id} 내리는 중";
            yield return Deck(t, up: false, task.Block);
        }
        else
        {
            // 안벽: 탑재 쪽으로 넘겨줌 (블록은 장면에서 사라짐)
            t.Load = null;
            yield return Deck(t, up: false, null);
        }
        task.OnDropped?.Invoke();
        Metrics.Moves++;
        onTask.Remove(t);
        t.State = "대기";
        t.Busy = false;
    }

    IEnumerator GoHome(SiteTransporter t)
    {
        t.State = "대기 자리로";
        yield return Drive(t, SiteRoutes.Graph.Path(t.Node, t.Home));
        t.State = "대기";
        t.Busy = false;
    }

    /// <summary>
    /// 짐칸 올리기/내리기. 올릴 때는 짐칸 윗면이 받침대 높이에 닿는 순간 블록을 짐칸에 붙이고,
    /// 내릴 때는 받침대 높이에서 블록을 떼어 받침대 위에 남긴다
    /// </summary>
    IEnumerator Deck(SiteTransporter t, bool up, SiteBlock b)
    {
        float max = SiteRoutes.DeckHigh - SiteRoutes.DeckLow;
        float target = up ? max : 0f;
        while (true)
        {
            t.SetLift(Mathf.MoveTowards(t.Lift, target, liftSpeed * dt));
            if (b != null)
            {
                if (up && t.Load == null && t.DeckTop >= SiteRoutes.StandTop)
                {
                    b.T.SetParent(t.Deck, true);
                    t.Load = b;
                }
                if (!up && t.Load == b && t.DeckTop <= SiteRoutes.StandTop)
                {
                    b.T.SetParent(rig.Dynamic, true);
                    var p = b.T.position;
                    b.T.position = new Vector3(p.x, SiteRoutes.StandTop, p.z);
                    t.Load = null;
                }
            }
            if (Mathf.Approximately(t.Lift, target)) yield break;
            yield return null;
        }
    }

    /// <summary>경로를 따라 달린다: 꺾이면 제자리 회전, 반대 방향이면 후진. 앞이 막히면 기다린다</summary>
    IEnumerator Drive(SiteTransporter t, List<string> path)
    {
        if (path == null) yield break;
        for (int i = 1; i < path.Count; i++)
        {
            Vector3 target = SiteRoutes.Graph.World(path[i]);
            Vector3 d = target - t.Root.position;
            d.y = 0f;
            if (d.magnitude > 0.01f)
            {
                float want = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                if (Mathf.Abs(Mathf.DeltaAngle(t.Yaw, want)) <= 135f)
                    while (Mathf.Abs(Mathf.DeltaAngle(t.Yaw, want)) > 0.3f)
                    {
                        t.Yaw = Mathf.MoveTowardsAngle(t.Yaw, want, turnSpeed * dt);
                        yield return null;
                    }
                float waited = 0f;
                while (true)
                {
                    Vector3 rest = target - t.Root.position;
                    rest.y = 0f;
                    float dist = rest.magnitude;
                    if (dist < 0.001f) break;
                    Vector3 dir = rest / dist;
                    if (waited < 10f && Blocked(t, dir)) { waited += dt; yield return null; continue; }
                    float speed = t.Load != null ? loadedSpeed : emptySpeed;
                    float step = Mathf.Min(dist, speed * dt);
                    t.Root.position += dir * step;
                    Metrics.Drive(t.Load != null, step);
                    yield return null;
                }
            }
            t.Node = path[i];
        }
    }

    bool Blocked(SiteTransporter me, Vector3 dir)
    {
        foreach (var o in rig.Transporters)
        {
            if (o == me) continue;
            Vector3 v = o.Root.position - me.Root.position;
            v.y = 0f;
            float ahead = Vector3.Dot(v, dir);
            float side = Vector3.Cross(dir, v).magnitude;
            if (ahead > 0.5f && ahead < 26f && side < 7f) return true;
        }
        return false;
    }

    // ───────────────────────── 화면용 ─────────────────────────

    public string Clock
    {
        get
        {
            float t = startHour * 3600f + SimTime;
            int day = Mathf.FloorToInt(t / 86400f) + 1;
            float s = t % 86400f;
            return $"{day}일차 {Mathf.FloorToInt(s / 3600f):00}:{Mathf.FloorToInt(s % 3600f / 60f):00}";
        }
    }

    public int Moving
    {
        get { int n = 0; if (rig != null) foreach (var t in rig.Transporters) if (t.Busy) n++; return n; }
    }

    /// <summary>공정 패널에 보일 실시간 상태 줄</summary>
    public List<string> StationStatus(int no)
    {
        var lines = new List<string>();
        if (asmBlock == null) return lines;
        switch (no)
        {
            case 1:
                for (int i = 0; i < asmBlock.Length; i++)
                    lines.Add($"{SiteRoutes.Assembly[i].Name}: " + (asmBlock[i] != null ? $"{asmBlock[i].Id} {asmBlock[i].State}" : "비어 있음 (다음 블록 준비)"));
                lines.Add($"천장 크레인: {crane.State}");
                lines.Add("반출대: " + (transferBlock != null ? $"{transferBlock.Id} {transferBlock.State}" : transferIncoming ? "블록 들어오는 중" : "비어 있음"));
                lines.Add($"조립 시작 누계 {Made}");
                break;
            case 2:
                for (int i = 0; i < cellBlock.Length; i++)
                    lines.Add($"{SiteRoutes.PaintCells[i].Name}: " + (cellBlock[i] != null ? $"{cellBlock[i].Id} {cellBlock[i].State}" : cellReserved[i] ? "블록 들어오는 중" : "비어 있음"));
                lines.Add($"도장 끝 누계 {PaintedCount}");
                break;
            case 3:
                lines.Add($"적치 {YardCount} / {slotBlock.Length}칸 ({YardCount / (float)slotBlock.Length:P0}), " +
                          (Plan != null ? "반출은 계획 시각대로" : $"반출 기준 {shipOutAbove:P0}"));
                lines.Add($"칸 고르기: {RuleNames[(int)Rule]}" + (PlanSlotUsed > 0 ? $" (계획 지정 칸 {PlanSlotUsed})" : ""));
                lines.Add($"반출 누계 {ShippedOut}");
                foreach (var t in rig.Transporters) lines.Add($"트랜스포터 {t.Name}: {t.State}");
                break;
        }
        return lines;
    }
}
