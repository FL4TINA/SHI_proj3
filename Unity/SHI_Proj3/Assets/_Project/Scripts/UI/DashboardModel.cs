using System.Collections.Generic;
using System.Threading.Tasks;

/// <summary>
/// 대시보드에 보일 숫자·문장을 만드는 순수 C# 클래스 (MonoBehaviour 아님 → 씬 없이 테스트 가능).
/// 화면(UI Toolkit)은 여기서 받은 Card / Row를 그리기만 한다. 계산은 전부 Metrics에 맡긴다.
///
/// 흐름: LoadAsync(IDataSource)로 JSON 4종 중 물품·진열·포장을 읽어 두고,
///       적재 진행 상황은 매번 LoadingSnapshot으로 받아 카드를 다시 만든다.
/// </summary>
public class DashboardModel
{
    public enum Level { Normal, Warn, Bad }

    /// <summary>지표 카드 하나: 제목 / 큰 숫자 / 작은 설명 / 색 단계</summary>
    public readonly struct Card
    {
        public readonly string Title, Value, Sub;
        public readonly Level Level;
        public Card(string title, string value, string sub, Level level = Level.Normal)
        { Title = title; Value = value; Sub = sub; Level = level; }
    }

    /// <summary>단계 패널의 데이터 한 줄</summary>
    public readonly struct Row
    {
        public readonly string Text;
        public readonly Level Level;
        public Row(string text, Level level = Level.Normal) { Text = text; Level = level; }
    }

    /// <summary>적재 재생 상태 (LoadingPlayer에서 읽어 넘긴다. 모델이 MonoBehaviour를 직접 알지 않게)</summary>
    public readonly struct LoadingSnapshot
    {
        public readonly LoadingPlanDto Plan;
        public readonly int Placed, Total, Overlaps, OutOfBounds;
        public readonly float Fill, PlannedFill;
        public LoadingSnapshot(LoadingPlanDto plan, int placed, int total, float fill, float plannedFill, int overlaps, int outOfBounds)
        { Plan = plan; Placed = placed; Total = total; Fill = fill; PlannedFill = plannedFill; Overlaps = overlaps; OutOfBounds = outOfBounds; }
        public int Failures => Overlaps + OutOfBounds;
    }

    /// <summary>보관 구역 하나의 지금 상태 (Dashboard가 StorageController에서 채움)</summary>
    public sealed class ZoneStatus
    {
        public string Name, Label;   // "cold", "냉동"
        public int Agvs, Outside, Slots;
        public readonly List<string> AgvLines = new();
    }

    /// <summary>구역들 지금 상태 (없으면 빈 목록)</summary>
    public List<ZoneStatus> Zones { get; } = new();
    public int ZoneExits { get { int n = 0; foreach (var z in Zones) n += z.Outside; return n; } }

    public ItemDto[] Inbound { get; private set; } = new ItemDto[0];
    public ItemDto[] Outbound { get; private set; } = new ItemDto[0];
    public SlottingDto[] Slotting { get; private set; } = new SlottingDto[0];
    public PackingDto[] Packing { get; private set; } = new PackingDto[0];
    public bool Loaded { get; private set; }

    public async Task LoadAsync(IDataSource source)
    {
        // 네 파일은 서로 기다릴 필요가 없어서 한꺼번에 요청하고 다 올 때까지 기다린다
        var inbound = source.GetItems("inbound");
        var outbound = source.GetItems("outbound");
        var slotting = source.GetSlotting();
        var packing = source.GetPacking();
        await Task.WhenAll(inbound, outbound, slotting, packing);

        Inbound = inbound.Result ?? Inbound;
        Outbound = outbound.Result ?? Outbound;
        Slotting = slotting.Result ?? Slotting;
        Packing = packing.Result ?? Packing;
        Loaded = true;
    }

    /// <summary>진열 칸 활용률은 입고·출고 물품 모두에서 치수를 찾는다</summary>
    List<ItemDto> AllItems()
    {
        var all = new List<ItemDto>(Inbound);
        all.AddRange(Outbound);
        return all;
    }

    // ───────────── 지표 카드 ─────────────

