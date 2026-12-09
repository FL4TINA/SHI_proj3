using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

/// <summary>
/// P10 mock 진열: 팀 모델 예측(data/team/2026-12-08/items_inbound.json, 테스트 물품 1,014개)에서 SKU를 골라
/// 진열 결과를 만들어 StreamingAssets/mock/items.json, slotting.json에 쓴다.
/// 팀 배치 엔진이 나오기 전 임시 "엔진"이다. 결과 JSON 형식만 엔진과 맞으면 이 파일은 버려도 된다.
/// 메뉴: Tools ▸ P10 ▸ Generate Mock Slotting (Editor 전용, 빌드에 안 들어감). 그다음 Generate Mock Orders.
///
/// 물품 (2026-12-09부터 실제 예측):
///   - 치수는 모델 예측(dims_cm), 무게·플래그·상품명은 팀이 붙인 라벨 값. 팔레트 랙 대상(긴 변 50 cm 초과·20 kg 이상)은 뺀다
///   - 대분류마다 고르게(물품 수 비율, 대분류당 최소 2개) SkuCount개를 seed 고정으로 뽑는다
///   - 데이터에 없는 값은 우리가 채운다 (TODO(팀 확정)):
///       grade: SKU의 20 % A · 30 % B · 50 % C (설정서 "A 80 % / B 15 % / C 5 %"는 출고량 비율 → 주문 생성기가 씀)
///       qty: 등급별 범위에서 무작위, liquid: 상품명에 "숫자 + ml/L/리터"가 있으면
///
/// 규칙 (SlottingRules, RackSpec.Gtp = 1020 양면 5단, 시뮬레이션 환경 설정서 운영 규칙):
///   - 등급 A → B → C 순서로, 각 등급 안에서는 무거운 것부터
///   - 선반은 가까운 스테이션까지 AGV 이동 거리 순. 등급마다 앞 등급이 쓴 마지막 선반 다음부터 → A가 스테이션 가까이
///   - 면은 레인 쪽 면 먼저, 그다음 반대 면
///   - 단 순서: 5 kg 이상은 1단부터 위로(무게중심), 나머지는 들어가는 단 중 낮은 단(250 mm)부터 → 높은 단은 큰 물품용으로 남김
///   - 한 면·한 단에 칸(cell)을 왼쪽부터 붙여 넣음: 폭 94 cm, 깊이 48 cm, 높이(위 여유 8 cm), 적층 4층(파손주의 2층, 액체 1층)
///   - 단 하중(양면 합) 150/100/50/50/50 kg, 선반 물품 합 400 kg
/// </summary>
public static class MockSlottingGenerator
{
    // TODO(팀 확정) 진열할 SKU 수·등급 비율·수량 범위 (팀 데이터에 없음)
    const int SkuCount = 80;
    const int ColdSkuCount = 8;          // 냉동 구역 시연용으로 냉동(cold) SKU를 이만큼 먼저 뽑는다 (팀 데이터 1014개 중 20개)
    const int Seed = 20261209;
    static readonly (string grade, float share, int min, int max)[] Grades =
    {
        ("A", 0.2f, 18, 30), ("B", 0.3f, 8, 14), ("C", 0.5f, 3, 8),
    };

