using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 진열 JSON + 물품 JSON → 선반마다 놓인 낱개 상자 목록 (그리기용). 순수 C#.
///
/// 좌표: 랙 pivot(바닥 중심) 기준 랙 로컬, 단위 m. StorageController가 선반 행렬을 곱해 월드로 보낸다.
/// 한 단 안에서 칸은 cell 번호(C1, C2 …) 순서로 AGV가 드나드는 레인 쪽 끝부터 붙여 놓는다
/// (블록 안에서 선반은 옆·뒤가 다른 선반에 막혀 레인 쪽에서만 보이므로, C1이 보이게). 칸 안에서는
/// 바닥을 왼쪽 앞부터 x → z 순서로 채우고 다 차면 위층으로 (SlottingRules: 눕혀서, 마진·간격 포함 간격으로).
/// 상자 크기는 마진 없는 실제 물품 치수다.
/// </summary>
public class ShelfContents
{
    public struct Box
    {
        public Vector3 Center;    // 랙 로컬 m
        public Vector3 Size;      // m
        public string ItemId;
        public string Grade;      // "A" | "B" | "C" | null
    }

    readonly Dictionary<int, List<Box>> bySlot = new();
    readonly Dictionary<string, ItemDto> items = new();
    readonly Dictionary<string, List<int>> slotsOfItem = new();
    readonly Dictionary<int, string> bestGrade = new();

    public IEnumerable<int> Slots => bySlot.Keys;
    public int ShelfCount => bySlot.Count;

    public ShelfContents(IReadOnlyList<SlottingDto> slotting, IReadOnlyList<ItemDto> itemList, RackSpec spec)
    {
        if (itemList != null) foreach (var it in itemList) if (it?.item_id != null) items[it.item_id] = it;
        if (slotting == null) return;

        // 선반·단별로 묶고 cell 번호 순으로 정렬 → x 시작 위치를 누적
        var groups = new Dictionary<(int slot, int level), List<SlottingDto>>();
        foreach (var s in slotting)
        {
            int slot = StorageGrid.IndexOf(s?.shelf);
            int level = Metrics.LevelOfCell(s?.cell);
            if (slot < 0 || level < 1 || level > spec.Levels) continue;
            if (!groups.TryGetValue((slot, level), out var list)) groups[(slot, level)] = list = new List<SlottingDto>();
            list.Add(s);

            if (!slotsOfItem.TryGetValue(s.item_id, out var slots)) slotsOfItem[s.item_id] = slots = new List<int>();
            if (!slots.Contains(slot)) slots.Add(slot);
            string g = items.TryGetValue(s.item_id, out var item) ? item.grade : null;
            if (!bestGrade.TryGetValue(slot, out string old) || GradeRank(g) < GradeRank(old)) bestGrade[slot] = g;
        }

        foreach (var kv in groups)
        {
            kv.Value.Sort((a, b) => ColumnOf(a.cell).CompareTo(ColumnOf(b.cell)));
            Vector3 origin = spec.LevelOriginCm(kv.Key.level);   // 단 유효 공간 왼쪽 앞 바닥 (cm)
            float x = 0f;
            foreach (var s in kv.Value)
            {
                float cellW = s.cell_size_cm != null && s.cell_size_cm.Length >= 3 ? s.cell_size_cm[0] : 0f;
                if (items.TryGetValue(s.item_id, out ItemDto item) && SlottingRules.HasDims(item))
                    AddUnits(kv.Key.slot, item, s, origin + new Vector3(x, 0f, 0f), cellW, spec);
                x += cellW;
            }
        }
    }

    void AddUnits(int slot, ItemDto item, SlottingDto s, Vector3 cellOriginCm, float cellW, RackSpec spec)
    {
        float[] d = item.dims_cm;
        float px = SlottingRules.PitchX(d), pz = SlottingRules.PitchZ(d), py = d[2];
        int cols = Mathf.Max(1, SlottingRules.Cols(d, cellW));
        int rows = Mathf.Max(1, SlottingRules.Rows(d, spec));
        Vector3 size = new(d[0], d[2], d[1]);   // 눕힘: 긴 변 x, 짧은 변 y, 중간 변 z

        if (!bySlot.TryGetValue(slot, out var list)) bySlot[slot] = list = new List<Box>();
        for (int k = 0; k < s.Qty; k++)
        {
            int perLayer = cols * rows;
            int layer = k / perLayer, w = k % perLayer;
            int c = w % cols, r = w / cols;
            // 간격 칸 가운데에 상자를 놓는다 (앞쪽부터)
            Vector3 centerCm = cellOriginCm + new Vector3((c + 0.5f) * px, layer * py + py / 2f, (r + 0.5f) * pz);
            if (FromPlusX(slot)) centerCm.x = -centerCm.x;   // 레인이 랙 로컬 +x 쪽이면 좌우를 뒤집어 레인 쪽부터
            list.Add(new Box { Center = Units.CmToM(centerCm), Size = Units.CmToM(size), ItemId = item.item_id, Grade = item.grade });
        }
    }

    public IReadOnlyList<Box> BoxesOf(int slot) => bySlot.TryGetValue(slot, out var l) ? l : (IReadOnlyList<Box>)System.Array.Empty<Box>();

    /// <summary>이 SKU가 들어 있는 선반 칸들 (진열 JSON 순서)</summary>
    public IReadOnlyList<int> SlotsOf(string itemId) => itemId != null && slotsOfItem.TryGetValue(itemId, out var l) ? l : (IReadOnlyList<int>)System.Array.Empty<int>();

    /// <summary>선반에 든 물품 중 가장 높은 등급 (A가 가장 높음). 빈 선반은 null</summary>
    public string GradeOf(int slot) => bestGrade.TryGetValue(slot, out string g) ? g : null;

    public ItemDto Item(string id) => id != null && items.TryGetValue(id, out var it) ? it : null;

    /// <summary>
    /// 레인이 랙 로컬 +x 끝에 있는가. 랙 로컬 +x는 RackRotation(Y 90°)으로 월드 −z가 된다
    /// → 레인이 선반보다 −z(앞)에 있는 앞줄 선반이면 true
    /// </summary>
    static bool FromPlusX(int slot)
    {
        Vector3 plusX = StorageGrid.RackRotation * Vector3.right;
        return Vector3.Dot(plusX, Vector3.forward * (StorageGrid.AccessLaneZ(slot) - StorageGrid.SlotCenter(slot).z)) > 0f;
    }

    static int GradeRank(string g) => g == "A" ? 0 : g == "B" ? 1 : g == "C" ? 2 : 3;

    /// <summary>"L2-C3" → 3. 형식이 다르면 0</summary>
    public static int ColumnOf(string cell)
    {
        int c = cell != null ? cell.IndexOf("-C", System.StringComparison.Ordinal) : -1;
        return c >= 0 && int.TryParse(cell.Substring(c + 2), out int n) ? n : 0;
    }
}
