using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// P10 출고 흐름 mock: 주문(packing.json) → 롤테이너 적재 계획(loading_RC-10.json)을 만든다.
/// Generate Mock Slotting 다음에 돌린다 (진열된 SKU에서만 주문을 고르므로). 메뉴: Tools ▸ P10 ▸ Generate Mock Orders
/// 팀 포장·적재 엔진이 나오기 전 임시 "엔진"이다.
///
/// 1. 주문: 진열된 SKU 1~3개 (냉동품은 진열하지 않으므로 주문에도 없다). 등급별 출고 비율 A 80 % / B 15 % / C 5 % (설정서)
/// 2. 상자: 팀 출고 규격 109종(data/team/2026-12-08/box_sizes.json, B001~B109) 중 들어가는 가장 작은 것.
///    물품마다 예측 치수에 여유 ×1.1 · ×1.15 · ×1.3 (긴·중간·짧은 변, 팀 답변 Q6: 세 변 모두 들어맞는 비율 89 %)
///    여러 개면 여유 부피 합이 상자 부피의 PackLimit 이하. fill_ratio = 예측 부피 합 / 상자 부피
/// 3. 적재: 무거운 것 먼저, 파손주의는 맨 나중 → 모서리 후보 첫 맞춤 (설정서 "EP+FFD"를 넓힌 것).
///    아래부터 · 앞부터 · 왼쪽부터, 회전 0/90°, 받침 비율 MinSupport 이상, 높이 MaxHeightCm 이하
///    놓인 순서 = 적재 순서 = 주문 번호 순서 (O-55101부터) → 출고 흐름이 이 순서로 피킹·포장한다
/// 4. items.json에 상자마다 출고 물품(station "outbound", item_id = 택배 ID)을 붙인다 (출고 확인 표시용)
/// </summary>
public static class MockOrderGenerator
{
    // TODO(팀 확정) 아래 값은 모두 우리 가정
    const int Seed = 20261209;
    const int Candidates = 40;          // 만들어 보는 주문 수 (이 중 들어가는 것만 적재)
    const int MaxOrders = 16;
    const float PackLimit = 0.85f;      // 여유 부피 합 ≤ 상자 부피 × 이 값
    const float MinFill = 0.5f;         // 이보다 헐거운 주문은 다시 뽑는다 (Metrics 과대포장 기준 0.5와 같게)
    const float TareKg = 0.3f;          // 상자 자체 무게
    const float MinSupport = 0.7f;      // 설정서 「남은 결정」 5: 지지 기준 70 % vs LBCP
    const float MaxHeightCm = 120f;     // 로봇팔이 위에서 내려놓을 수 있는 높이 (롤테이너 내부 160)
    static readonly float[] Margin = { 1.1f, 1.15f, 1.3f };
    static readonly Vector3 Inner = new(100f, 160f, 80f);   // 롤테이너 내부 [x, y, z] cm (CLAUDE.md)
    public const string Container = "RC-10";

    [System.Serializable] class BoxRow { public string box; public float[] box_size_cm; }
    [System.Serializable] class BoxList { public BoxRow[] boxes; }

    /// <summary>주문 하나 = 택배 하나</summary>
    class Parcel
    {
        public string Id;
        public List<ItemDto> Items = new();
        public BoxRow Box;
        public float[] Dims;      // [긴, 중간, 짧은]
        public float Fill, Kg;
        public bool Fragile;
        public Vector3 Pos;
        public int Rot;
    }