    /// <summary>저장소 루트 data/team/2026-12-08 (Unity 프로젝트 밖)</summary>
    public static string TeamDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "data", "team", "2026-12-08"));

    static readonly Regex LiquidName = new(@"\d+(\.\d+)?\s*(ml|l|리터)(?![a-z])", RegexOptions.IgnoreCase);

    /// <summary>상품명으로 액체 추정 (쓰레기봉투 100L 같은 건 뺀다)</summary>
    public static bool LooksLiquid(string name) =>
        !string.IsNullOrEmpty(name) && LiquidName.IsMatch(name) && !name.Contains("봉투");

    /// <summary>선반 한 칸에라도 들어가나 (깊이·폭·어느 단 높이). 액체 여부에 따라 놓는 모양이 달라 먼저 정한다</summary>
    static bool FitsRack(ItemDto it)
    {
        var spec = RackSpec.Gtp;
        it.liquid = LooksLiquid(it.name);
        if (SlottingRules.Rows(it, spec) < 1 || SlottingRules.PitchX(it) > spec.InnerWidthCm) return false;
        for (int l = 1; l <= spec.Levels; l++) if (SlottingRules.MaxLayers(it, spec, l) > 0) return true;
        return false;
    }

    static List<ItemDto> LoadTeamItems()
    {
        string path = Path.Combine(TeamDir, "items_inbound.json");
        var all = JsonUtil.FromJsonArray<ItemDto>(File.ReadAllText(path, Encoding.UTF8));
        var rng = new System.Random(Seed);

        // 선반에 올릴 수 있는 것만, 대분류별로
        var byCat = new SortedDictionary<int, List<ItemDto>>();
        var seen = new HashSet<string>();
        int usable = 0;
        var cold = new List<ItemDto>();
        foreach (var it in all)
        {
            if (!SlottingRules.HasDims(it) || SlottingRules.IsPallet(it) || !FitsRack(it) || !seen.Add(it.item_id)) continue;
            if (it.cold) { cold.Add(it); continue; }
            if (!byCat.TryGetValue(it.category, out var list)) byCat[it.category] = list = new List<ItemDto>();
            list.Add(it);
            usable++;
        }

        // 냉동 SKU 먼저 (무작위 ColdSkuCount개), 나머지는 상온에서
        var picked = new List<ItemDto>();
        for (int k = 0; k < ColdSkuCount && cold.Count > 0; k++)
        {
            int j = rng.Next(cold.Count);
            picked.Add(cold[j]);
            cold.RemoveAt(j);
        }
        int ambientCount = SkuCount - picked.Count;

        // 대분류마다 물품 수 비율로 (최소 2개), 합이 ambientCount를 넘으면 큰 대분류부터 줄인다
        var want = new Dictionary<int, int>();
        int total = 0;
        foreach (var kv in byCat) { want[kv.Key] = Mathf.Min(kv.Value.Count, Mathf.Max(2, Mathf.RoundToInt(ambientCount * kv.Value.Count / (float)usable))); total += want[kv.Key]; }
        while (total > ambientCount)
        {
            int big = -1;
            foreach (var kv in want) if (kv.Value > 2 && (big < 0 || kv.Value > want[big])) big = kv.Key;
            if (big < 0) break;
            want[big]--; total--;
        }

        foreach (var kv in byCat)
        {
            var pool = new List<ItemDto>(kv.Value);
            for (int k = 0; k < want[kv.Key]; k++)
            {
                int j = rng.Next(pool.Count);
                picked.Add(pool[j]);
                pool.RemoveAt(j);
            }
        }

        // 등급·수량·액체 (데이터에 없는 값)
        for (int i = picked.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (picked[i], picked[j]) = (picked[j], picked[i]); }
        int at = 0;
        for (int g = 0; g < Grades.Length; g++)
        {
            int n = g == Grades.Length - 1 ? picked.Count - at : Mathf.RoundToInt(picked.Count * Grades[g].share);
            for (int k = 0; k < n && at < picked.Count; k++, at++)
            {
                var it = picked[at];
                it.station = "inbound";
                it.grade = Grades[g].grade;
                it.qty = rng.Next(Grades[g].min, Grades[g].max + 1);
                it.liquid = LooksLiquid(it.name);
            }
        }
        picked.Sort((a, b) => string.CompareOrdinal(a.item_id, b.item_id));
        return picked;
    }

    class FaceLevel { public float UsedW; public int Cells; }

    [MenuItem("Tools/P10/Generate Mock Slotting")]
    public static void Generate()
    {
        var spec = RackSpec.Gtp;
        var items = LoadTeamItems();

        var rows = new List<SlottingDto>();
        var unplaced = new List<string>();
        var pallet = new List<string>();
        // 구역마다 따로: 냉동(cold) SKU는 냉동 구역 선반(F-…)에만, 나머지는 상온 구역(S-…)에
        foreach (var zone in StorageGrid.Zones)
        {
            // 선반: 가까운 스테이션까지 AGV 이동 거리 순
            var order = new List<int>();
            for (int i = 0; i < zone.SlotCount; i++) order.Add(i);
            var dist = new float[zone.SlotCount];
            foreach (int i in order) dist[i] = zone.DistanceToNearestStop(i);
            order.Sort((a, b) => dist[a] != dist[b] ? dist[a].CompareTo(dist[b]) : a.CompareTo(b));

            var faceLevels = new Dictionary<(int, int, int), FaceLevel>();   // (선반, 면, 단)
            FaceLevel At(int slot, int face, int level)
            {
                if (!faceLevels.TryGetValue((slot, face, level), out var f)) faceLevels[(slot, face, level)] = f = new FaceLevel();
                return f;
            }
            var levelKg = new Dictionary<(int, int), float>();   // (선반, 단) 양면 합
            var shelfKg = new Dictionary<int, float>();

            int start = 0, lastUsed = -1;
            foreach (string grade in new[] { "A", "B", "C" })
            {
                var group = items.FindAll(it => it.grade == grade && StorageGrid.ZoneByName(it.cold ? "cold" : "ambient") == zone);
                group.Sort((a, b) => b.weight_kg.CompareTo(a.weight_kg));
                foreach (var it in group)
                {
                    if (SlottingRules.IsPallet(it)) { pallet.Add(it.name); continue; }
                    int left = it.qty;
                    int deep = SlottingRules.Rows(it, spec);
                    float px = SlottingRules.PitchX(it);
                    var levels = LevelOrder(it, spec);
                    if (deep < 1 || levels.Count == 0 || px > spec.InnerWidthCm) { unplaced.Add(it.name); continue; }

                    for (int o = start; o < order.Count && left > 0; o++)
                    {
                        int slot = order[o];
                        int laneFace = zone.LaneFace(slot);
                        foreach (int face in new[] { laneFace, 1 - laneFace })
                            foreach (int level in levels)
                            {
                                if (left <= 0) break;
                                var fl = At(slot, face, level);
                                levelKg.TryGetValue((slot, level), out float lkg);
                                shelfKg.TryGetValue(slot, out float skg);
                                int maxLayers = SlottingRules.MaxLayers(it, spec, level);
                                int colsFree = SlottingRules.Cols(it, spec.InnerWidthCm - fl.UsedW);
                                float kgRoom = Mathf.Min(spec.LevelLoadKg(level) - lkg, RackSpec.MaxGoodsKg - skg);
                                int byLoad = Mathf.FloorToInt(kgRoom / it.weight_kg + 1e-4f);
                                int n = Mathf.Min(left, Mathf.Min(colsFree * deep * maxLayers, byLoad));
                                if (n <= 0) continue;

                                int cols = Mathf.CeilToInt(n / (float)(deep * maxLayers));
                                int layers = Mathf.CeilToInt(n / (float)(cols * deep));
                                float w = cols * px;
                                fl.UsedW += w;
                                fl.Cells++;
                                levelKg[(slot, level)] = lkg + n * it.weight_kg;
                                shelfKg[slot] = skg + n * it.weight_kg;
                                left -= n;
                                lastUsed = Mathf.Max(lastUsed, o);
                                rows.Add(new SlottingDto { item_id = it.item_id, shelf = zone.SlotId(slot), cell = $"L{level}-C{fl.Cells}",
                                    cell_size_cm = new[] { Mathf.Round(w * 10f) / 10f, spec.LevelHeightCm(level), spec.InnerDepthCm },
                                    zone = zone.Name, qty = n, layers = layers, face = face == 1 ? "B" : "A" });
                            }
                    }
                    if (left > 0) unplaced.Add($"{it.name} {left}개");
                }
                start = lastUsed + 1;   // 다음 등급은 이 등급이 쓴 선반 뒤부터
            }
        }

        string dir = Path.Combine(Application.dataPath, "StreamingAssets", "mock");
        File.WriteAllText(Path.Combine(dir, "items.json"), ItemsJson(items), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "slotting.json"), SlottingJson(rows), new UTF8Encoding(false));
        AssetDatabase.Refresh();

        var sum = Metrics.SummarizeSlotting(rows, items, spec);
        Debug.Log($"[MockSlotting] SKU {sum.Skus} · 낱개 {sum.Units} · 선반 {sum.Shelves} · 칸 {rows.Count} · 부피 활용 {sum.VolumeUtil:P1} · " +
                  $"바닥 {sum.FloorUtil:P1} · 최대 {sum.MaxShelf} {sum.MaxShelfKg:0.#} kg · 단 초과 {sum.OverLevels} · 선반 초과 {sum.OverShelves} · " +
                  $"팔레트 랙 {(pallet.Count == 0 ? "없음" : string.Join(", ", pallet))} · 못 넣음 {(unplaced.Count == 0 ? "없음" : string.Join(", ", unplaced))}");
    }

    /// <summary>
    /// 물품이 들어가는 단 순서. 무거운 것(5 kg 이상)은 1단부터 위로 (무게중심을 낮게).
    /// 나머지는 들어가는 단 중 낮은 단부터 (같은 높이면 아래 단부터) → 500·350 단은 큰 물품용으로 남긴다.
    /// </summary>
    static List<int> LevelOrder(ItemDto it, RackSpec spec)
    {
        var levels = new List<int>();
        for (int l = 1; l <= spec.Levels; l++) if (SlottingRules.MaxLayers(it, spec, l) > 0) levels.Add(l);
        if (it.weight_kg < SlottingRules.HeavyKg)
            levels.Sort((a, b) => spec.LevelHeightCm(a) != spec.LevelHeightCm(b) ? spec.LevelHeightCm(a).CompareTo(spec.LevelHeightCm(b)) : a.CompareTo(b));
        return levels;
    }

    static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    static string B(bool v) => v ? "true" : "false";
    static string S(string v) => "\"" + (v ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    static string A(float[] v) => v == null ? "null" : "[" + string.Join(", ", System.Array.ConvertAll(v, F)) + "]";

    /// <summary>물품 JSON 한 줄 (주문 생성기도 출고 물품을 쓸 때 쓴다)</summary>
    public static string ItemJson(ItemDto i) =>
        $"{{ \"item_id\": {S(i.item_id)}, \"station\": {S(i.station)}, \"category\": {i.category}, \"irregular\": {B(i.irregular)}, " +
        $"\"dims_cm\": {A(i.dims_cm)}, \"weight_kg\": {F(i.weight_kg)}, \"fragile\": {B(i.fragile)}, \"cold\": {B(i.cold)}, " +
        $"\"confidence\": {F(i.confidence)}, \"name\": {S(i.name)}, \"grade\": {S(i.grade)}, \"qty\": {i.qty}, \"liquid\": {B(i.liquid)}, " +
        $"\"category_minor\": {i.category_minor}, \"category_name\": {S(i.category_name)}, \"dims_spread_cm\": {A(i.dims_spread_cm)}, " +
        $"\"n_images\": {i.n_images}, \"item_folder\": {S(i.item_folder)}, \"dims_true_cm\": {A(i.dims_true_cm)}, " +
        $"\"category_true\": {i.category_true}, \"category_minor_true\": {i.category_minor_true} }}";

    public static string ItemsJson(List<ItemDto> items)
    {
        var sb = new StringBuilder("[\n");
        for (int k = 0; k < items.Count; k++)
            sb.Append("  ").Append(ItemJson(items[k])).Append(k < items.Count - 1 ? ",\n" : "\n");
        sb.Append("]\n");
        return sb.ToString();
    }

    static string SlottingJson(List<SlottingDto> rows)
    {
        var sb = new StringBuilder("[\n");
        for (int k = 0; k < rows.Count; k++)
        {
            var s = rows[k];
            sb.Append($"  {{ \"item_id\": \"{s.item_id}\", \"shelf\": \"{s.shelf}\", \"cell\": \"{s.cell}\", " +
                      $"\"cell_size_cm\": [{F(s.cell_size_cm[0])}, {F(s.cell_size_cm[1])}, {F(s.cell_size_cm[2])}], " +
                      $"\"zone\": \"{s.zone}\", \"qty\": {s.qty}, \"layers\": {s.layers}, \"face\": \"{s.face}\" }}{(k < rows.Count - 1 ? "," : "")}\n");
        }
        sb.Append("]\n");
        return sb.ToString();
    }
}
