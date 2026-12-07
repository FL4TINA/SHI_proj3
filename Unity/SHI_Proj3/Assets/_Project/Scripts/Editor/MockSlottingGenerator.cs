using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// P10 3단계 mock: 입고 40종(SKU)과 진열 결과를 만들어 StreamingAssets/mock/items.json, slotting.json에 쓴다.
/// 팀 배치 엔진이 나오기 전 임시 "엔진"이다. 결과 JSON 형식만 엔진과 맞으면 이 파일은 버려도 된다.
/// 메뉴: Tools ▸ P10 ▸ Generate Mock Slotting (Editor 전용, 빌드에 안 들어감)
///
/// 규칙 (SlottingRules, RackSpec.Artifact):
///   - 등급 A → B → C 순서로, 각 등급 안에서는 무거운 것부터
///   - 선반은 가까운 스테이션까지 AGV 이동 거리 순. 등급마다 앞 등급이 쓴 마지막 선반 다음부터 → A가 스테이션 가까이
///   - 단 순서: 5 kg 이상은 1단부터, 파손주의는 3단부터, 나머지는 2 → 1 → 3단
///   - 단 하나에 칸(cell)을 왼쪽부터 붙여 넣음: 폭 120 cm, 단 하중 80 kg, 높이(상단 여유 5 cm), 적층 4층(파손주의 2층)
/// 치수·무게는 지어낸 값이다 (AI Hub 실제 라벨 아님). 앞의 3종은 예전 mock(P8)의 id·값을 그대로 둔다.
/// </summary>
public static class MockSlottingGenerator
{
    struct Sku
    {
        public string Id, Name, Grade;
        public float L, M, S, Kg, Conf;
        public int Qty, Category;
        public bool Fragile, Cold, Irregular;
    }

    static Sku K(string id, string name, string grade, float l, float m, float s, float kg, int qty,
        int category, float conf, bool fragile = false, bool cold = false, bool irregular = false)
        => new() { Id = id, Name = name, Grade = grade, L = l, M = m, S = s, Kg = kg, Qty = qty,
                   Category = category, Conf = conf, Fragile = fragile, Cold = cold, Irregular = irregular };

