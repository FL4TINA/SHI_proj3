using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 가상 조선소 그레이박스를 코드로 짓는다 (ShipyardSiteLayout 기준).
///
/// 굽기(bake): 메뉴 Tools ▸ Shipyard Site ▸ Bake Scene이 편집 모드에서 Build()를 불러 "Built"·"Dynamic" 아래 오브젝트를
/// 장면에 그대로 저장한다 (코드로 만든 메시·머티리얼은 Art/ShipyardSite 에셋으로). 그러면 편집 모드에서도 다 보이고 손으로 고칠 수 있다.
/// 배치 표를 고친 뒤 다시 구우면 손으로 고친 것은 덮어써진다.
/// 구운 장면이면 Play 때 다시 짓지 않는다. 굽지 않은 장면(Built 없음)이면 예전처럼 Awake에서 짓는다.
///
/// 블록 모양은 가상 적치장 데이터 생성기(YardBlockShape, YardMeshes)를 그대로 쓴다.
/// 지붕은 레이어 Roof → ShipyardSiteHud가 오빗 시점에서 숨겨 공장 안이 보이게 한다.
///
/// 움직이는 것(조립 공장마다 천장 크레인 1대, 트랜스포터 3대, 도장 셀 표시등)은 "Dynamic" 아래에 따로 만들어 Rig에 담는다.
/// "Built"(움직이지 않는 것)만 정적 배칭으로 묶는다 — 묶인 물체는 움직일 수 없으므로.
/// 받침대 위치는 SiteRoutes가 정하고, 블록은 ShipyardSim이 만든다.
/// </summary>
public class ShipyardSiteBuilder : MonoBehaviour
{
    [SerializeField] int seed = 20261211;

    // 공정 장비 모델 (2026-12-13, 삼성중공업 장비 목록 yard_fleet): 메뉴 SHI/Shipyard Fleet/Use SHI Equipment In Site가 채운다. 비어 있으면 회색 상자
    [Header("트랜스포터: shi_tp_400 (차대·데크로 나눈 메시)")]
    [SerializeField] Mesh tpChassisMesh;
    [SerializeField] Mesh tpDeckMesh;
    [SerializeField] Material[] tpMaterials;
    [Tooltip("모델 데크 윗면 높이 m (yard_fleet deck_h)")]
    [SerializeField] float tpDeckHeight = 1.8f;
    [Header("받침대: shi_support_set에서 잘라 낸 서포트 기둥 하나 (반목 포함)")]
    [SerializeField] Mesh supportMesh;
    [SerializeField] Material[] supportMaterials;
    [Header("지게차: 강재 = shi_forklift_42 (대형 42톤급), 부재·패널 = shi_forklift_25")]
    [SerializeField] GameObject forkliftSteelModel;
    [SerializeField] GameObject forkliftPartsModel;

    Transform root, dyn;
    System.Random rng;

    /// <summary>시뮬레이션이 움직일 것들. 직렬화되어 구운 장면에 참조로 저장된다</summary>
    [System.Serializable]
    public class SiteRig
    {
        public List<BridgeCrane> Cranes = new();   // SiteRoutes.Shops 순서
        public List<SiteTransporter> Transporters = new();
        public List<SiteForklift> Forklifts = new();
        public Renderer[] CellLamps = new Renderer[0];
        public Transform Dynamic;
        public Material BlockPrimer, BlockPainted;   // 새 블록은 프라이머, 처음부터 적치장에 있던 블록은 도장색 (색 변화는 MaterialPropertyBlock)
        public List<PinJig> Jigs = new();            // 곡블록 조립 칸의 핀 지그 (SiteRoutes.Assembly 번호)
        public Material[] SupportMats;               // 적치장 받침 재질: 콘크리트 · 나무 · 노랑 · 강재 (SiteSupports.M*)
    }
    [SerializeField] SiteRig rig;
    public SiteRig Rig => rig;

    /// <summary>장면에 구운 오브젝트가 있는지</summary>
    public bool IsBaked => transform.Find("Built") != null && rig != null && rig.Dynamic != null;
    int roofLayer;
    readonly Dictionary<string, Material> mats = new();

    // 색 (CLAUDE.md 팔레트: 안전 노랑 #FFC400, 잉크 #2B2521)
    static readonly Color Ground = new(0.56f, 0.56f, 0.54f), Asphalt = new(0.2f, 0.21f, 0.22f), Line = new(0.92f, 0.92f, 0.88f),
        Yellow = new(1f, 0.77f, 0f), WallC = new(0.66f, 0.72f, 0.79f), RoofC = new(0.36f, 0.52f, 0.42f), Steel = new(0.42f, 0.43f, 0.45f),
        Plate = new(0.3f, 0.28f, 0.27f), Primer = new(0.62f, 0.32f, 0.22f), Painted = new(0.5f, 0.58f, 0.55f), Hull = new(0.55f, 0.2f, 0.17f),
        Sea = new(0.12f, 0.28f, 0.38f), Concrete = new(0.66f, 0.65f, 0.62f), Pipe = new(0.85f, 0.85f, 0.82f), Ink = new(0.17f, 0.15f, 0.13f),
        ZoneLine = new(0.95f, 0.85f, 0.35f), Flow = new(1f, 0.45f, 0.1f), Outside = new(0.36f, 0.42f, 0.32f),
        Timber = new(0.55f, 0.38f, 0.22f), JigSteel = new(0.32f, 0.34f, 0.37f);

    void Awake()
    {
        if (!IsBaked) Build();
    }

    [ContextMenu("Build preview")]
    void BuildPreview() { Build(); SetFlags(root, HideFlags.DontSave); SetFlags(dyn, HideFlags.DontSave); }

    [ContextMenu("Clear preview")]
    void Clear()
    {
        foreach (var name in new[] { "Built", "Dynamic" })
        {
            var old = transform.Find(name);
            if (old != null) DestroyImmediate(old.gameObject);
        }
    }

    static void SetFlags(Transform t, HideFlags f)
    {
        t.gameObject.hideFlags = f;
        foreach (Transform c in t) SetFlags(c, f);
    }

    public void Build()
    {
        Clear();
        root = new GameObject("Built").transform;
        root.SetParent(transform, false);
        dyn = new GameObject("Dynamic").transform;
        dyn.SetParent(transform, false);
        rig = new SiteRig { Dynamic = dyn, BlockPrimer = Mat(Primer), BlockPainted = Mat(Painted),
            SupportMats = new[] { Mat(Concrete), Mat(Timber), Mat(Yellow), Mat(JigSteel) }, CellLamps = new Renderer[SiteRoutes.PaintCells.Count] };
        rng = new System.Random(seed);
        roofLayer = LayerMask.NameToLayer(RoofLayerName);
        if (roofLayer < 0) roofLayer = 0;

        BuildGround();
        BuildRoads();
        foreach (var s in ShipyardSiteLayout.Stations)
        {
            var g = new GameObject($"{s.No:00}_{s.Name}").transform;
            g.SetParent(root, false);
            if (s.Kind == SiteKind.Building) BuildShed(s, g);
            switch (s.Role)
            {
                case SiteRole.Assembly: AssemblyShop(s, g); break;
                case SiteRole.Paint: PaintShop(s, g); break;
                case SiteRole.Yard: BlockYard(s, g); break;
                case SiteRole.Dock: Dock(s, g); break;
            }
        }
        BuildExtras();
        BuildFlow();
        for (int i = 0; i < SiteRoutes.Parking.Length; i++)
        {
            var t = Transporter(dyn, SiteRoutes.Graph.World(SiteRoutes.Parking[i]), 0f);   // 도로(북쪽)를 바라봄. 대기 자리 간격 24 m (차 길이 22 m)
            float cap = ShipyardSiteLayout.TransporterCapacityT[i];
            t.CapacityT = cap;
            t.Name = $"T{i + 1} {cap:0}t";
            // 등급 표시판 (앞 · 뒤): 150 t 초록, 300 t 파랑, 400 t 빨강
            var cc = cap <= 150f ? new Color(0.2f, 0.7f, 0.3f) : cap <= 300f ? new Color(0.25f, 0.5f, 0.9f) : new Color(0.85f, 0.2f, 0.2f);
            foreach (float zz in new[] { 11.3f, -11.3f })
                Box(t.Root, "ClassPlate", new Vector3(0f, 1.4f, zz), new Vector3(5f, 1.2f, 0.2f), cc, local: true, collider: false, shadows: false);
            t.Home = SiteRoutes.Parking[i];
            Rig.Transporters.Add(t);
        }
        MakeForklifts(dyn);
        if (Application.isPlaying) StaticBatchingUtility.Combine(root.gameObject);
    }

    // ───────────────────────── 지게차 ─────────────────────────

    void MakeForklifts(Transform g)
    {
        if (forkliftSteelModel != null)
            rig.Forklifts.Add(Forklift(g, "F1", forkliftSteelModel, SiteForkRoutes.SteelHome, 180f, SiteForkRoutes.SteelReach, SiteForkRoutes.SteelForkY));
        if (forkliftPartsModel != null)
            rig.Forklifts.Add(Forklift(g, "F2", forkliftPartsModel, SiteForkRoutes.PartsHome, -90f, SiteForkRoutes.PartsReach, SiteForkRoutes.PartsForkY));
    }