    [MenuItem("Tools/P10/Generate Mock Orders")]
    public static void Generate()
    {
        string mock = Path.Combine(Application.dataPath, "StreamingAssets", "mock");
        var items = new List<ItemDto>(JsonUtil.FromJsonArray<ItemDto>(File.ReadAllText(Path.Combine(mock, "items.json"), Encoding.UTF8)));
        items.RemoveAll(i => i.IsOutbound);
        var slotting = JsonUtil.FromJsonArray<SlottingDto>(File.ReadAllText(Path.Combine(mock, "slotting.json"), Encoding.UTF8));
        var boxes = JsonUtility.FromJson<BoxList>(File.ReadAllText(Path.Combine(MockSlottingGenerator.TeamDir, "box_sizes.json"), Encoding.UTF8)).boxes;
        System.Array.Sort(boxes, (a, b) => Vol(a.box_size_cm).CompareTo(Vol(b.box_size_cm)));

        var byId = new Dictionary<string, ItemDto>();
        foreach (var it in items) byId[it.item_id] = it;
        var stocked = new HashSet<string>();
        foreach (var s in slotting) if (byId.ContainsKey(s.item_id)) stocked.Add(s.item_id);
        var pools = new Dictionary<string, List<ItemDto>> { ["A"] = new(), ["B"] = new(), ["C"] = new() };
        foreach (var id in stocked) { var it = byId[id]; if (pools.ContainsKey(it.grade ?? "")) pools[it.grade].Add(it); }
        foreach (var p in pools.Values) p.Sort((a, b) => string.CompareOrdinal(a.item_id, b.item_id));

        // 1·2. 주문과 상자
        var rng = new System.Random(Seed);
        var orders = new List<Parcel>();
        var usedSets = new HashSet<string>();   // 같은 품목 조합 주문은 한 번만
        for (int c = 0; c < Candidates; c++)
        {
            Parcel best = null;
            for (int tries = 0; tries < 2000 && best == null; tries++)
            {
                var pick = new List<ItemDto>();
                int n = new[] { 1, 2, 2, 3 }[rng.Next(4)];
                for (int k = 0; k < n; k++)
                {
                    double r = rng.NextDouble();
                    var pool = pools[r < 0.8 ? "A" : r < 0.95 ? "B" : "C"];
                    if (pool.Count == 0) continue;
                    var it = pool[rng.Next(pool.Count)];
                    if (!pick.Contains(it)) pick.Add(it);
                }
                if (pick.Count == 0) continue;
                var key = pick.ConvertAll(i => i.item_id); key.Sort(string.CompareOrdinal);
                if (usedSets.Contains(string.Join(",", key))) continue;

                var p = Pack(pick, boxes);
                if (p != null && p.Fill >= MinFill) { best = p; usedSets.Add(string.Join(",", key)); }
            }
            if (best != null) orders.Add(best);
        }

        // 3. 적재: 무거운 것 먼저 (파손주의는 맨 뒤). 못 놓은 주문은 빼고 처음부터 다시 (빠지는 주문이 없을 때까지)
        orders.Sort((a, b) => a.Fragile != b.Fragile ? a.Fragile.CompareTo(b.Fragile) : b.Kg.CompareTo(a.Kg));
        var excluded = new HashSet<Parcel>();
        var placed = new List<Parcel>();
        var queue = new List<Parcel>();
        for (int round = 0; round < orders.Count; round++)
        {
            queue.Clear();
            foreach (var o in orders) if (!excluded.Contains(o) && queue.Count < MaxOrders) queue.Add(o);
            placed.Clear();
            var failed = new HashSet<Parcel>();
            foreach (var p in queue)
                if (Place(p, placed)) placed.Add(p); else failed.Add(p);
            if (failed.Count == 0) break;
            excluded.UnionWith(failed);
        }

        // 주문 번호: 적재 순서대로 O-55101 …
        for (int k = 0; k < placed.Count; k++) placed[k].Id = $"O-{55101 + k}";

        // 쓰기
        var packing = new StringBuilder("[\n");
        var all = placed;
        for (int k = 0; k < all.Count; k++)
        {
            var p = all[k];
            var ids = p.Items.ConvertAll(i => "\"" + i.item_id + "\"");
            packing.Append($"  {{\"order_id\": \"{p.Id}\", \"parcel\": \"{p.Id}\", " +
                           $"\"items\": [{string.Join(", ", ids)}], \"box\": \"{p.Box.box}\", " +
                           $"\"box_size_cm\": {A(p.Dims)}, \"fill_ratio\": {F(p.Fill)}}}{(k < all.Count - 1 ? "," : "")}\n");
            items.Add(new ItemDto { item_id = p.Id, station = "outbound", dims_cm = p.Dims, weight_kg = Mathf.Round(p.Kg * 10f) / 10f,
                fragile = p.Fragile, name = $"{p.Box.box} 상자 ({p.Items.Count}품목)", n_images = 6 });
        }
        packing.Append("]\n");

        var plan = Plan(placed);
        var utf8 = new UTF8Encoding(false);
        File.WriteAllText(Path.Combine(mock, "packing.json"), packing.ToString(), utf8);
        File.WriteAllText(Path.Combine(mock, $"loading_{Container}.json"), LoadingJson(Container, "arm-1", plan, "parcel = packing.json의 parcel(O-…)"), utf8);
        File.WriteAllText(Path.Combine(mock, "items.json"), MockSlottingGenerator.ItemsJson(items), utf8);
        AssetDatabase.Refresh();

        // 검사 (지표는 Metrics에서만)
        float fills = 0f; foreach (var p in all) fills += p.Fill;
        float maxH = 0f; foreach (var q in plan) maxH = Mathf.Max(maxH, Metrics.ToBox(q).Max.y);
        Debug.Log($"[MockOrders] 주문 {placed.Count}/{orders.Count} · 상자 채움 평균 {(all.Count > 0 ? fills / all.Count : 0f):P0} · " +
                  $"적재율 {Metrics.FillRatio(plan, Inner):P1} · 높이 {maxH:0.#} cm · 겹침 {Metrics.FindOverlaps(plan).Count} · " +
                  $"삐져나옴 {Metrics.FindOutOfBounds(plan, Inner).Count} · 받침 부족 {Metrics.FindUnsupported(plan).Count} · " +
                  $"무거운 것 위 {Metrics.FindHeavyOnLight(plan).Count} · 파손주의 위 짐 {Metrics.FindLoadedFragile(plan).Count}");
    }