    public Card[] BuildCards(in LoadingSnapshot load)
    {
        int lowConf = Metrics.CountLowConfidence(Inbound);
        float shelfUse = Metrics.ShelfCellUtilization(Slotting, AllItems(), out int cells);
        int overPacked = Metrics.CountOverPacked(Packing);

        return new[]
        {
            new Card("입고 검수", $"{Inbound.Length}건",
                lowConf > 0 ? $"확신도 경고 {lowConf}건" : "경고 없음",
                lowConf > 0 ? Level.Warn : Level.Normal),
            new Card("선반 칸 사용률", Percent(shelfUse), $"칸 {cells}개 기준"),
            new Card("상자 채움률", Percent(Metrics.AveragePackingFill(Packing)),
                overPacked > 0 ? $"과대포장 {overPacked}건" : $"주문 {Packing.Length}건",
                overPacked > 0 ? Level.Warn : Level.Normal),
            new Card("롤테이너 적재율", Percent(load.Fill),
                load.Plan == null ? "계획 불러오는 중" : $"상자 {load.Placed} / {load.Total} · 계획 {Percent(load.PlannedFill)}"),
            new Card("배치 실패", $"{load.Failures}건",
                load.Failures > 0 ? $"겹침 {load.Overlaps} · 밖 {load.OutOfBounds}" : "겹침·삐져나옴 없음",
                load.Failures > 0 ? Level.Bad : Level.Normal),
            new Card("구역 이탈", $"{ZoneExits}건", ZoneSub(), ZoneExits > 0 ? Level.Bad : Level.Normal),
        };
    }

    /// <summary>"상온 AGV 8 · 냉동 AGV 2" (구역마다 AGV 수)</summary>
    string ZoneSub()
    {
        if (Zones.Count == 0) return "보관 구역 없음";
        var parts = new List<string>();
        foreach (var z in Zones) parts.Add($"{z.Label} AGV {z.Agvs}");
        return string.Join(" · ", parts);
    }

    // ───────────── 단계 패널의 데이터 줄 ─────────────

    /// <summary>stageNumber = 1~8 (CenterLayout.Stages의 Number)</summary>
    public List<Row> StageRows(int stageNumber, in LoadingSnapshot load)
    {
        var rows = new List<Row>();
        switch (stageNumber)
        {
            case 1:
                foreach (var it in Inbound) rows.Add(ItemRow(it));
                break;

            case 2:
            {
                var items = AllItems();
                foreach (var s in Slotting)
                {
                    float use = Metrics.ShelfCellUtilization(new[] { s }, items, out int m);
                    string tail = m > 0 ? $"활용 {Percent(use)}" : "물품 치수 없음";
                    rows.Add(new Row($"{Short(s.item_id)} → {s.shelf} {s.cell} ({Dims(s.cell_size_cm)}) · {Zone(s.zone)} · {tail}"));
                }
                break;
            }

            case 3:
                rows.Add(new Row($"선반 칸 {Slotting.Length}개에 진열됨"));
                rows.Add(new Row($"주문 {Packing.Length}건 집품 대기"));
                break;

            case 4:
                foreach (var p in Packing)
                {
                    bool over = Metrics.IsOverPacked(p);
                    rows.Add(new Row($"{p.order_id} · 물품 {p.items.Length}개 → {p.box} ({Dims(p.box_size_cm)}) · 채움 {Percent(p.fill_ratio)}{(over ? " · 과대포장" : "")}",
                        over ? Level.Warn : Level.Normal));
                }
                break;

            case 5:
                foreach (var it in Outbound) rows.Add(ItemRow(it));
                break;

            case 6:
                if (load.Plan == null) { rows.Add(new Row("적재 계획 불러오는 중")); break; }
                rows.Add(new Row($"{load.Plan.container} · {load.Plan.robot} · 내부 {Dims(load.Plan.container_inner_cm)}"));
                rows.Add(new Row($"상자 {load.Placed} / {load.Total} · 적재율 {Percent(load.Fill)} (계획 {Percent(load.PlannedFill)})"));
                if (load.Failures > 0) rows.Add(new Row($"배치 실패 {load.Failures}건 (겹침 {load.Overlaps} · 밖 {load.OutOfBounds})", Level.Bad));
                break;

            case 7:
                foreach (var it in Inbound)
                    if (it.IsLowConfidence) rows.Add(new Row($"확신도 경고: {Short(it.item_id)} ({Percent(it.confidence)}) → 재검수", Level.Warn));
                foreach (var p in Packing)
                    if (p.fill_ratio < Metrics.OverPackFillThreshold) rows.Add(new Row($"과대포장: {p.order_id} ({Percent(p.fill_ratio)}) → 상자 재선택", Level.Warn));
                if (load.Failures > 0) rows.Add(new Row($"적재 배치 실패 {load.Failures}건 → 계획 재계산", Level.Bad));
                foreach (var z in Zones)
                    if (z.Outside > 0) rows.Add(new Row($"구역 이탈: {z.Label} 구역 밖 AGV·선반 {z.Outside}개 → 경로 확인", Level.Bad));
                if (rows.Count == 0) rows.Add(new Row("처리할 예외 없음"));
                break;

            case 8:
            {
                ZoneStatus cold = Zones.Find(z => z.Name == "cold");
                if (cold != null)
                {
                    rows.Add(new Row($"냉동 선반 {cold.Slots}칸 · AGV {cold.Agvs}대 · 구역 밖 {cold.Outside}개",
                        cold.Outside > 0 ? Level.Bad : Level.Normal));
                    foreach (var line in cold.AgvLines) rows.Add(new Row(line));
                }
                int coldSkus = 0;
                foreach (var it in Inbound) if (it.cold) coldSkus++;
                int coldCells = 0;
                foreach (var sl in Slotting) if (sl.zone == "cold") coldCells++;
                rows.Add(new Row($"냉동 SKU {coldSkus}종 · 진열 칸 {coldCells}개"));
                foreach (var p in Packing)
                {
                    if (!p.IsCold) continue;
                    bool over = Metrics.IsOverPacked(p);
                    rows.Add(new Row($"{p.ParcelId} · 물품 {p.items.Length}개 → 보냉 {p.box} ({Dims(p.box_size_cm)}) · 채움 {Percent(p.fill_ratio)}{(over ? " · 과대포장" : "")}",
                        over ? Level.Warn : Level.Normal));
                }
                break;
            }
        }
        if (rows.Count == 0) rows.Add(new Row("데이터 없음"));
        return rows;
    }