    static SiteForklift Forklift(Transform g, string name, GameObject model, Vector2 at, float yaw, float reach, float forkY)
    {
        var t = new GameObject($"Forklift {name}").transform;
        t.SetParent(g, false);
        t.SetPositionAndRotation(new Vector3(at.x, 0f, at.y), Quaternion.Euler(0f, yaw, 0f));
#if UNITY_EDITOR
        var m = Application.isPlaying ? Instantiate(model, t) : (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(model, t);
#else
        var m = Instantiate(model, t);
#endif
        m.name = model.name;
        m.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 90f, 0f));   // 모델의 −x(포크) → 앞 +z
        return new SiteForklift { Name = name, Root = t, Reach = reach, ForkY = forkY };
    }

    public const string RoofLayerName = "Roof";
    const float LowWall = 6f;   // 오빗에서도 보이는 벽 높이 m

    // ───────────────────────── 땅·바다·도로 ─────────────────────────

    void BuildGround()
    {
        var g = Group("Ground");
        Rect site = ShipyardSiteLayout.Site, basin = ShipyardSiteLayout.DockBasin;
        float gd = -ShipyardSiteLayout.GroundDepth;
        // 땅: 도크 자리를 비우고 네 조각
        Slab(g, "Land", Rect.MinMaxRect(site.xMin, site.yMin, site.xMax, basin.yMin), gd, 0f, Ground);
        Slab(g, "Land", Rect.MinMaxRect(site.xMin, basin.yMax, site.xMax, site.yMax), gd, 0f, Ground);
        Slab(g, "Land", Rect.MinMaxRect(site.xMin, basin.yMin, basin.xMin, basin.yMax), gd, 0f, Ground);
        Slab(g, "Land", Rect.MinMaxRect(basin.xMax, basin.yMin, site.xMax, basin.yMax), gd, 0f, Ground);
        // 조선소 밖 땅 (울타리 너머, 조금 낮고 어두운 색): 멀리서 볼 때 땅 끝에 빈 하늘이 보이지 않게
        // (조선소 땅 밑으로는 깔지 않음: 도크 구덩이를 메우지 않게)
        float qz = ShipyardSiteLayout.QuayZ;
        Slab(g, "Outside", Rect.MinMaxRect(-1500f, -1500f, 1500f, site.yMin), gd, -0.1f, Outside, collider: false);
        Slab(g, "Outside", Rect.MinMaxRect(-1500f, site.yMin, site.xMin, qz), gd, -0.1f, Outside, collider: false);
        Slab(g, "Outside", Rect.MinMaxRect(site.xMax, site.yMin, 1500f, qz), gd, -0.1f, Outside, collider: false);
        Fence(g, site);
        // 바다: 안벽 너머 넓게
        var sea = Box(g, "Sea", new Vector3(0f, ShipyardSiteLayout.SeaY - 0.5f, ShipyardSiteLayout.QuayZ + 600f), new Vector3(2400f, 1f, 1200f), Sea);
        sea.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        // 해안 난간: 안벽 자리만 비움 (안벽은 서쪽부터 차례로)
        float railZ = ShipyardSiteLayout.QuayZ - 0.3f, rx = site.xMin;
        foreach (var jt in ShipyardSiteLayout.Jetties)
        {
            Railing(g, new Vector3(rx, 0f, railZ), new Vector3(jt.xMin, 0f, railZ));
            rx = jt.xMax;
        }
        Railing(g, new Vector3(rx, 0f, railZ), new Vector3(site.xMax, 0f, railZ));
        // 안벽(부두): 바다 쪽으로 뻗은 콘크리트 판 + 양옆 난간 + 계선주 (배가 묶이는 쪽 가장자리)
        foreach (var jetty in ShipyardSiteLayout.Jetties)
        {
            Slab(g, "Jetty", jetty, ShipyardSiteLayout.SeaY - 4f, 0f, Concrete);
            Railing(g, new Vector3(jetty.xMin + 0.3f, 0f, jetty.yMin), new Vector3(jetty.xMin + 0.3f, 0f, jetty.yMax));
            Railing(g, new Vector3(jetty.xMax - 0.3f, 0f, jetty.yMin), new Vector3(jetty.xMax - 0.3f, 0f, jetty.yMax));
            bool shipWest = System.Array.Exists(ShipyardSiteLayout.Ships, s => s.x < jetty.xMin && s.x + s.w / 2f > jetty.xMin - 10f);
            float bx = shipWest ? jetty.xMin + 1.5f : jetty.xMax - 1.5f;
            for (float z = jetty.yMin + 15f; z < jetty.yMax; z += 25f)
                Cylinder(g, "Bollard", new Vector3(bx, 0.5f, z), 0.4f, 1f, Vector3.up, Ink);
        }
        // FLNG선 3척 (의장 중, 배경): 길이 방향 = z. 선체 밑은 물속
        foreach (var sh in ShipyardSiteLayout.Ships) Flng(g, new Vector3(sh.x, 0f, sh.y), sh.z, sh.w);
    }

    /// <summary>
    /// FLNG선 (부유식 LNG 생산·저장·하역 설비, 의장 중 안벽에 묶인 모습): 상자형 선체 + 갑판 위 공정 모듈 두 줄과 파이프 랙,
    /// 선수 쪽 터렛(계류)과 플레어 타워, 선미 거주구 + 헬기 갑판, 하역 크레인 2기. 위치 = 수면 위 가운데, 길이는 z 방향(선수 = +z)
    /// </summary>
    void Flng(Transform g, Vector3 at, float L, float B)
    {
        float sea = ShipyardSiteLayout.SeaY, freeboard = 14f, draft = 8f;
        var hull = MeshObject(g, "FlngHull", YardMeshes.Block(new[] { HullOutline(L, B) }, new[] { freeboard + draft }), Hull);
        hull.transform.SetPositionAndRotation(new Vector3(at.x, sea - draft, at.z), Quaternion.Euler(0f, -90f, 0f));   // 윤곽 +x(선수) → +z (바다 쪽)
        float deck = sea + freeboard, stern = at.z - L / 2f, bow = at.z + L / 2f;
        Color module = new(0.78f, 0.79f, 0.77f), moduleDark = new(0.55f, 0.57f, 0.58f), deckC = new(0.42f, 0.45f, 0.44f);
        Box(g, "FlngDeck", new Vector3(at.x, deck + 0.1f, at.z), new Vector3(B * 0.8f, 0.2f, L * 0.82f), deckC, collider: false);

        // 공정 모듈: 선체 가운데 60 %에 두 줄, 높이를 들쭉날쭉하게 (가스 처리·액화 트레인)
        float z0 = stern + L * 0.22f, z1 = bow - L * 0.2f, mw = B * 0.34f;
        int n = Mathf.Max(3, Mathf.RoundToInt((z1 - z0) / 16f));
        float ml = (z1 - z0) / n;
        for (int k = 0; k < n; k++)
            foreach (float side in new[] { -1f, 1f })
            {
                float h = 10f + (float)rng.NextDouble() * 12f;
                float z = z0 + (k + 0.5f) * ml, x = at.x + side * B * 0.22f;
                Box(g, "ProcessModule", new Vector3(x, deck + h / 2f, z), new Vector3(mw, h, ml - 2f), k % 2 == 0 ? module : moduleDark, collider: false);
                Box(g, "ModuleStair", new Vector3(x + side * mw / 2f, deck + h / 2f, z - ml / 2f + 2f), new Vector3(0.6f, h, 1.8f), Yellow, collider: false, shadows: false);
                if (k % 3 == 1)   // 냉각기·열교환기 원통
                    Cylinder(g, "Exchanger", new Vector3(x, deck + h + 2.5f, z), 2f, 5f, Vector3.up, Pipe);
            }
        // 가운데 파이프 랙 (길이 방향)
        Box(g, "PipeRack", new Vector3(at.x, deck + 7f, (z0 + z1) / 2f), new Vector3(3f, 2f, z1 - z0), Steel, collider: false);
        for (float z = z0; z <= z1; z += 12f)
            Box(g, "RackLeg", new Vector3(at.x, deck + 3f, z), new Vector3(3f, 6f, 0.6f), Steel, collider: false, shadows: false);

        // 터렛 (선수 쪽, 이 둘레로 배가 돈다) + 그 위 구조물
        float tz = bow - 22f;
        Cylinder(g, "Turret", new Vector3(at.x, deck + 4f, tz), 6f, 8f, Vector3.up, moduleDark);
        Box(g, "TurretGantry", new Vector3(at.x, deck + 13f, tz), new Vector3(10f, 10f, 10f), Yellow, collider: false);
        // 플레어 타워 (선수 옆, 높이 약 70 m) + 끝 불꽃 받침
        float fx = at.x + B * 0.3f, fz = bow - 40f, fh = 70f;
        Box(g, "FlareTower", new Vector3(fx, deck + fh / 2f, fz), new Vector3(2.4f, fh, 2.4f), Steel, collider: false);
        foreach (float y in new[] { 0.25f, 0.5f, 0.75f })
            Box(g, "FlareBrace", new Vector3(fx, deck + fh * y, fz), new Vector3(5f, 0.5f, 5f), Steel, collider: false, shadows: false);
        Box(g, "FlareTip", new Vector3(fx, deck + fh + 1.5f, fz), new Vector3(3f, 3f, 3f), new Color(1f, 0.45f, 0.1f), collider: false, shadows: false);

        // 선미 거주구 + 헬기 갑판
        float hz = stern + 16f;
        Box(g, "Accommodation", new Vector3(at.x, deck + 11f, hz), new Vector3(B * 0.7f, 22f, 18f), Pipe, collider: false);
        for (float y = 3f; y < 21f; y += 3.5f)
            Box(g, "AccWindows", new Vector3(at.x, deck + y, hz + 9.05f), new Vector3(B * 0.6f, 1f, 0.1f), new Color(0.25f, 0.32f, 0.4f), collider: false, shadows: false);
        Cylinder(g, "Helideck", new Vector3(at.x, deck + 23f, hz - 4f), 11f, 0.6f, Vector3.up, new Color(0.25f, 0.45f, 0.3f));
        Box(g, "HelideckMark", new Vector3(at.x, deck + 23.35f, hz - 4f), new Vector3(6f, 0.05f, 1f), Line, collider: false, shadows: false);

        // 하역 크레인 2기 (양현): 받침 기둥 + 비스듬한 붐
        foreach (float side in new[] { -1f, 1f })
        {
            float cx = at.x + side * (B * 0.42f), cz = at.z + side * L * 0.08f;
            Cylinder(g, "CranePedestal", new Vector3(cx, deck + 6f, cz), 1.5f, 12f, Vector3.up, Yellow);
            var boom = Box(g, "CraneBoom", new Vector3(cx, deck + 20f, cz + 10f), new Vector3(1.2f, 1.2f, 30f), Yellow, collider: false);
            boom.transform.rotation = Quaternion.Euler(-35f, 0f, 0f);
        }
    }

    /// <summary>선체 윤곽 (위에서 본, x = 길이 방향, 선미 둥글고 선수 뾰족, 좌우 대칭)</summary>
    static Vector2[] HullOutline(float L, float B)
    {
        var hull = new List<Vector2>();
        for (int i = 0; i <= 8; i++)
        {
            float t = i / 8f;
            hull.Add(new Vector2(-L / 2 + 6f * Mathf.Sin(t * Mathf.PI / 2), -B / 2 * (0.75f + 0.25f * t)));
        }
        hull.Add(new Vector2(L / 2 - 30f, -B / 2));
        for (int i = 1; i <= 8; i++)
        {
            float t = i / 8f;
            hull.Add(new Vector2(L / 2 - 30f + 30f * t, -B / 2 * (1f - t * t)));
        }
        int n = hull.Count;
        for (int i = n - 2; i >= 0; i--) hull.Add(new Vector2(hull[i].x, -hull[i].y));
        return hull.ToArray();
    }

    void BuildRoads()
    {
        var g = Group("Roads");
        foreach (var a in ShipyardSiteLayout.Aprons) Slab(g, "DoorApron", a, 0f, ShipyardSiteLayout.RoadY, Concrete, collider: false);   // 문 앞마당 (도로 표시 없음)
        foreach (var road in ShipyardSiteLayout.Roads)
        {
            Rect r = road.Rect;
            Slab(g, "Road", r, 0f, ShipyardSiteLayout.RoadY, Asphalt, collider: false);
            float len = road.To - road.From;
            // 도크 양옆 길: 차선 구분선(점선 두 줄, 3차로) + 양끝 실선. 다른 길: 가운데 점선 하나
            bool lanes = ShipyardSiteLayout.HasLaneMarks(road);
            var offsets = lanes ? new[] { -road.Width / 6f, road.Width / 6f } : new[] { 0f };
            foreach (float off in offsets)
                for (float t = 4f; t < len - 4f; t += lanes ? 8f : 12f)
                {
                    float along = road.From + t + (lanes ? 2f : 3f), dash = lanes ? 4f : 6f;
                    Vector3 p = road.AlongX ? new Vector3(along, 0f, road.At + off) : new Vector3(road.At + off, 0f, along);
                    Vector3 size = road.AlongX ? new Vector3(dash, 0.02f, 0.3f) : new Vector3(0.3f, 0.02f, dash);
                    Box(g, "Dash", p + Vector3.up * ShipyardSiteLayout.MarkY, size, Line, collider: false, shadows: false);
                }
            if (lanes)
                foreach (float off in new[] { -road.Width / 2f + 0.5f, road.Width / 2f - 0.5f })
                {
                    Vector3 p = road.AlongX ? new Vector3((road.From + road.To) / 2f, 0f, road.At + off) : new Vector3(road.At + off, 0f, (road.From + road.To) / 2f);
                    Vector3 size = road.AlongX ? new Vector3(len, 0.02f, 0.25f) : new Vector3(0.25f, 0.02f, len);
                    Box(g, "EdgeLine", p + Vector3.up * ShipyardSiteLayout.MarkY, size, Line, collider: false, shadows: false);
                }
        }
    }

    /// <summary>공정이 아닌 건물(큰 건물·식당·본관), 자전거 주차장, 검문소</summary>
    void BuildExtras()
    {
        var g = Group("Facilities");
        foreach (var f in ShipyardSiteLayout.Facilities)
        {
            var a = f.Area;
            Box(g, f.Name, new Vector3(a.center.x, f.Height / 2f, a.center.y), new Vector3(a.width, f.Height, a.height), f.Color, shadows: true);
            var roof = Box(g, "Roof", new Vector3(a.center.x, f.Height + 0.3f, a.center.y), new Vector3(a.width + 1f, 0.6f, a.height + 1f), new Color(0.4f, 0.42f, 0.44f), collider: false);
            // 창 띠 (층마다)
            for (float y = 3f; y < f.Height - 1f; y += 4f)
                Box(g, "Windows", new Vector3(a.center.x, y, a.yMin - 0.05f), new Vector3(a.width - 4f, 1.4f, 0.1f), new Color(0.25f, 0.32f, 0.4f), collider: false, shadows: false);
        }
        // 자전거·오토바이 주차장 (2026-12-14): 아스팔트 바닥 + 흰 주차 칸 선, 긴 방향 두 줄 (한쪽 자전거, 한쪽 오토바이) 가운데 통로.
        // 지붕은 줄마다 회색 캐노피 (하늘색이면 위에서 물처럼 보여서 바꿈). 이름표는 HUD(ShipyardSiteHud)가 띄운다
        var rnd = new System.Random(77);
        Color[] motoC = { new(0.7f, 0.12f, 0.1f), new(0.1f, 0.2f, 0.45f), new(0.12f, 0.12f, 0.13f), new(0.85f, 0.85f, 0.82f), new(0.25f, 0.4f, 0.25f) };
        foreach (var b in ShipyardSiteLayout.BikeParking)
        {
            Slab(g, "BikePad", b, 0f, 0.04f, new Color(0.3f, 0.31f, 0.32f), collider: false);
            bool alongX = b.width >= b.height;
            float len = alongX ? b.width : b.height, w = alongX ? b.height : b.width;
            // 긴 방향 좌표 t, 가로 방향 좌표 u(0 = 한쪽 끝) → 월드
            Vector3 P(float t, float y, float u) => alongX ? new Vector3(b.xMin + t, y, b.yMin + u) : new Vector3(b.xMin + u, y, b.yMin + t);
            Vector3 S(float sl, float sy, float su) => alongX ? new Vector3(sl, sy, su) : new Vector3(su, sy, sl);
            float rowD = Mathf.Min(5.5f, w * 0.35f);   // 한 줄 깊이
            for (int side = 0; side < 2; side++)
            {
                bool moto = side == 1;
                float u0 = side == 0 ? 0.5f : w - 0.5f - rowD, uc = u0 + rowD / 2f;
                float pitch = moto ? 1.6f : 0.9f;
                // 캐노피 + 기둥
                Box(g, "BikeRoof", P(len / 2f, 2.7f, uc), S(len - 1f, 0.12f, rowD + 1f), new Color(0.58f, 0.6f, 0.6f), collider: false);
                for (float t = 1.5f; t < len - 1f; t += 8f)
                    Box(g, "BikePost", P(t, 1.35f, side == 0 ? u0 + rowD : u0), S(0.15f, 2.7f, 0.15f), Steel);
                // 칸 선 (오토바이만, 자전거는 거치대 줄)
                if (moto)
                    for (float t = 1f; t <= len - 1f; t += pitch)
                        Box(g, "BayLine", P(t, 0.05f, uc), S(0.1f, 0.02f, rowD), new Color(0.9f, 0.9f, 0.88f), collider: false, shadows: false);
                else
                    Box(g, "BikeRack", P(len / 2f, 0.45f, u0 + rowD * 0.7f), S(len - 2f, 0.06f, 0.06f), Steel, collider: false, shadows: false);
                // 세워 둔 것: 빈 칸도 섞어서
                for (float t = 1f + pitch / 2f; t < len - 1f; t += pitch)
                {
                    if (rnd.NextDouble() < 0.3) continue;
                    if (moto)
                    {
                        var c = motoC[rnd.Next(motoC.Length)];
                        Box(g, "Motorcycle", P(t, 0.55f, uc), S(0.55f, 0.7f, 1.9f), c, collider: false, shadows: false);
                        Box(g, "MotoSeat", P(t, 0.98f, uc + (side == 0 ? -0.2f : 0.2f)), S(0.4f, 0.16f, 0.8f), Ink, collider: false, shadows: false);
                    }
                    else
                        Box(g, "Bike", P(t, 0.5f, uc), S(0.08f, 1f, 1.75f), Ink, collider: false, shadows: false);
                }
            }
            // 바닥 글자 대신 통로 가운데 흰 점선 (위에서 주차장으로 읽히게)
            for (float t = 2f; t < len - 2f; t += 6f)
                Box(g, "BikeAisleMark", P(t + 1.5f, 0.05f, w / 2f), S(3f, 0.02f, 0.15f), new Color(0.9f, 0.9f, 0.88f), collider: false, shadows: false);
        }
        // 검문소 (정문): 초소 + 차단기
        var gp = ShipyardSiteLayout.GatePos;
        Box(g, "GateBooth", gp + new Vector3(0f, 1.6f, 0f), new Vector3(4f, 3.2f, 4f), new Color(0.85f, 0.85f, 0.82f));
        Box(g, "GateRoof", gp + new Vector3(0f, 3.4f, 0f), new Vector3(5f, 0.3f, 5f), Ink, collider: false);
        Box(g, "GateBar", new Vector3(ShipyardSiteLayout.EastX, 1.1f, gp.z + 2f), new Vector3(14f, 0.15f, 0.15f), Yellow, collider: false);
    }

    // ───────────────────────── 공장 건물 ─────────────────────────

    /// <summary>벽 4면(문 자리는 비우고 위에 인방) + 지붕(레이어 Roof) + 바닥 + 천장 크레인</summary>
    void BuildShed(SiteStation s, Transform g)
    {
        Rect a = s.Area;
        float h = s.Height, t = 0.6f;
        Slab(g, "Floor", a, 0f, 0.03f, Concrete, collider: false);
        Wall(g, s, 'S', a.xMin, a.xMax, a.yMin, h, t);
        Wall(g, s, 'N', a.xMin, a.xMax, a.yMax, h, t);
        Wall(g, s, 'W', a.yMin, a.yMax, a.xMin, h, t);
        Wall(g, s, 'E', a.yMin, a.yMax, a.xMax, h, t);

        // 지붕: 가운데가 높은 박공 대신 평지붕 + 채광 띠(색만 다름). 그림자는 안 드리워 안이 어둡지 않게
        var roof = Box(g, "Roof", new Vector3(a.center.x, h + 0.4f, a.center.y), new Vector3(a.width + 2f, 0.8f, a.height + 2f), RoofC, shadows: false);
        roof.layer = roofLayer;
        for (float z = a.yMin + 10f; z < a.yMax - 5f; z += 20f)
        {
            var sky = Box(g, "Skylight", new Vector3(a.center.x, h + 0.85f, z), new Vector3(a.width - 6f, 0.1f, 3f), new Color(0.75f, 0.85f, 0.92f), collider: false, shadows: false);
            sky.layer = roofLayer;
        }
        // 외벽 띠 (회사 공장 느낌의 짙은 띠)
        var band = Box(g, "Band", new Vector3(a.center.x, h - 1.2f, a.yMin - t / 2 - 0.05f), new Vector3(a.width, 1.6f, 0.1f), RoofC, collider: false);
        band.layer = roofLayer;

        if (s.Role == SiteRole.Assembly) OverheadCranes(g, s, s.Fabrication ? 3 : 2);
    }

    /// <summary>
    /// 벽 한 면. W·E 벽은 z 방향으로 from ~ to, S·N 벽은 x 방향. at = 벽이 놓인 좌표.
    /// 문은 벽을 따라 [c − w/2, c + w/2] 구간을 바닥부터 문 높이까지 비우고, 위는 인방(가로 벽)으로 채운다
    /// </summary>
    void Wall(Transform g, SiteStation s, char side, float from, float to, float at, float h, float t)
    {
        var doors = new List<SiteDoor>();
        foreach (var d in s.Doors) if (d.Side == side) doors.Add(d);
        doors.Sort((p, q) => p.Center.CompareTo(q.Center));

        float cur = from;
        foreach (var d in doors)
        {
            float d0 = d.Center - d.Width / 2, d1 = d.Center + d.Width / 2;
            WallPiece(g, side, cur, d0, at, 0f, h, t);
            WallPiece(g, side, d0, d1, at, d.Height, h, t);   // 인방
            DoorFrame(g, side, d0, d1, at, d.Height);
            cur = d1;
        }
        WallPiece(g, side, cur, to, at, 0f, h, t);
    }

    void WallPiece(Transform g, char side, float a0, float a1, float at, float y0, float y1, float t)
    {
        if (a1 - a0 < 0.05f || y1 - y0 < 0.05f) return;
        // 벽은 아래 6 m만 늘 보이고, 그 위는 지붕과 같이 레이어 Roof → 오빗에서 숨겨 공장 안이 보이게
        if (y0 < LowWall && y1 > LowWall)
        {
            WallPiece(g, side, a0, a1, at, y0, LowWall, t);
            WallPiece(g, side, a0, a1, at, LowWall, y1, t);
            return;
        }
        bool alongX = side == 'S' || side == 'N';
        float mid = (a0 + a1) / 2, len = a1 - a0;
        Vector3 c = alongX ? new Vector3(mid, (y0 + y1) / 2, at) : new Vector3(at, (y0 + y1) / 2, mid);
        Vector3 size = alongX ? new Vector3(len, y1 - y0, t) : new Vector3(t, y1 - y0, len);
        // 벽도 그림자를 안 드리운다: 32 m 벽 그림자가 공장 바닥 절반을 덮어 안이 어두워지므로 (지붕과 같은 이유)
        var w = Box(g, "Wall", c, size, WallC, shadows: false);
        if (y0 >= LowWall - 0.01f) w.layer = roofLayer;
    }

    void DoorFrame(Transform g, char side, float d0, float d1, float at, float dh)
    {
        bool alongX = side == 'S' || side == 'N';
        foreach (float p in new[] { d0, d1 })
        {
            Vector3 c = alongX ? new Vector3(p, dh / 2, at) : new Vector3(at, dh / 2, p);
            Box(g, "DoorPost", c, new Vector3(0.9f, dh, 0.9f), Yellow);
        }
    }

    /// <summary>공장 길이 방향(x)으로 레일 두 줄 + 기둥, 그 위를 z 방향 거더(다리)가 가로지른다. 마지막 1대(대조립 베이)만 움직인다</summary>
    void OverheadCranes(Transform g, SiteStation s, int count)
    {
        Rect a = s.Area;
        float railY = s.Height - 6f;
        float z0 = a.yMin + 1.5f, z1 = a.yMax - 1.5f;
        foreach (float z in new[] { z0, z1 })
        {
            Box(g, "CraneRail", new Vector3(a.center.x, railY, z), new Vector3(a.width - 1.2f, 1.2f, 0.8f), Steel, collider: false);
            for (float x = a.xMin + 1.5f; x <= a.xMax - 1.4f; x += 12f)
                Box(g, "Column", new Vector3(x, railY / 2, z), new Vector3(0.9f, railY, 0.9f), Steel);
        }
        for (int i = 0; i < count - 1; i++)
        {
            float x = Mathf.Lerp(a.xMin, s.CraneBay.xMin, (i + 1f) / count);
            Box(g, "CraneGirder", new Vector3(x - 1.4f, railY + 1.4f, a.center.y), new Vector3(1.4f, 2.2f, z1 - z0), Yellow, collider: false);
            Box(g, "CraneGirder", new Vector3(x + 1.4f, railY + 1.4f, a.center.y), new Vector3(1.4f, 2.2f, z1 - z0), Yellow, collider: false);
            float hz = a.center.y + (float)(rng.NextDouble() - 0.5) * a.height * 0.4f;
            Box(g, "Trolley", new Vector3(x, railY + 2.8f, hz), new Vector3(5f, 1.6f, 4f), Yellow, collider: false);
            Box(g, "Rope", new Vector3(x, railY - 3f, hz), new Vector3(0.15f, 8f, 0.15f), Ink, collider: false);
            Box(g, "Hook", new Vector3(x, railY - 7.3f, hz), new Vector3(1.2f, 1.2f, 0.6f), Ink, collider: false);
        }
        Rig.Cranes.Add(MovingCrane(a, s.CraneBay, railY, s.CraneBay.center.x, z0, z1));
    }

    /// <summary>
    /// 움직이는 천장 크레인 (대조립 베이 위): 다리 = 거더 두 줄, 그 위 트롤리, 로프, 훅. 움직이는 범위는 공정의 CraneBay
    /// </summary>
    BridgeCrane MovingCrane(Rect a, Rect bay, float railY, float x, float z0, float z1)
    {
        var bridge = new GameObject("BridgeCrane").transform;
        bridge.SetParent(dyn, false);
        bridge.position = new Vector3(x, railY + 1.4f, a.center.y);
        Box(bridge, "Girder", new Vector3(-1.4f, 0f, 0f), new Vector3(1.4f, 2.2f, z1 - z0), Yellow, collider: false, local: true);
        Box(bridge, "Girder", new Vector3(1.4f, 0f, 0f), new Vector3(1.4f, 2.2f, z1 - z0), Yellow, collider: false, local: true);
        Box(bridge, "EndTruck", new Vector3(0f, -0.6f, (z0 - z1) / 2), new Vector3(5f, 1f, 1.6f), Yellow, collider: false, local: true);
        Box(bridge, "EndTruck", new Vector3(0f, -0.6f, (z1 - z0) / 2), new Vector3(5f, 1f, 1.6f), Yellow, collider: false, local: true);
        var trolley = Box(dyn, "Trolley", new Vector3(x, railY + 2.8f, a.center.y), new Vector3(5f, 1.6f, 4f), Yellow, collider: false).transform;
        var rope = Box(dyn, "Rope", Vector3.zero, new Vector3(0.15f, 1f, 0.15f), Ink, collider: false, shadows: false).transform;
        var hook = Box(dyn, "Hook", Vector3.zero, new Vector3(2.4f, 1.2f, 1.2f), Ink, collider: false).transform;
        var c = new BridgeCrane
        {
            Bridge = bridge, Trolley = trolley, Rope = rope, Hook = hook, TrolleyY = railY + 2f,
            XMin = bay.xMin, XMax = bay.xMax, ZMin = Mathf.Max(z0 + 4f, bay.yMin), ZMax = Mathf.Min(z1 - 4f, bay.yMax),
        };
        c.Set(x, a.center.y, railY - 8f);
        return c;
    }

    /// <summary>받침대 두 줄: 차 가운데에서 옆으로 ±SupportOffset, 윗면 StandTop. 트랜스포터는 그 사이로 들어간다</summary>
    void Supports(Transform g, SiteStand s)
    {
        Quaternion q = Quaternion.Euler(0f, s.Yaw, 0f);
        foreach (float side in new[] { -1f, 1f })
        {
            if (supportMesh != null) { SupportPosts(g, s.Pos + q * new Vector3(side * SiteRoutes.SupportOffset, 0f, 0f), q); continue; }
            var b = Box(g, "Support", s.Pos + q * new Vector3(side * SiteRoutes.SupportOffset, SiteRoutes.StandTop / 2, 0f),
                new Vector3(1f, SiteRoutes.StandTop, 6f), Ink);
            b.transform.rotation = q;
        }
    }

    /// <summary>받침대 한 줄 = 서포트 기둥 2개 (줄 방향 ±2 m). 윗면(반목 위)이 StandTop이 되게 높이만 맞춘다</summary>
    void SupportPosts(Transform g, Vector3 groundCenter, Quaternion q)
    {
        float top = supportMesh.bounds.max.y;
        foreach (float dz in new[] { -2f, 2f })
        {
            var p = ModelPart(g, "Support", supportMesh, supportMaterials);
            p.transform.SetPositionAndRotation(groundCenter + q * new Vector3(0f, 0f, dz), q);
            p.transform.localScale = new Vector3(1f, SiteRoutes.StandTop / top, 1f);
            AddBoxCollider(p);
        }
    }

    /// <summary>트랜스포터 모델: 차대(바퀴·서스펜션)는 Root에 고정, 데크(상판·운전실)는 Deck에 붙어 오르내린다. 모델 길이 방향(x)을 차 진행 방향(z)으로 돌림</summary>
    void TransporterModel(Transform root, Transform deck)
    {
        var ch = ModelPart(root, "Chassis", tpChassisMesh, tpMaterials);
        ch.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
        var dk = ModelPart(deck, "DeckModel", tpDeckMesh, tpMaterials);
        dk.transform.SetLocalPositionAndRotation(new Vector3(0f, SiteRoutes.DeckLow - tpDeckHeight, 0f), Quaternion.Euler(0f, 90f, 0f));
    }

    static GameObject ModelPart(Transform parent, string name, Mesh mesh, Material[] materials)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = materials;
        return go;
    }