    static List<PlacementDto> Plan(List<Parcel> placed)
    {
        var plan = new List<PlacementDto>();
        for (int k = 0; k < placed.Count; k++)
        {
            var p = placed[k];
            plan.Add(new PlacementDto { order = k + 1, parcel = p.Id, dims_cm = p.Dims, pos_cm = new[] { p.Pos.x, p.Pos.y, p.Pos.z },
                rot_deg = p.Rot, weight_kg = Mathf.Round(p.Kg * 10f) / 10f, fragile = p.Fragile });
        }
        return plan;
    }

    static string LoadingJson(string container, string robot, List<PlacementDto> plan, string note)
    {
        var loading = new StringBuilder($"{{\n  \"container\": \"{container}\",\n  \"camp\": \"camp-A\",\n  \"robot\": \"{robot}\",\n");
        loading.Append($"  \"container_inner_cm\": [{F(Inner.x)}, {F(Inner.y)}, {F(Inner.z)}],\n");
        loading.Append($"  \"_note\": \"P10 출고 흐름용 (Editor/MockOrderGenerator). {note}, dims_cm = 상자 바깥 크기\",\n  \"placements\": [\n");
        for (int k = 0; k < plan.Count; k++)
        {
            var q = plan[k];
            loading.Append($"    {{\"order\": {q.order}, \"parcel\": \"{q.parcel}\", \"dims_cm\": {A(q.dims_cm)}, \"pos_cm\": {A(q.pos_cm)}, " +
                           $"\"rot_deg\": {q.rot_deg}, \"weight_kg\": {F(q.weight_kg)}, \"fragile\": {(q.fragile ? "true" : "false")}}}{(k < plan.Count - 1 ? "," : "")}\n");
        }
        loading.Append("  ]\n}\n");
        return loading.ToString();
    }