    // dims는 [긴, 중간, 짧은] cm
    static readonly Sku[] Skus =
    {
        // 예전 mock 3종 (P8 확신도 경고 확인용 0.55 포함)
        K("8801000000011", "유리 머그컵", "B", 12f, 9.5f, 9f, 0.4f, 24, 3, 0.82f, fragile: true, irregular: true),
        K("8801000000028", "운동복 상의", "A", 30f, 20f, 8f, 1.1f, 30, 1, 0.94f),
        K("8801000000035", "냉장 소시지", "C", 25f, 6f, 6f, 0.3f, 20, 7, 0.55f, cold: true, irregular: true),
        // A: 잘 나가는 것 (스테이션 가까이)
        K("8801000001001", "생수 2L 6입", "A", 36f, 25f, 21f, 12.5f, 12, 5, 0.91f),
        K("8801000001002", "즉석밥 12입", "A", 33f, 22f, 10f, 2.6f, 30, 5, 0.93f),
        K("8801000001003", "컵라면 6입", "A", 30f, 20f, 11f, 0.8f, 36, 5, 0.88f),
        K("8801000001004", "화장지 30롤", "A", 46f, 36f, 22f, 4.2f, 16, 6, 0.86f),
        K("8801000001005", "물티슈 10팩", "A", 40f, 22f, 18f, 3.5f, 20, 6, 0.9f),
        K("8801000001006", "세탁세제 리필 2L", "A", 28f, 18f, 9f, 2.2f, 30, 6, 0.84f, irregular: true),
        K("8801000001007", "커피믹스 100T", "A", 30f, 19f, 12f, 1.3f, 24, 5, 0.95f),
        // B
        K("8801000001008", "샴푸 1L 2입", "B", 24f, 16f, 9f, 2.3f, 20, 6, 0.8f, irregular: true),
        K("8801000001009", "치약 세트", "B", 25f, 16f, 6f, 0.9f, 30, 6, 0.92f),
        K("8801000001010", "시리얼", "B", 28f, 19f, 7f, 0.6f, 24, 5, 0.9f),
        K("8801000001011", "키친타월 6롤", "B", 42f, 22f, 22f, 1.5f, 16, 6, 0.87f),
        K("8801000001012", "고양이 모래 7L", "B", 40f, 30f, 12f, 6.5f, 10, 8, 0.83f),
        K("8801000001013", "강아지 사료 2kg", "B", 35f, 24f, 8f, 2.1f, 18, 8, 0.78f, irregular: true),
        K("8801000001014", "보조배터리", "B", 15f, 8f, 3f, 0.3f, 40, 2, 0.96f),
        K("8801000001015", "무선 마우스", "B", 13f, 9f, 5f, 0.2f, 30, 2, 0.94f),
        K("8801000001016", "와인잔 2입", "B", 26f, 12f, 12f, 0.6f, 12, 3, 0.81f, fragile: true),
        K("8801000001017", "프라이팬 28cm", "B", 50f, 30f, 8f, 1.4f, 10, 3, 0.76f, irregular: true),
        K("8801000001018", "수건 5장", "B", 32f, 25f, 10f, 1.6f, 16, 1, 0.85f),
        // C
        K("8801000001019", "블루투스 이어폰", "C", 12f, 10f, 5f, 0.2f, 16, 2, 0.93f),
        K("8801000001020", "키보드", "C", 46f, 16f, 5f, 0.9f, 8, 2, 0.95f),
        K("8801000001021", "전기포트", "C", 24f, 22f, 20f, 1.3f, 6, 3, 0.79f, irregular: true),
        K("8801000001022", "냄비 세트", "C", 45f, 32f, 20f, 4.8f, 4, 3, 0.8f),
        K("8801000001023", "운동화", "C", 33f, 22f, 12f, 1.0f, 12, 1, 0.9f),
        K("8801000001024", "텀블러", "C", 22f, 9f, 9f, 0.4f, 16, 3, 0.86f, irregular: true),
        K("8801000001025", "소설책 3권", "C", 23f, 16f, 7f, 1.2f, 14, 4, 0.97f),
        K("8801000001026", "기저귀 대형", "C", 45f, 30f, 22f, 5.2f, 8, 6, 0.88f),
        K("8801000001027", "분유 800g 3입", "C", 33f, 13f, 13f, 2.9f, 9, 5, 0.84f),
        K("8801000001028", "비타민 3통", "C", 15f, 10f, 7f, 0.5f, 20, 5, 0.92f),
        K("8801000001029", "화분 세트", "C", 30f, 30f, 25f, 3.0f, 6, 9, 0.58f, fragile: true, irregular: true),
        K("8801000001030", "3단 우산", "C", 25f, 7f, 6f, 0.4f, 20, 9, 0.89f),
        K("8801000001031", "문구 세트", "C", 30f, 22f, 4f, 0.7f, 15, 4, 0.93f),
        K("8801000001032", "공구 세트", "C", 40f, 25f, 8f, 3.8f, 6, 9, 0.87f),
        K("8801000001033", "캠핑 랜턴", "C", 18f, 12f, 12f, 0.6f, 8, 9, 0.82f, irregular: true),
        K("8801000001034", "요가 매트", "C", 61f, 15f, 15f, 1.2f, 6, 1, 0.9f),
        K("8801000001035", "전구 10입", "C", 20f, 15f, 10f, 0.6f, 10, 3, 0.91f, fragile: true),
        K("8801000001036", "액자", "C", 40f, 30f, 4f, 1.1f, 8, 3, 0.85f, fragile: true),
        K("8801000001037", "아령 5kg 2입", "C", 30f, 12f, 12f, 10f, 6, 9, 0.9f),
    };

    class LevelState { public float UsedW, Kg; public int Cells; }