#if UNITY_EDITOR
    /// <summary>
    /// 구운 장면에서 장비만 모델로 바꾼다 (전체 다시 굽기 없이): 트랜스포터 3대의 회색 상자 → 차대·데크 모델,
    /// 받침대 회색 상자(이름 Support, 1 × 1.6 × 6 m) → 서포트 기둥 2개. 바꾼 수 (트랜스포터, 받침대 줄)
    /// </summary>
    public (int transporters, int supportRows) ApplyEquipmentModels()
    {
        int nt = 0, ns = 0;
        if (tpChassisMesh != null)
            foreach (var t in rig.Transporters)
            {
                for (int i = t.Root.childCount - 1; i >= 0; i--) if (t.Root.GetChild(i) != t.Deck) DestroyImmediate(t.Root.GetChild(i).gameObject);
                for (int i = t.Deck.childCount - 1; i >= 0; i--) DestroyImmediate(t.Deck.GetChild(i).gameObject);
                TransporterModel(t.Root, t.Deck);
                nt++;
            }
        var built = transform.Find("Built");
        if (supportMesh != null && built != null)
        {
            var olds = new List<Transform>();
            foreach (var x in built.GetComponentsInChildren<MeshFilter>(true))
                if (x.name == "Support" && x.sharedMesh != null && x.sharedMesh.name == "Cube") olds.Add(x.transform);
            foreach (var o in olds)
            {
                var ground = new Vector3(o.position.x, 0f, o.position.z);
                SupportPosts(o.parent, ground, o.rotation);
                DestroyImmediate(o.gameObject);
                ns++;
            }
        }
        return (nt, ns);
    }

    /// <summary>구운 장면의 지게차를 지우고 다시 만든다. 만든 대수</summary>
    public int ApplyForklifts()
    {
        rig.Forklifts ??= new List<SiteForklift>();
        foreach (var f in rig.Forklifts) if (f.Root != null) DestroyImmediate(f.Root.gameObject);
        rig.Forklifts.Clear();
        MakeForklifts(rig.Dynamic);
        return rig.Forklifts.Count;
    }