    /// <summary>물품들이 들어가는 가장 작은 규격 상자. 없으면 null</summary>
    static Parcel Pack(List<ItemDto> pick, BoxRow[] boxes)
    {
        float need = 0f, pred = 0f, kg = TareKg;
        var sized = new List<float[]>();
        foreach (var it in pick)
        {
            var d = new[] { it.dims_cm[0] * Margin[0], it.dims_cm[1] * Margin[1], it.dims_cm[2] * Margin[2] };
            System.Array.Sort(d, (a, b) => b.CompareTo(a));
            sized.Add(d);
            need += Vol(d);
            pred += Vol(it.dims_cm);
            kg += it.weight_kg;
        }
        foreach (var b in boxes)
        {
            var bd = (float[])b.box_size_cm.Clone();
            System.Array.Sort(bd, (x, y) => y.CompareTo(x));
            if (need > Vol(bd) * PackLimit) continue;
            if (!sized.TrueForAll(d => d[0] <= bd[0] && d[1] <= bd[1] && d[2] <= bd[2])) continue;
            bool fragile = pick.Exists(i => i.fragile);
            return new Parcel { Items = new List<ItemDto>(pick), Box = b, Dims = bd, Fill = Mathf.Round(pred / Vol(bd) * 100f) / 100f, Kg = kg, Fragile = fragile };
        }
        return null;
    }

    /// <summary>
    /// 첫 맞춤. 후보 자리 = 놓인 상자들의 모서리 좌표 조합 (x ∈ {0, 각 상자 오른쪽 끝}, z ∈ {0, 각 상자 뒤 끝}, y ∈ {0, 각 상자 윗면}).
    /// 극점(상자마다 3점)만 쓰면 가벼운 상자가 놓일 자리를 못 찾는 일이 많아 넓혔다. 아래 → 앞 → 왼쪽 순으로 보고 회전 0, 90을 시도
    /// </summary>
    static bool Place(Parcel p, List<Parcel> placed)
    {
        var xs = new SortedSet<float> { 0f }; var ys = new SortedSet<float> { 0f }; var zs = new SortedSet<float> { 0f };
        foreach (var o in placed)
        {
            Vector3 os = BoxGeometry.SizeCm(o.Dims, o.Rot);
            xs.Add(o.Pos.x + os.x); ys.Add(o.Pos.y + os.y); zs.Add(o.Pos.z + os.z);
        }
        foreach (float y in ys)
            foreach (float z in zs)
                foreach (float x in xs)
                {
                    var e = new Vector3(x, y, z);
                    foreach (int rot in new[] { 0, 90 })
                    {
                        Vector3 s = BoxGeometry.SizeCm(p.Dims, rot);
                        Vector3 max = e + s;
                        if (max.x > Inner.x + 1e-3f || max.z > Inner.z + 1e-3f || max.y > MaxHeightCm + 1e-3f) continue;
                        var me = new Metrics.BoxCm("", e, s);
                        bool hit = false;
                        foreach (var o in placed)
                            if (Metrics.Overlaps(me, new Metrics.BoxCm("", o.Pos, BoxGeometry.SizeCm(o.Dims, o.Rot)))) { hit = true; break; }
                        if (hit || Support(e, s, p, placed) < MinSupport) continue;
                        p.Pos = e; p.Rot = rot;
                        return true;
                    }
                }
        return false;
    }

    /// <summary>
    /// 바닥면 중 바로 아래 상자 윗면(±0.5 cm)이 받치는 비율. 바닥에 놓이면 1.
    /// 받치는 상자가 파손주의이거나 이 상자보다 가벼우면 0 (설정서: 파손주의 위·무거운 것 아래)
    /// </summary>
    static float Support(Vector3 pos, Vector3 size, Parcel p, List<Parcel> placed)
    {
        if (pos.y < Metrics.ContactToleranceCm) return 1f;
        float area = 0f;
        foreach (var o in placed)
        {
            Vector3 os = BoxGeometry.SizeCm(o.Dims, o.Rot);
            if (Mathf.Abs(o.Pos.y + os.y - pos.y) > Metrics.ContactToleranceCm) continue;
            float w = Mathf.Min(pos.x + size.x, o.Pos.x + os.x) - Mathf.Max(pos.x, o.Pos.x);
            float d = Mathf.Min(pos.z + size.z, o.Pos.z + os.z) - Mathf.Max(pos.z, o.Pos.z);
            if (w <= 0f || d <= 0f) continue;
            if (o.Fragile || o.Kg < p.Kg) return 0f;
            area += w * d;
        }
        return area / (size.x * size.z);
    }

    static float Vol(float[] d) => d[0] * d[1] * d[2];
    static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    static string A(float[] v) => "[" + string.Join(", ", System.Array.ConvertAll(v, F)) + "]";
}