    [MenuItem("Tools/P10/Generate Mock Slotting")]
    public static void Generate()
    {
        var spec = RackSpec.Artifact;
        var items = new List<ItemDto>();
        foreach (var k in Skus)
            items.Add(new ItemDto { item_id = k.Id, station = "inbound", category = k.Category, irregular = k.Irregular,
                dims_cm = new[] { k.L, k.M, k.S }, weight_kg = k.Kg, fragile = k.Fragile, cold = k.Cold,
                confidence = k.Conf, name = k.Name, grade = k.Grade, qty = k.Qty });

        // 선반: 가까운 스테이션까지 AGV 이동 거리 순
        var order = new List<int>();
        for (int i = 0; i < StorageGrid.SlotCount; i++) order.Add(i);
        var dist = new float[StorageGrid.SlotCount];
        foreach (int i in order)
            dist[i] = Mathf.Min(StorageGrid.DistanceToStop(i, CenterLayout.InboundStop), StorageGrid.DistanceToStop(i, CenterLayout.PickingStop));
        order.Sort((a, b) => dist[a] != dist[b] ? dist[a].CompareTo(dist[b]) : a.CompareTo(b));

        var state = new Dictionary<(int, int), LevelState>();
        LevelState At(int slot, int level)
        {
            if (!state.TryGetValue((slot, level), out var s)) state[(slot, level)] = s = new LevelState();
            return s;
        }

        var rows = new List<SlottingDto>();
        var unplaced = new List<string>();
        int start = 0, lastUsed = -1;
        foreach (string grade in new[] { "A", "B", "C" })
        {
            var group = items.FindAll(it => it.grade == grade);
            group.Sort((a, b) => b.weight_kg.CompareTo(a.weight_kg));
            foreach (var it in group)
            {
                int left = it.qty;
                int deep = SlottingRules.Rows(it.dims_cm, spec);
                int maxLayers = SlottingRules.MaxLayers(it, spec);
                float px = SlottingRules.PitchX(it.dims_cm);
                if (deep < 1 || maxLayers < 1 || px > spec.InnerWidthCm) { unplaced.Add(it.name); continue; }
                int[] levels = it.weight_kg >= SlottingRules.HeavyKg ? new[] { 1, 2, 3 }
                             : it.fragile ? new[] { 3, 2, 1 } : new[] { 2, 1, 3 };

                for (int o = start; o < order.Count && left > 0; o++)
                {
                    int slot = order[o];
                    foreach (int level in levels)
                    {
                        if (left <= 0) break;
                        var ls = At(slot, level);
                        int colsFree = SlottingRules.Cols(it.dims_cm, spec.InnerWidthCm - ls.UsedW);
                        int byLoad = Mathf.FloorToInt((RackSpec.MaxLevelLoadKg - ls.Kg) / it.weight_kg + 1e-4f);
                        int n = Mathf.Min(left, Mathf.Min(colsFree * deep * maxLayers, byLoad));
                        if (n <= 0) continue;

                        int cols = Mathf.CeilToInt(n / (float)(deep * maxLayers));
                        int layers = Mathf.CeilToInt(n / (float)(cols * deep));
                        float w = cols * px;
                        ls.UsedW += w;
                        ls.Kg += n * it.weight_kg;
                        ls.Cells++;
                        left -= n;
                        lastUsed = Mathf.Max(lastUsed, o);
                        rows.Add(new SlottingDto { item_id = it.item_id, shelf = StorageGrid.SlotId(slot), cell = $"L{level}-C{ls.Cells}",
                            cell_size_cm = new[] { Mathf.Round(w * 10f) / 10f, spec.LevelHeightCm, spec.InnerDepthCm },
                            zone = it.cold ? "cold" : "ambient", qty = n, layers = layers });
                    }
                }
                if (left > 0) unplaced.Add($"{it.name} {left}개");
            }
            start = lastUsed + 1;   // 다음 등급은 이 등급이 쓴 선반 뒤부터
        }

        string dir = Path.Combine(Application.dataPath, "StreamingAssets", "mock");
        File.WriteAllText(Path.Combine(dir, "items.json"), ItemsJson(items), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, "slotting.json"), SlottingJson(rows), new UTF8Encoding(false));
        AssetDatabase.Refresh();

        var sum = Metrics.SummarizeSlotting(rows, items, spec);
        Debug.Log($"[MockSlotting] SKU {sum.Skus} · 낱개 {sum.Units} · 선반 {sum.Shelves} · 칸 {rows.Count} · 부피 활용 {sum.VolumeUtil:P1} · " +
                  $"바닥 {sum.FloorUtil:P1} · 최대 {sum.MaxShelf} {sum.MaxShelfKg:0.#} kg · 단 초과 {sum.OverLevels} · 못 넣음 {(unplaced.Count == 0 ? "없음" : string.Join(", ", unplaced))}");
    }

    static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    static string B(bool v) => v ? "true" : "false";

    static string ItemsJson(List<ItemDto> items)
    {
        var sb = new StringBuilder("[\n");
        foreach (var i in items)
            sb.Append($"  {{ \"item_id\": \"{i.item_id}\", \"station\": \"inbound\", \"category\": {i.category}, \"irregular\": {B(i.irregular)}, " +
                      $"\"dims_cm\": [{F(i.dims_cm[0])}, {F(i.dims_cm[1])}, {F(i.dims_cm[2])}], \"weight_kg\": {F(i.weight_kg)}, " +
                      $"\"fragile\": {B(i.fragile)}, \"cold\": {B(i.cold)}, \"confidence\": {F(i.confidence)}, " +
                      $"\"name\": \"{i.name}\", \"grade\": \"{i.grade}\", \"qty\": {i.qty} }},\n");
        // 출고 확인 예시 (P8부터 쓰던 것, 진열 대상 아님)
        sb.Append("  { \"item_id\": \"P-001\", \"station\": \"outbound\", \"category\": 0, \"irregular\": false, \"dims_cm\": [50, 40, 30], " +
                  "\"weight_kg\": 8, \"fragile\": false, \"cold\": false, \"confidence\": 0.91 }\n]\n");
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
                      $"\"zone\": \"{s.zone}\", \"qty\": {s.qty}, \"layers\": {s.layers} }}{(k < rows.Count - 1 ? "," : "")}\n");
        }
        sb.Append("]\n");
        return sb.ToString();
    }
}
