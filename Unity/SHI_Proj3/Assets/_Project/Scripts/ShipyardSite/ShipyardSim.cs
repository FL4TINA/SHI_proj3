using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 가상 조선소 블록 흐름 시뮬레이션 (B 단계). 시간은 "시뮬레이션 초"로 세고, 화면 속도(Speed)를 곱해 흐른다.
///
///   1 조립   대조립 칸 2개에서 블록이 납작한 판부터 제 높이로 자란다 (assemblyTime)
///   2 크레인  다 된 블록을 천장 크레인이 들어 동문 안 반출대에 내려놓는다 (반출대가 비어 있을 때만)
///   3 운반   빈 도장 셀이 있으면 트랜스포터가 반출대 → 셀로 나른다
///   4 도장   셀에서 프라이머색 → 도장색 (paintTime). 표시등: 회색 빔 · 파랑 들어오는 중 · 주황 도장 중 · 초록 끝
///   5 운반   빈 적치장 칸이 있으면 셀 → 칸으로 나른다 (칸 고르기 규칙: 가장 가까운 빈 칸 — C 단계에서 최적화로 바꿀 자리)
///   6 반출   적치장이 shipOutAbove 넘게 차면 가장 오래 둔 블록을 안벽(OUT)으로 내보낸다 (탑재로 나감)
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
    [SerializeField, Range(0f, 1f)] float shipOutAbove = 0.6f;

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

    void Start()
    {
        if (builder == null) builder = GetComponent<ShipyardSiteBuilder>();
        rig = builder.Rig;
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
        foreach (var info in infos)
        {
            if (info.Slot < 0 || info.Slot >= ny || slotBlock[info.Slot] != null) continue;
            var b = SiteBlock.From(info);
            b.YardTime = -(float)rng.NextDouble() * 7200f;
            b.State = $"적치 {SiteRoutes.YardSlots[info.Slot].Name}";
            slotBlock[info.Slot] = b;
            Blocks.Add(b);
            if (int.TryParse(info.Id.Replace("B-", ""), out int n)) nextId = Mathf.Max(nextId, n + 1);
        }
        for (int i = 0; i < nc; i++) SetLamp(i, LampOff);
        StartCoroutine(CraneLoop());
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

    /// <summary>새 블록 (조립 칸에서 프라이머색으로 시작)</summary>
    SiteBlock NewBlock(SiteStand at)
    {
        var b = SiteBlock.Create(rig.Dynamic, $"B-{nextId++:000}", rng, rig.BlockPrimer);
        b.T.SetPositionAndRotation(at.Pos + Vector3.up * SiteRoutes.StandTop, Quaternion.Euler(0f, at.Yaw, 0f));
        b.BornTime = SimTime;
        Blocks.Add(b);
        return b;
    }

    void Update()
    {
        dt = Time.deltaTime * Speed;
        SimTime += dt;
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
                var b = NewBlock(st);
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
                if (cellProgress[i] >= 1f) PaintedCount++;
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
                    OnPicked = () => { transferBlock = null; },
                    OnDropped = () => { cellBlock[cell] = b; cellProgress[cell] = 0f; cellReserved[cell] = false; cellTaken[cell] = false; },
                });
            }
        }

        // 도장 끝난 셀 → 가장 가까운 빈 적치장 칸
        for (int k = 0; k < cellBlock.Length; k++)
        {
            if (cellBlock[k] == null || cellProgress[k] < 1f || cellTaken[k]) continue;
            int slot = NearestFreeSlot(SiteRoutes.PaintCells[k]);
            if (slot < 0) break;
            var b = cellBlock[k];
            int cell = k;
            cellTaken[cell] = true;
            slotReserved[slot] = true;
            pending.Add(new Task
            {
                Block = b, From = SiteRoutes.PaintCells[cell], To = SiteRoutes.YardSlots[slot],
                OnPicked = () => { cellBlock[cell] = null; cellTaken[cell] = false; },
                OnDropped = () =>
                {
                    slotBlock[slot] = b; slotReserved[slot] = false; slotTaken[slot] = false;
                    b.YardTime = SimTime; b.State = $"적치 {SiteRoutes.YardSlots[slot].Name}";
                },
            });
        }

        // 적치장이 차면 가장 오래 둔 블록을 반출 (한 번에 하나씩)
        bool outgoing = false;
        for (int k = 0; k < slotTaken.Length; k++) outgoing |= slotTaken[k];
        if (!outgoing && YardFill >= shipOutAbove)
        {
            int oldest = -1;
            for (int k = 0; k < slotBlock.Length; k++)
                if (slotBlock[k] != null && (oldest < 0 || slotBlock[k].YardTime < slotBlock[oldest].YardTime)) oldest = k;
            if (oldest >= 0)
            {
                var b = slotBlock[oldest];
                int slot = oldest;
                slotTaken[slot] = true;
                b.State = "반출 대기";
                pending.Add(new Task
                {
                    Block = b, From = SiteRoutes.YardSlots[slot], To = null,
                    OnPicked = () => { slotBlock[slot] = null; slotTaken[slot] = false; },
                    OnDropped = () => { ShippedOut++; Blocks.Remove(b); Destroy(b.Go); },
                });
            }
        }
    }

    /// <summary>
    /// 빈 칸 고르기: 출발 셀에서 길 따라 가장 가까운 빈 칸.
    /// TODO(팀 확정): C 단계에서 적치 최적화 엔진(탑재 순서·꺼낼 때 치울 블록 수)으로 바꿀 자리
    /// </summary>
    int NearestFreeSlot(SiteStand from)
    {
        int best = -1;
        float bestD = float.MaxValue;
        for (int k = 0; k < slotBlock.Length; k++)
        {
            if (slotBlock[k] != null || slotReserved[k]) continue;
            var path = SiteRoutes.Graph.Path(from.Node, SiteRoutes.YardSlots[k].Node);
            if (path == null) continue;
            float d = SiteRoutes.Graph.Length(path);
            if (d < bestD) { bestD = d; best = k; }
        }
        return best;
    }

    public float YardFill
    {
        get
        {
            int n = 0;
            for (int k = 0; k < slotBlock.Length; k++) if (slotBlock[k] != null || slotReserved[k]) n++;
            return n / (float)slotBlock.Length;
        }
    }

    public int YardCount
    {
        get { int n = 0; foreach (var b in slotBlock) if (b != null) n++; return n; }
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

    IEnumerator RunTask(SiteTransporter t, Task task)
    {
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
                    t.Root.position += dir * Mathf.Min(dist, speed * dt);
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
        get { int n = 0; foreach (var t in rig.Transporters) if (t.Busy) n++; return n; }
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
                lines.Add($"적치 {YardCount} / {slotBlock.Length}칸 ({YardCount / (float)slotBlock.Length:P0}), 반출 기준 {shipOutAbove:P0}");
                lines.Add($"반출 누계 {ShippedOut}");
                foreach (var t in rig.Transporters) lines.Add($"트랜스포터 {t.Name}: {t.State}");
                break;
        }
        return lines;
    }
}