    /// <summary>확신도 경고(0.6 미만) 입고 물품, 확신도 낮은 순 (입고 검수 카드를 누르면 펼치는 목록)</summary>
    public List<Row> LowConfidenceRows()
    {
        var low = new List<ItemDto>();
        foreach (var it in Inbound) if (it.IsLowConfidence) low.Add(it);
        low.Sort((a, b) => a.confidence.CompareTo(b.confidence));
        var rows = new List<Row>();
        foreach (var it in low)
        {
            string name = string.IsNullOrEmpty(it.name) ? Short(it.item_id) : it.name;
            rows.Add(new Row($"{Percent(it.confidence)} · {name} · {Dims(it.dims_cm)} · {it.weight_kg:0.0} kg{(it.irregular ? " · 비정형" : "")} → 재검수",
                it.confidence < 0.4f ? Level.Bad : Level.Warn));
        }
        return rows;
    }

    static Row ItemRow(ItemDto it)
    {
        var tags = new List<string>();
        if (it.irregular) tags.Add("비정형");
        if (it.fragile) tags.Add("파손주의");
        if (it.cold) tags.Add("냉동");
        string tagText = tags.Count > 0 ? " · " + string.Join("·", tags) : "";
        return new Row($"{Short(it.item_id)} · {Dims(it.dims_cm)} · {it.weight_kg:0.0} kg · 확신도 {Percent(it.confidence)}{tagText}",
            it.IsLowConfidence ? Level.Warn : Level.Normal);
    }

    // ───────────── 표시 형식 ─────────────

    public static string Percent(float ratio) => $"{ratio * 100f:0.#} %";

    static string Dims(float[] d) => d == null || d.Length < 3 ? "?" : $"{d[0]:0.#}×{d[1]:0.#}×{d[2]:0.#} cm";

    /// <summary>바코드 13자리는 끝 4자리만 (좁은 패널에서 줄이 넘치지 않게)</summary>
    static string Short(string id) => id != null && id.Length > 8 ? "…" + id.Substring(id.Length - 4) : id;

    static string Zone(string zone) => zone == "cold" ? "냉동" : zone == "ambient" ? "상온" : zone;
}