#endif

    // ───────────────────────── 1 블록 생산 ─────────────────────────

    /// <summary>
    /// 생산 공장 하나 안에 베이 3개 (서 → 동): 절단·가공 / 소·중조립 / 대조립. 베이 경계는 바닥 노란 선.
    /// 가운데(z 55 ~ 69)는 흐름선이 지나가는 통로라 비워 두고, 설비는 남쪽·북쪽 절반에 둔다.
    /// 공장 서쪽 바깥에는 강재 야적(강판 더미 + 갠트리 크레인)
    /// </summary>
    void AssemblyShop(SiteStation s, Transform g)
    {
        Rect a = s.Area;
        float aisle = s.TransferZ;
        var lines = new List<float>();
        if (s.Fabrication)
        {
            SteelStock(g, s.SteelBay, aisle);
            CuttingBay(g, s.CutBay);
            SubAssemblyBay(g, s.SubBay, SiteForkRoutes.PanelZ);
            lines.Add(s.CutBay.xMin - 1f); lines.Add(s.SubBay.xMin); lines.Add(s.CraneBay.xMin - 1f);
        }
        else if (s.SubBay.width > 0f)
        {
            SubAssemblyBay(g, s.SubBay, aisle - 18f);
            lines.Add(s.CraneBay.xMin - 1f);
        }
        foreach (float x in lines)
            Box(g, "BayLine", new Vector3(x, ShipyardSiteLayout.MarkY, a.center.y), new Vector3(0.4f, 0.02f, a.height - 2f), Yellow, collider: false, shadows: false);
        BlockAssemblyBay(g, s);
    }

    /// <summary>강재 야적: 12 × 3 m 강판을 0.3 ~ 1.6 m 높이로 쌓은 더미 3열 + 자석 갠트리 크레인</summary>
    void SteelStock(Transform g, Rect a, float aisle)
    {
        Slab(g, "SteelPad", a, 0f, 0.03f, Concrete, collider: false);
        foreach (bool north in new[] { false, true })
            for (int k = 0; ; k++)
            {
                float z = SiteForkRoutes.SteelRowZ(k, north);   // 통로 ± (13 + 7k)
                if (z < a.yMin + 2f || z > a.yMax - 2f) break;
                foreach (float x in SiteForkRoutes.SteelPileX)
                {
                    float hh = 0.3f + (float)rng.NextDouble() * 1.3f;
                    Box(g, "PlateStack", new Vector3(x, hh / 2, z), new Vector3(12f, hh, 3f), Plate);
                }
            }
        float gz = aisle - 22f;
        Gantry(g, a.xMin - 1f, a.xMax + 1f, gz, 16f, 6f, a.center.y, a.height);
        Box(g, "Magnet", new Vector3(a.center.x - 6f, 9f, gz), new Vector3(4f, 0.6f, 1.6f), Ink, collider: false);
        Box(g, "Rope", new Vector3(a.center.x - 6f, 12.5f, gz), new Vector3(0.12f, 6.4f, 0.12f), Ink, collider: false);
    }

    /// <summary>문형 크레인: 양쪽 다리 + 위 거더. x0 ~ x1에 걸치고 z에 선다, 레일은 z 방향</summary>
    void Gantry(Transform g, float x0, float x1, float z, float height, float legSpread, float railZ, float railLen)
    {
        foreach (float x in new[] { x0, x1 })
        {
            Box(g, "GantryLeg", new Vector3(x, height / 2, z - legSpread / 2), new Vector3(1.2f, height, 1.2f), Yellow);
            Box(g, "GantryLeg", new Vector3(x, height / 2, z + legSpread / 2), new Vector3(1.2f, height, 1.2f), Yellow);
            Box(g, "GantrySill", new Vector3(x, 0.6f, z), new Vector3(1.6f, 1.2f, legSpread + 3f), Yellow);
            if (railLen > 0f) Box(g, "GantryRail", new Vector3(x, 0.05f, railZ), new Vector3(0.4f, 0.1f, railLen), Steel, collider: false);
        }
        Box(g, "GantryGirder", new Vector3((x0 + x1) / 2, height + 1.2f, z), new Vector3(x1 - x0 + 4f, 2.4f, legSpread + 1.2f), Yellow, collider: false);
    }

    /// <summary>절단·가공 베이: 절단 정반 3개(위를 지나는 절단 갠트리) + 잘린 부재 + 롤 벤딩기(곡판)</summary>
    void CuttingBay(Transform g, Rect a)
    {
        foreach (float z in SiteForkRoutes.CutTableZ)
        {
            Box(g, "CuttingTable", new Vector3(a.center.x - 3f, 0.45f, z), new Vector3(26f, 0.9f, 5f), Steel);
            Box(g, "Plate", new Vector3(a.center.x - 5f, 0.95f, z), new Vector3(12f, 0.1f, 3f), Plate, collider: false);
            float gx = a.center.x - 3f + (float)(rng.NextDouble() - 0.5) * 18f;
            Box(g, "TorchGantry", new Vector3(gx, 2.6f, z), new Vector3(1f, 0.6f, 7f), Yellow, collider: false);
            Box(g, "TorchLeg", new Vector3(gx, 1.3f, z - 3.3f), new Vector3(0.6f, 2.6f, 0.6f), Yellow);
            Box(g, "TorchLeg", new Vector3(gx, 1.3f, z + 3.3f), new Vector3(0.6f, 2.6f, 0.6f), Yellow);
            Box(g, "Parts", new Vector3(a.xMax - 6f, 0.4f, z), new Vector3(5f, 0.8f, 3f), Primer);
        }
        float bz = a.yMax - 9f;
        Box(g, "BendingRoll", new Vector3(a.center.x + 8f, 2.5f, bz), new Vector3(6f, 5f, 12f), Ink);
        Cylinder(g, "Roll", new Vector3(a.center.x + 8f, 2.5f, bz), 1.2f, 14f, Vector3.forward, Steel);
        Box(g, "CurvedPlate", new Vector3(a.center.x - 2f, 0.6f, bz), new Vector3(8f, 1.2f, 10f), Plate);
    }

    /// <summary>소·중조립 베이: 남쪽 = 패널 라인(보강재 붙은 판 + 자동 용접 갠트리), 북쪽 = 중조립품(작은 블록)</summary>
    void SubAssemblyBay(Transform g, Rect a, float z)
    {
        for (int i = 0; i < 3; i++)
        {
            float x = a.xMin + 10f + i * 14f;
            Box(g, "Panel", new Vector3(x, 0.35f, z), new Vector3(10f, 0.3f, 10f), Plate);
            for (int k = 0; k < 4; k++)   // 보강재 (론지)
                Box(g, "Stiffener", new Vector3(x, 0.8f, z - 3.75f + k * 2.5f), new Vector3(10f, 0.6f, 0.15f), Plate, collider: false);
        }
        foreach (float x in new[] { a.xMin + 17f, a.xMin + 31f })
        {
            Box(g, "WeldGantry", new Vector3(x, 4.5f, z), new Vector3(1.2f, 1f, 14f), Yellow, collider: false);
            Box(g, "WeldLeg", new Vector3(x, 2.25f, z - 6.5f), new Vector3(0.8f, 4.5f, 0.8f), Yellow);
            Box(g, "WeldLeg", new Vector3(x, 2.25f, z + 6.5f), new Vector3(0.8f, 4.5f, 0.8f), Yellow);
        }
        // 장식용 회색 평·곡블록 2개는 뺐다 (2026-12-13): 블록은 Blender 실사 블록만 쓴다
    }

    /// <summary>대조립 베이: 조립 칸 (받침대) + 바깥쪽 비계 + 동문 안 반출대</summary>
    void BlockAssemblyBay(Transform g, SiteStation s)
    {
        var shop = SiteRoutes.Shops.Find(x => x.Station == s);
        foreach (var st in shop.Assembly)
        {
            if (st.PinJig) PinJigBed(g, st); else Platen(g, st, s.PreErection);
            if (s.PreErection) continue;   // 선행탑재 6면 (v1.2): 줄 사이가 좁아 비계 없음
            float z = st.Pos.z;
            Box(g, "Scaffold", new Vector3(st.Pos.x, 3f, z + (z < s.TransferZ ? -11f : 11f)), new Vector3(16f, 6f, 1.2f), Yellow, collider: false);
        }
        Supports(g, shop.Transfer);
    }

    /// <summary>
    /// 평블록 조립 칸: 평평한 정반 (강판 바닥, 윗면 StandTop). 블록 최대 크기(길이 × 폭) + 1 m씩
    /// </summary>
    void Platen(Transform g, SiteStand st, bool preErection = false)
    {
        var q = Quaternion.Euler(0f, st.Yaw, 0f);
        // 선행탑재 정반 (v1.2): 면 하나 35 × 26 m (블록 2 ~ 4개를 두 줄로 결합)
        float L = preErection ? ShipyardSiteLayout.PeBayLength : BlockCatalog.MaxLength + 2f, B = preErection ? ShipyardSiteLayout.PeBayWidth : BlockCatalog.MaxWidth + 2f, top = SiteRoutes.StandTop;
        var bed = Box(g, "Platen", st.Pos + Vector3.up * (top - 0.15f), new Vector3(B, 0.3f, L), JigSteel);
        bed.transform.rotation = q;
        // 정반 밑 받침 기둥 (폭 3 × 길이 5)
        for (int i = 0; i < 3; i++)
            for (int k = 0; k < 5; k++)
            {
                var p = st.Pos + q * new Vector3((i - 1) * (B / 2f - 1f), (top - 0.3f) / 2f, (k - 2) * (L / 4f - 0.5f));
                Box(g, "PlatenPier", p, new Vector3(0.8f, top - 0.3f, 0.8f), Concrete);
            }
        // 강판 이음 선 (길이 방향 4 m마다)
        for (float z = -L / 2f + 4f; z < L / 2f - 0.5f; z += 4f)
        {
            var line = Box(g, "PlatenSeam", st.Pos + q * new Vector3(0f, top + 0.005f, z), new Vector3(B, 0.01f, 0.08f), Ink, collider: false, shadows: false);
            line.transform.rotation = q;
        }
    }

    /// <summary>
    /// 곡블록 조립 칸: 핀 지그. 핀 몸통(하우징)은 바닥에 고정(구운 메시 하나), 핀 막대는 Dynamic에 두고 시뮬레이션이 블록 밑면 높이에 맞춰 올린다 (PinJig)
    /// 핀 간격 2 m. TODO(팀 확정): 실제 핀 지그 간격은 보통 1 ~ 2 m
    /// </summary>
    void PinJigBed(Transform g, SiteStand st)
    {
        const float step = 2f, baseTop = 0.9f;
        var q = Quaternion.Euler(0f, st.Yaw, 0f);
        float L = BlockCatalog.MaxLength + 2f, B = BlockCatalog.MaxWidth + 2f;
        int nx = Mathf.FloorToInt(B / step), nz = Mathf.FloorToInt(L / step);
        var bed = new SiteSupports.BoxMesh(2);
        bed.Box(new Vector3(0f, 0.05f, 0f), new Vector3(B, 0.1f, L), Quaternion.identity, 1);   // 바닥 강판
        var jig = new PinJig { Cell = SiteRoutes.Assembly.IndexOf(st), BaseTop = baseTop };
        var rods = new List<Transform>();
        var locals = new List<Vector3>();
        for (int i = 0; i < nx; i++)
            for (int k = 0; k < nz; k++)
            {
                var lp = new Vector3((i - (nx - 1) / 2f) * step, 0f, (k - (nz - 1) / 2f) * step);
                bed.Box(lp + Vector3.up * baseTop / 2f, new Vector3(0.5f, baseTop, 0.5f), Quaternion.identity, 0);
                var rod = Box(dyn, "Pin", st.Pos + q * lp + Vector3.up * (baseTop + 0.1f), new Vector3(0.2f, 0.4f, 0.2f), Yellow, collider: false);
                rods.Add(rod.transform);
                locals.Add(lp);
            }
        var bedGo = MeshObject(g, "PinJigBed", bed.ToMesh("PinJigBed"), JigSteel);
        bedGo.GetComponent<MeshRenderer>().sharedMaterials = new[] { Mat(JigSteel), Mat(Concrete) };   // 핀 하우징 강재 · 바닥판
        bedGo.transform.SetPositionAndRotation(st.Pos, q);
        jig.Rods = rods.ToArray();
        jig.Local = locals.ToArray();
        rig.Jigs.Add(jig);
    }

    // ───────────────────────── 2 블록 도장 ─────────────────────────

    void PaintShop(SiteStation s, Transform g)
    {
        Rect a = s.Area;
        int n = SiteRoutes.PaintCells.Count;
        float cw = a.width / n;
        // 셀 칸막이 (동서로 cw m 간격, 남북으로 길게)
        for (int i = 1; i < n; i++)
        {
            float x = a.xMin + i * cw;
            Box(g, "CellWall", new Vector3(x, LowWall / 2, a.center.y), new Vector3(0.4f, LowWall, a.height - 1f), WallC, shadows: false);
            var upper = Box(g, "CellWall", new Vector3(x, (LowWall + s.Height) / 2, a.center.y), new Vector3(0.4f, s.Height - LowWall, a.height - 1f), WallC, shadows: false);
            upper.layer = roofLayer;
        }
        for (int i = 0; i < n; i++)
        {
            var cell = SiteRoutes.PaintCells[i];
            Supports(g, cell);
            // 셀 상태 표시등 (남문 위 안쪽). 색은 ShipyardSim이 바꾼다
            var lamp = Box(dyn, "Lamp", new Vector3(cell.Pos.x + 13f, 8f, a.yMin + 0.8f), new Vector3(4f, 1.6f, 0.4f), new Color(0.4f, 0.4f, 0.4f), collider: false, shadows: false);
            Rig.CellLamps[i] = lamp.GetComponent<Renderer>();
            // 배기 덕트 (지붕 위)
            var duct = Cylinder(g, "Duct", new Vector3(cell.Pos.x + 10f, s.Height + 4f, a.yMax - 8f), 1.6f, 8f, Vector3.up, Steel);
            duct.layer = roofLayer;
        }
    }

    // ───────────────────────── 3 블록 적치장 ─────────────────────────

    void BlockYard(SiteStation s, Transform g)
    {
        Rect a = s.Area;
        Slab(g, "Pad", a, 0f, 0.03f, new Color(0.6f, 0.58f, 0.53f), collider: false);
        // 야적장마다 바깥 테두리 선만. 칸은 SiteRoutes가 정한다 (줄 통로 동서 방향, 양끝 세로 통로에서 들어감, 칸 크기는 BlockCatalog 가장 큰 블록 + 여유). 울타리는 Editor/ShipyardYardFence 메뉴로 침.
        // 칸에는 받침대가 없다: 블록은 바닥에 바로 놓인다 (ShipyardSim)
        Outline(g, new Rect(a.xMin + 1f, a.yMin + 1f, a.width - 2f, a.height - 2f), ZoneLine);
        // 가운데 통로 (2026-12-15 팀 요청): 노란 테두리 + 가운데 점선 = 사람 · 트랜스포터 통로, 블록을 두지 않음
        foreach (var m in SiteRoutes.MidAisles)
        {
            if (!a.Overlaps(m)) continue;
            Outline(g, new Rect(m.xMin + 0.5f, m.yMin + 0.5f, m.width - 1f, m.height - 1f), Yellow);
            bool alongZ = m.height > m.width;
            float len = alongZ ? m.height : m.width;
            for (float t = 6f; t < len - 6f; t += 10f)
            {
                Vector3 p = alongZ ? new Vector3(m.center.x, ShipyardSiteLayout.MarkY, m.yMin + t) : new Vector3(m.xMin + t, ShipyardSiteLayout.MarkY, m.center.y);
                Box(g, "PassageDash", p, alongZ ? new Vector3(0.3f, 0.02f, 4f) : new Vector3(4f, 0.02f, 0.3f), Line, collider: false, shadows: false);
            }
        }
        // 가운데 관측 건물 (동쪽 야적장 1): 콘크리트 몸통 + 유리 관측층 + 지붕
        var bs = s.YardCenterBuilding;
        if (bs.x > 0f)
        {
            Rect r = s.CenterBuildingRect;
            float body = bs.y - 5f;
            Box(g, "ObservationTower", new Vector3(r.center.x, body / 2f, r.center.y), new Vector3(bs.x - 4f, body, bs.z - 4f), Concrete, shadows: true);
            Box(g, "ObservationDeck", new Vector3(r.center.x, body + 2f, r.center.y), new Vector3(bs.x, 4f, bs.z), new Color(0.35f, 0.55f, 0.7f), shadows: true);
            Box(g, "ObservationRoof", new Vector3(r.center.x, body + 4.4f, r.center.y), new Vector3(bs.x + 1f, 0.8f, bs.z + 1f), new Color(0.4f, 0.42f, 0.44f), collider: false);
            Box(g, "TowerDoor", new Vector3(r.center.x, 1.5f, r.yMin + 1.95f), new Vector3(3f, 3f, 0.2f), Ink, collider: false, shadows: false);
        }
    }

    // ───────────────────────── 도크 ─────────────────────────

    /// <summary>건조 도크: 파인 바닥 + 벽 + 바다 쪽 갑문 + 짓는 중인 선체 + 도크를 걸치는 골리앗 크레인 + 둘레 난간</summary>
    void Dock(SiteStation s, Transform g)
    {
        Rect b = ShipyardSiteLayout.DockBasin, apron = ShipyardSiteLayout.DockApron;
        float d = ShipyardSiteLayout.DockDepth;
        // 둘레 바닥(에이프런): 구덩이를 덮지 않게 네 조각
        foreach (var r in new[]
        {
            Rect.MinMaxRect(apron.xMin, apron.yMin, apron.xMax, b.yMin), Rect.MinMaxRect(apron.xMin, b.yMax, apron.xMax, apron.yMax),
            Rect.MinMaxRect(apron.xMin, b.yMin, b.xMin, b.yMax), Rect.MinMaxRect(b.xMax, b.yMin, apron.xMax, b.yMax),
        })
            Slab(g, "Apron", r, 0f, 0.03f, Concrete, collider: false);
        Slab(g, "DockFloor", b, -d - 1f, -d, new Color(0.5f, 0.5f, 0.48f));
        foreach (var (c, size) in new[]
        {
            (new Vector3(b.center.x, -d / 2f, b.yMin + 0.5f), new Vector3(b.width, d, 1f)),
            (new Vector3(b.xMin + 0.5f, -d / 2f, b.center.y), new Vector3(1f, d, b.height)),
            (new Vector3(b.xMax - 0.5f, -d / 2f, b.center.y), new Vector3(1f, d, b.height)),
        })
            Box(g, "DockWall", c, size, Concrete);
        Box(g, "DockGate", new Vector3(b.center.x, -d / 2f + 0.5f, b.yMax - 1.5f), new Vector3(b.width, d + 1f, 3f), new Color(0.3f, 0.35f, 0.4f));
        Railing(g, new Vector3(b.xMin, 0f, b.yMin - 0.3f), new Vector3(b.xMax, 0f, b.yMin - 0.3f));
        Railing(g, new Vector3(b.xMin - 0.3f, 0f, b.yMin), new Vector3(b.xMin - 0.3f, 0f, b.yMax));
        Railing(g, new Vector3(b.xMax + 0.3f, 0f, b.yMin), new Vector3(b.xMax + 0.3f, 0f, b.yMax));
        // 짓는 중인 선체: 반목 위 선저 + 낮은 현측 (블록을 이어 붙이는 중)
        float L = b.height - 50f, B = b.width - 14f, keel = -d + 1.5f;
        // 반목 (keel block): 가운데 용골 줄 + 양옆 빌지 줄, 콘크리트 받침 + 나무 덧판 (2026-12-14)
        for (float z = b.yMin + 30f; z < b.yMax - 20f; z += 6f)
            foreach (float x in new[] { 0f, -B * 0.3f, B * 0.3f })
            {
                Box(g, "KeelBlock", new Vector3(b.center.x + x, -d + 0.55f, z), new Vector3(2.4f, 1.1f, 1.4f), Concrete);
                Box(g, "KeelBlockCap", new Vector3(b.center.x + x, -d + 1.3f, z), new Vector3(2.2f, 0.4f, 1.5f), Timber);
            }
        var hull = MeshObject(g, "HullOnBuild", YardMeshes.Block(new[] { HullOutline(L, B) }, new[] { d - 2f }), Primer);
        hull.transform.SetPositionAndRotation(new Vector3(b.center.x, keel, b.yMin + 25f + L / 2f), Quaternion.Euler(0f, -90f, 0f));
        // 골리앗 크레인: 도크를 동서로 걸침
        float gz = ShipyardSiteLayout.GoliathZ, gh = 70f;
        Gantry(g, apron.xMin + 2f, apron.xMax - 2f, gz, gh, 14f, apron.center.y, apron.height - 4f);
        // 트롤리 · 로프 · 훅은 움직이므로 Dynamic 아래 (2026-12-15: 트랜스포터 짐칸에서 블록을 들어 도크 안 선체에 내림 → 들어 올린 순간이 인계 완료)
        var rigT = new GameObject("DockGoliath").transform;
        rigT.SetParent(dyn, false);
        rigT.position = new Vector3(b.center.x, 0f, gz);
        float hx = b.center.x + 10f, hookY = 20f;
        var trolley = Box(rigT, "GoliathTrolley", new Vector3(hx, gh + 3.4f, gz), new Vector3(10f, 3f, 14f), Yellow, collider: false).transform;
        var rope = Box(rigT, "GoliathRope", new Vector3(hx, (gh + 1.9f + hookY) / 2f, gz), new Vector3(0.25f, gh + 1.9f - hookY, 0.25f), Ink, collider: false).transform;
        var hook = Box(rigT, "GoliathHook", new Vector3(hx, hookY, gz), new Vector3(3f, 1.6f, 3f), new Color(0.85f, 0.2f, 0.15f), collider: false).transform;
        Box(hook, "GoliathSpreader", new Vector3(0f, -0.7f / 1.6f, 0f), new Vector3(16f / 3f, 0.3f / 1.6f, 1f / 3f), Yellow, collider: false, local: true);
        var dg = rigT.gameObject.AddComponent<YardGoliath>();
        dg.YardCode = ShipyardSim.DockGoliathCode;
        dg.Gantry = rigT; dg.Trolley = trolley; dg.Rope = rope; dg.Hook = hook;
        dg.GantryOffsetZ = 0f; dg.TrolleyY = gh + 1.9f;
        dg.XMin = apron.xMin + 6f; dg.XMax = apron.xMax - 2f; dg.ZMin = dg.ZMax = gz;   // 본체는 서 있고 트롤리만 동서로
    }

    /// <summary>
    /// 블록 운반차: 길이 22 m · 폭 6.5 m 짐칸 + 바퀴 줄. 짐칸(Deck)은 따로 묶어 위아래로 움직인다 (윗면 1.4 ~ 2.0 m).
    /// 운전석은 짐칸 앞쪽 위 (가로로 실린 블록은 폭 12 m 이하라 앞 끝 10 m 지점의 운전석과 닿지 않음)
    /// </summary>
    SiteTransporter Transporter(Transform g, Vector3 pos, float yaw)
    {
        var t = new GameObject("Transporter").transform;
        t.SetParent(g, false);
        t.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
        var deck = new GameObject("Deck").transform;
        deck.SetParent(t, false);
        float top = SiteRoutes.DeckLow;
        if (tpChassisMesh != null) { TransporterModel(t, deck); return new SiteTransporter { Root = t, Deck = deck }; }
        Box(deck, "DeckPlate", new Vector3(0f, top - 0.4f, 0f), new Vector3(6.5f, 0.8f, 22f), Yellow, local: true, collider: false);
        Box(deck, "Cab", new Vector3(-2.2f, top + 0.8f, 10f), new Vector3(1.8f, 1.6f, 2f), new Color(0.2f, 0.4f, 0.7f), local: true, collider: false);
        Box(deck, "Stripe", new Vector3(0f, top - 0.4f, -11.05f), new Vector3(6.5f, 0.5f, 0.1f), Ink, local: true, collider: false);
        for (float z = -9f; z <= 9.1f; z += 3f)
        {
            Box(t, "Wheels", new Vector3(-2.6f, 0.5f, z), new Vector3(1.2f, 1f, 1f), Ink, local: true, collider: false);
            Box(t, "Wheels", new Vector3(2.6f, 0.5f, z), new Vector3(1.2f, 1f, 1f), Ink, local: true, collider: false);
        }
        return new SiteTransporter { Root = t, Deck = deck };
    }

    // ───────────────────────── 흐름선 ─────────────────────────

    /// <summary>블록이 흐르는 길: 땅 위 주황 띠 + 10 m마다 화살표(셰브론). 공장 바닥 위로도 지나간다</summary>
    void BuildFlow()
    {
        var g = Group("Flow");
        float y = 0.2f;   // 도로 선(0.14)보다 위
        for (int pi = 0; pi < ShipyardSiteLayout.FlowPaths.Length; pi++)
        {
        var p = ShipyardSiteLayout.FlowPaths[pi];
        var col = pi < ShipyardSiteLayout.FlowStage.Length ? ShipyardSiteLayout.FlowStages[ShipyardSiteLayout.FlowStage[pi]].Color : Flow;   // 단계마다 색
        for (int i = 0; i + 1 < p.Length; i++)
        {
            Vector3 a = new(p[i].x, y, p[i].y), b = new(p[i + 1].x, y, p[i + 1].y);
            Vector3 dir = b - a;
            float len = dir.magnitude;
            if (len < 0.1f) continue;
            var seg = Box(g, "FlowLine", (a + b) / 2, new Vector3(1.2f, 0.02f, len), col, collider: false, shadows: false);
            seg.transform.rotation = Quaternion.LookRotation(dir);
            for (float t = 8f; t < len - 4f; t += 16f)
            {
                Vector3 c = a + dir / len * t;
                foreach (float s in new[] { -1f, 1f })
                {
                    var arm = Box(g, "Chevron", c, new Vector3(0.9f, 0.02f, 4f), col, collider: false, shadows: false);
                    arm.transform.rotation = Quaternion.LookRotation(dir) * Quaternion.Euler(0f, 180f - 35f * s, 0f);   // 두 팔이 앞쪽 한 점에서 만남 → 진행 방향을 가리키는 ∧
                    arm.transform.position = c + Quaternion.LookRotation(dir) * new Vector3(s * 1.1f, 0.01f, -1.6f);
                }
            }
        }
        }
    }

    // ───────────────────────── 도우미 ─────────────────────────

    /// <summary>
    /// 블록 하나 (YardBlockShape로 모양을 뽑아 YardMeshes.Block 메시). pos = 바닥 가운데, yaw = 길이 방향이 x축에서 돌아간 각도.
    /// support가 true면 블록 밑에 받침목(정반)을 깔아 pos.y 높이까지 띄운다
    /// </summary>
    YardBlockShape PlaceBlock(Transform g, Vector3 pos, float yaw, string type, Color color, float scale, bool support, bool local = false)
    {
        string outline = rng.Pick(new[] { "rect", "rect", "chamfered", "l_shape", "arc" });
        var shape = YardBlockShape.Make(type, outline, rng, (float)rng.NextDouble());
        var go = MeshObject(g, "Block", YardMeshes.Block(shape.Layers, shape.LayerHeights), color);
        var tr = go.transform;
        if (local) { tr.localPosition = pos; tr.localRotation = Quaternion.Euler(0f, yaw, 0f); }
        else tr.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
        tr.localScale = Vector3.one * scale;
        AddBoxCollider(go);
        if (support && pos.y > 0.2f)
        {
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            float L = shape.Length * scale, W = shape.Width * scale;
            foreach (float sx in new[] { -0.3f, 0.3f })
            {
                var b = Box(g, "Support", pos + q * new Vector3(sx * L, 0f, 0f) - Vector3.up * pos.y / 2, new Vector3(1f, pos.y, W * 0.8f), Ink, collider: false);
                b.transform.rotation = q;
            }
        }
        // 크기를 돌려주는 값은 배율을 반영
        shape.Length *= scale; shape.Width *= scale; shape.Height *= scale;
        return shape;
    }

    Transform Group(string name)
    {
        var t = new GameObject(name).transform;
        t.SetParent(root, false);
        return t;
    }

    /// <summary>바닥에 깐 판 (영역 rect, 높이 y0 ~ y1)</summary>
    GameObject Slab(Transform g, string name, Rect r, float y0, float y1, Color c, bool collider = true)
        => Box(g, name, new Vector3(r.center.x, (y0 + y1) / 2, r.center.y), new Vector3(r.width, y1 - y0, r.height), c, collider, shadows: false);

    /// <summary>높이 1.2 m 난간 (위 손잡이 + 기둥). 콜라이더는 하나로 길게 → 1인칭이 넘어가지 못함</summary>
    void Railing(Transform g, Vector3 a, Vector3 b)
    {
        Vector3 d = b - a;
        float len = d.magnitude;
        if (len < 0.1f) return;
        Quaternion q = Quaternion.LookRotation(d);
        var top = Box(g, "Rail", (a + b) / 2 + Vector3.up * 1.15f, new Vector3(0.08f, 0.08f, len), Yellow, collider: false, shadows: false);
        top.transform.rotation = q;
        var block = new GameObject("RailCollider");
        block.transform.SetParent(g, false);
        block.transform.SetPositionAndRotation((a + b) / 2 + Vector3.up * 0.75f, q);
        block.AddComponent<BoxCollider>().size = new Vector3(0.3f, 1.5f, len);
        for (float t = 0f; t <= len; t += 3f)
            Box(g, "RailPost", a + d / len * t + Vector3.up * 0.6f, new Vector3(0.08f, 1.2f, 0.08f), Yellow, collider: false, shadows: false);
    }

    /// <summary>조선소 둘레 울타리 (바다 쪽 제외): 높이 2.5 m, 1인칭이 밖으로 못 나감</summary>
    void Fence(Transform g, Rect r)
    {
        float h = 2.5f, y = h / 2, q = ShipyardSiteLayout.QuayZ;
        var fc = new Color(0.5f, 0.55f, 0.5f);
        Box(g, "Fence", new Vector3(r.center.x, y, r.yMin), new Vector3(r.width, h, 0.2f), fc);
        Box(g, "Fence", new Vector3(r.xMin, y, (r.yMin + q) / 2), new Vector3(0.2f, h, q - r.yMin), fc);
        Box(g, "Fence", new Vector3(r.xMax, y, (r.yMin + q) / 2), new Vector3(0.2f, h, q - r.yMin), fc);
    }

    void Outline(Transform g, Rect r, Color c)
    {
        float y = ShipyardSiteLayout.MarkY, w = 0.4f;
        Box(g, "ZoneLine", new Vector3(r.center.x, y, r.yMin), new Vector3(r.width, 0.02f, w), c, collider: false, shadows: false);
        Box(g, "ZoneLine", new Vector3(r.center.x, y, r.yMax), new Vector3(r.width, 0.02f, w), c, collider: false, shadows: false);
        Box(g, "ZoneLine", new Vector3(r.xMin, y, r.center.y), new Vector3(w, 0.02f, r.height), c, collider: false, shadows: false);
        Box(g, "ZoneLine", new Vector3(r.xMax, y, r.center.y), new Vector3(w, 0.02f, r.height), c, collider: false, shadows: false);
    }

    GameObject Box(Transform g, string name, Vector3 center, Vector3 size, Color c, bool collider = true, bool shadows = true, bool local = false)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(g, false);
        if (local) go.transform.localPosition = center; else go.transform.position = center;
        go.transform.localScale = size;
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = Mat(c);
        if (!shadows) r.shadowCastingMode = ShadowCastingMode.Off;
        if (!collider) DestroyImmediate(go.GetComponent<Collider>());
        return go;
    }

    /// <summary>원기둥 (axis 방향으로 길이 len, 반지름 radius). 유니티 기본 원기둥은 높이 2라 y 배율은 len/2</summary>
    GameObject Cylinder(Transform g, string name, Vector3 center, float radius, float len, Vector3 axis, Color c)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        go.transform.SetParent(g, false);
        go.transform.SetPositionAndRotation(center, Quaternion.FromToRotation(Vector3.up, axis));
        go.transform.localScale = new Vector3(radius * 2f, len / 2f, radius * 2f);
        go.GetComponent<Renderer>().sharedMaterial = Mat(c);
        DestroyImmediate(go.GetComponent<Collider>());
        return go;
    }

    GameObject MeshObject(Transform g, string name, Mesh mesh, Color c)
    {
        var go = new GameObject(name);
        go.transform.SetParent(g, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = Mat(c);
        return go;
    }

    static void AddBoxCollider(GameObject go)
    {
        var mf = go.GetComponent<MeshFilter>();
        var bc = go.AddComponent<BoxCollider>();
        bc.center = mf.sharedMesh.bounds.center;
        bc.size = mf.sharedMesh.bounds.size;
    }

    /// <summary>색마다 URP Lit 머티리얼 하나 (같은 색은 공유 → 정적 배칭이 잘 묶인다)</summary>
    Material Mat(Color c)
    {
        string key = ColorUtility.ToHtmlStringRGB(c);
        if (mats.TryGetValue(key, out var m) && m != null) return m;
        m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Site_" + key, color = c };
        m.SetColor("_BaseColor", c);
        m.SetFloat("_Smoothness", 0.15f);
        if (Application.isPlaying) m.hideFlags = HideFlags.DontSave;   // 굽기(편집 모드)에서는 에셋으로 저장되므로 그대로
        mats[key] = m;
        return m;
    }
}
