// 가상 조선소(ShipyardSim) ↔ 웹 서버(FastAPI) · 웹 페이지(React) 연결.
//  - 장면에 붙일 필요 없음: 실행하면 "ShipyardApi" 오브젝트를 스스로 만들고, ShipyardSim이 있는 장면이면 따라붙는다
//  - 보내는 것: 시뮬레이션 시작 · 블록 자리 놓임 · 반출 · 하루 지표 · 끝
//  - 웹 빌드: 페이지와 같은 주소의 /api 로 보냄. 서버가 없는 페이지(예: GitHub Pages 데모)면 한 번 실패하고 조용히 멈춤
//  - 에디터: 기본은 안 보냄. 메뉴 SHI ▸ Web ▸ 에디터 실행도 서버에 기록 을 켜면 http://localhost:8000 으로 보냄
//  - 웹 페이지가 부르는 함수: WebSetSpeed · WebRestart (React의 sendMessage("ShipyardApi", …))
using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Tetris.Api
{
    public class ShipyardApiBridge : MonoBehaviour
    {
        public const string ObjectName = "ShipyardApi";   // 웹 쪽 UnityPlayer.jsx와 같은 이름
        const float SendEvery = 2f;        // 모았다가 보내는 간격 (실제 초)
        const float MetricEvery = 5f;      // 오늘 지표를 새로 보내는 간격 (실제 초)
        const int MaxBatch = 500, MaxQueue = 20000, MaxTries = 5;

        /// <summary>시뮬레이션 한 번. 규칙을 바꿔 다시 시작하면 새로 하나 생김</summary>
        class Session
        {
            public ShipyardSim Sim;
            public RunCreate Create;       // 시뮬레이션 준비가 끝나면 채움
            public int RunId, Tries;
            public bool Ended, Dead, Failed;
            public readonly List<object> Ops = new();                        // PlacementIn · DepartureIn (일어난 순서)
            public readonly SortedDictionary<int, MetricIn> Metrics = new(); // 아직 안 보낸 날 지표
            public int Day;
            public float BasePenalty, BaseDistance;
            public int BaseRelocated;
            public float NextMetric;
            public string Label = "";
        }

        [Serializable]
        class WebState
        {
            public bool ready;
            public int run_id;
            public string status;      // off · connecting · recording · failed
            public int day;
            public string date;
            public float speed;
            public int experiment;     // 0 ~ 3
            public string label;
            public int in_yard;
            public int shipped;
        }

        TetrisApiClient api;
        ShipyardSim sim;
        Session current;
        readonly Queue<Session> sessions = new();
        float nextFind, nextSend, nextState;
        bool recording;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void ShipyardNotifyWeb(string name, string json);
#else
        static void ShipyardNotifyWeb(string name, string json) { }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            var go = new GameObject(ObjectName);
            DontDestroyOnLoad(go);
            go.AddComponent<TetrisApiClient>();
            go.AddComponent<ShipyardApiBridge>();
        }

        void Awake()
        {
            api = GetComponent<TetrisApiClient>();
            api.logRequests = false;
            recording = ShouldRecord(out string url);
            api.apiBaseUrl = url;
            ShipyardSim.YardPlaced += OnPlaced;
            ShipyardSim.YardReleased += OnReleased;
        }

        void Start() { if (recording) StartCoroutine(Worker()); }

        void OnDestroy()
        {
            ShipyardSim.YardPlaced -= OnPlaced;
            ShipyardSim.YardReleased -= OnReleased;
        }

        static bool ShouldRecord(out string url)
        {
            url = "http://localhost:8000";
#if UNITY_EDITOR
            return UnityEditor.EditorPrefs.GetBool(EditorPrefKey, false);
#elif UNITY_WEBGL
            // 페이지 주소의 앞부분 (https://host:port). 파일로 연 페이지면 보내지 않음
            if (!Uri.TryCreate(Application.absoluteURL, UriKind.Absolute, out var page) || !page.Scheme.StartsWith("http")) return false;
            url = page.GetLeftPart(UriPartial.Authority);
            return true;
#else
            return false;
#endif
        }

#if UNITY_EDITOR
        const string EditorPrefKey = "SHI.Web.RecordInEditor", MenuPath = "SHI/Web/에디터 실행도 서버에 기록";
        [UnityEditor.MenuItem(MenuPath)]
        static void ToggleEditor() => UnityEditor.EditorPrefs.SetBool(EditorPrefKey, !UnityEditor.EditorPrefs.GetBool(EditorPrefKey, false));
        [UnityEditor.MenuItem(MenuPath, true)]
        static bool ToggleEditorCheck()
        {
            UnityEditor.Menu.SetChecked(MenuPath, UnityEditor.EditorPrefs.GetBool(EditorPrefKey, false));
            return true;
        }
#endif

        // ───────────── 시뮬레이션 → 모으기 ─────────────

        static int DayOf(float simSeconds) => Mathf.Max(1, Mathf.FloorToInt(simSeconds / 86400f) + 1);

        static string YardName(string code) => code switch { "W" => "서쪽", "E1" => "동쪽 1", "E2" => "동쪽 2", "T" => "임시", _ => code };

        void Attach(ShipyardSim s)
        {
            if (s == sim && current != null) return;
            EndCurrent();
            sim = s;
            current = new Session { Sim = s, Dead = !recording };
            if (recording) sessions.Enqueue(current);
        }

        void EndCurrent()
        {
            if (current != null) current.Ended = true;
            current = null;
            sim = null;
        }

        void Add(Session s, object op)
        {
            if (s.Dead) return;
            s.Ops.Add(op);
            if (s.Ops.Count > MaxQueue) GiveUp(s, "보낼 것이 너무 많이 쌓임");
        }

        // 처음부터 적치장에 있는 블록은 시뮬레이션 준비(Ready) 전에 놓이므로, 알림이 먼저 와도 여기서 따라붙는다
        void OnPlaced(ShipyardSim s, SiteBlock b, ShipyardSim.YardPlacement p)
        {
            Attach(s);
            Add(current, new PlacementIn
            {
                sim_day = DayOf(s.SimTime), block_id = b.Id, yard = YardName(p.Yard),
                x = p.X, z = p.Z, width = p.SizeX, length = p.SizeZ, rotated = p.Turned,
            });
        }

        void OnReleased(ShipyardSim s, SiteBlock b)
        {
            Attach(s);
            Add(current, new DepartureIn { block_id = b.Id, sim_day = DayOf(s.SimTime) });
        }

        void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (sim == null)
            {
                if (current != null) EndCurrent();   // 다시 시작 등으로 장면이 바뀜
                if (now >= nextFind)
                {
                    nextFind = now + 0.5f;
                    var found = FindFirstObjectByType<ShipyardSim>();
                    if (found != null) Attach(found);
                }
            }
            if (sim != null && sim.Ready && sim.Metrics != null) Track(current, now);
            if (now >= nextState) { nextState = now + 1f; NotifyWeb(); }
        }

        void Track(Session s, float now)
        {
            if (s.Create == null)
            {
                s.Label = sim.RunLabel;
                string name = $"{sim.RunLabel} · {ShipyardSim.StartLabel}부터";
                s.Create = new RunCreate
                {
                    name = name.Length > 100 ? name.Substring(0, 100) : name,
                    placement_mode = sim.AreaMode ? "area" : "grid",
                    rule = sim.Exp == ShipyardSim.Experiment.SlotOurs || sim.Exp == ShipyardSim.Experiment.AreaOurs ? "ours" : "baseline",
                    seed = sim.Seed, sim_days = sim.PlanLastDay, note = Application.isEditor ? "Unity 에디터" : "웹",
                };
            }
            if (s.Dead) return;
            int day = DayOf(sim.SimTime);
            if (s.Day == 0) { s.Day = day; Rebase(s); }
            if (day != s.Day) { Measure(s); s.Day = day; Rebase(s); s.NextMetric = 0f; }   // 하루가 끝남
            if (now >= s.NextMetric) { s.NextMetric = now + MetricEvery; Measure(s); }
            if (sim.EndReason == "deadlock") s.Failed = true;
        }

        float PenaltyNow => sim.Metrics.Penalty(sim.LiveTempSec);
        float DistanceNow => sim.Metrics.LoadedM + sim.Metrics.EmptyM;

        void Rebase(Session s)
        {
            s.BasePenalty = PenaltyNow; s.BaseDistance = DistanceNow; s.BaseRelocated = sim.Metrics.Relocated;
        }

        /// <summary>오늘 지표 (벌점 · 거리 · 다시 옮김은 오늘 늘어난 만큼, 나머지는 지금 값). 같은 날은 서버가 덮어씀</summary>
        void Measure(Session s)
        {
            int temp = 0;
            foreach (var b in sim.Blocks) if (b.TempSince >= 0f) temp++;
            s.Metrics[s.Day] = new MetricIn
            {
                sim_day = s.Day, blocks_in_yard = sim.YardCount, utilization = Mathf.Clamp01(sim.YardFill),
                temp_yard_blocks = temp, paint_wait_blocks = sim.PaintNoSlotNow,
                penalty = Mathf.Max(0f, PenaltyNow - s.BasePenalty), rehandles = sim.Metrics.Relocated - s.BaseRelocated,
                distance_m = Mathf.Max(0f, DistanceNow - s.BaseDistance),
            };
        }

        // ───────────── 모은 것 → 서버 (한 번에 하나씩, 순서대로) ─────────────

        IEnumerator Worker()
        {
            while (true)
            {
                if (sessions.Count == 0) { yield return null; continue; }
                var s = sessions.Peek();
                if (s.Dead || (s.Ended && s.Create == null))   // 포기했거나 준비되기 전에 장면이 바뀜
                {
                    s.Ops.Clear(); s.Metrics.Clear();
                    if (s.Ended) sessions.Dequeue();
                    yield return null;
                    continue;
                }
                if (s.Create == null) { yield return null; continue; }
                if (s.RunId == 0)
                {
                    bool ok = false;
                    yield return api.CreateRun(s.Create, r => { s.RunId = r.id; ok = r.id > 0; });
                    if (!ok) yield return Retry(s, "시뮬레이션을 등록하지 못함"); else s.Tries = 0;
                    continue;
                }
                if (!s.Ended && Time.realtimeSinceStartup < nextSend) { yield return null; continue; }
                nextSend = Time.realtimeSinceStartup + SendEvery;
                if (s.Ops.Count > 0) yield return SendOps(s);
                else if (s.Metrics.Count > 0) yield return SendMetrics(s);
                else if (s.Ended)
                {
                    yield return api.FinishRun(s.RunId, s.Day, null, null, s.Failed ? "failed" : "finished");
                    sessions.Dequeue();
                }
                else yield return null;
            }
        }

        IEnumerator SendOps(Session s)
        {
            // 앞에서부터 같은 종류만 묶음 (놓임과 반출의 순서를 지키려고)
            bool placing = s.Ops[0] is PlacementIn;
            int n = 0;
            while (n < s.Ops.Count && n < MaxBatch && s.Ops[n] is PlacementIn == placing) n++;
            bool ok = false;
            if (placing)
            {
                var items = new PlacementIn[n];
                for (int i = 0; i < n; i++) items[i] = (PlacementIn)s.Ops[i];
                yield return api.PostPlacements(s.RunId, items, _ => ok = true);
            }
            else
            {
                var items = new DepartureIn[n];
                for (int i = 0; i < n; i++) items[i] = (DepartureIn)s.Ops[i];
                yield return api.PostDepartures(s.RunId, items, _ => ok = true);
            }
            if (ok) { s.Ops.RemoveRange(0, n); s.Tries = 0; if (s.Ops.Count > 0) nextSend = 0f; }
            else yield return Retry(s, "배치 결과를 보내지 못함");
        }

        IEnumerator SendMetrics(Session s)
        {
            var items = new List<MetricIn>(s.Metrics.Values).ToArray();
            bool ok = false;
            yield return api.PostMetrics(s.RunId, items, _ => ok = true);
            if (!ok) { yield return Retry(s, "지표를 보내지 못함"); yield break; }
            s.Tries = 0;
            foreach (var m in items)   // 보내는 동안 새로 잰 값은 남겨 둠
                if (s.Metrics.TryGetValue(m.sim_day, out var latest) && ReferenceEquals(latest, m)) s.Metrics.Remove(m.sim_day);
        }

        /// <summary>서버가 거절(4xx)하면 바로 포기, 닿지 못했거나 서버 오류면 2 · 4 · 8 · 16초 쉬고 다시</summary>
        IEnumerator Retry(Session s, string what)
        {
            long code = api.LastStatus;
            s.Tries++;
            bool refused = code >= 400 && code < 500 && code != 408 && code != 429;
            if (refused || s.Tries >= MaxTries) { GiveUp(s, $"{what} (HTTP {code})"); yield break; }
            yield return new WaitForSecondsRealtime(Mathf.Pow(2f, s.Tries));
        }

        static void GiveUp(Session s, string why)
        {
            s.Dead = true; s.Ops.Clear(); s.Metrics.Clear();
            Debug.LogWarning($"[ShipyardApi] 서버 기록을 멈춤: {why}. 시뮬레이션은 계속됩니다");
        }

        // ───────────── 웹 페이지 ↔ Unity ─────────────

        void NotifyWeb()
        {
            bool ready = sim != null && sim.Ready;
            var st = new WebState
            {
                ready = ready, run_id = current != null ? current.RunId : 0,
                status = !recording ? "off" : current == null ? "connecting" : current.Dead ? "failed" : current.RunId > 0 ? "recording" : "connecting",
                label = current != null ? current.Label : "", date = "",
            };
            if (ready)
            {
                st.day = DayOf(sim.SimTime); st.date = sim.DateOfDay(st.day); st.speed = sim.Speed;
                st.experiment = (int)sim.Exp; st.in_yard = sim.YardCount; st.shipped = sim.ShippedOut;
            }
            ShipyardNotifyWeb("ShipyardState", JsonUtility.ToJson(st));
        }

        /// <summary>웹에서 배속 바꾸기 (0 = 멈춤)</summary>
        public void WebSetSpeed(float speed)
        {
            if (sim != null && sim.Ready) { sim.Speed = Mathf.Clamp(speed, 0f, 3600f); nextState = 0f; }
        }

        /// <summary>웹에서 배치 실험(0 ~ 3)을 골라 처음부터 다시</summary>
        public void WebRestart(int experiment)
        {
            if (sim != null && sim.Ready && Enum.IsDefined(typeof(ShipyardSim.Experiment), experiment))
                sim.Restart((ShipyardSim.Experiment)experiment);
        }
    }
}
