using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 진열 JSON + 물품 JSON → 선반마다 놓인 낱개 상자 목록 (그리기용). 순수 C#.
///
/// 좌표: 랙 pivot(바닥 중심) 기준 랙 로컬, 단위 m. StorageController가 선반 행렬을 곱해 월드로 보낸다.
/// 양면 선반: 면(A/B)·단마다 칸을 cell 번호(C1, C2 …) 순서로 그 면을 마주 본 사람 기준 왼쪽부터 붙여 놓는다.
/// 칸 안에서는 바닥을 왼쪽 앞부터 x → z 순서로 채우고 다 차면 위층으로 (SlottingRules: 눕히거나 액체는 세워서, 마진·간격 포함).
/// 면 기준 좌표를 RackSpec.FaceToRackCm으로 랙 로컬로 옮긴다 (B면은 Y 180°). 상자 크기는 마진 없는 실제 물품 치수다.
/// </summary>
public class ShelfContents
{
    public struct Box
    {
        public Vector3 Center;    // 랙 로컬 m
        public Vector3 Size;      // m
        public string ItemId;
        public string Grade;      // "A" | "B" | "C" | null
        public int Face;          // 0 = A, 1 = B
    }

    readonly Dictionary<int, List<Box>> bySlot = new();
    readonly Dictionary<string, ItemDto> items = new();
    readonly Dictionary<string, List<int>> slotsOfItem = new();
    readonly Dictionary<(int slot, string item), int> facesOfItem = new();   // 비트: 1 = A, 2 = B
    readonly Dictionary<int, string> bestGrade = new();

    public IEnumerable<int> Slots => bySlot.Keys;
    public int ShelfCount => bySlot.Count;

    /// <summary>이 내용물이 속한 구역 (선반 번호는 이 구역 기준, 다른 구역 선반 줄은 건너뜀)</summary>
    public GridZone Zone { get; }

    public ShelfContents(IReadOnlyList<SlottingDto> slotting, IReadOnlyList<ItemDto> itemList, RackSpec spec, GridZone zone = null)
    {
        Zone = zone ?? StorageGrid.Ambient;
        if (itemList != null) foreach (var it in itemList) if (it?.item_id != null) items[it.item_id] = it;
        if (slotting == null) return;

        // 선반·면·단별로 묶고 cell 번호 순으로 정렬 → x 시작 위치를 누적
        var groups = new Dictionary<(int slot, int face, int level), List<SlottingDto>>();
        foreach (var s in slotting)
        {
            int slot = Zone.IndexOf(s?.shelf);
            int level = Metrics.LevelOfCell(s?.cell);
            if (slot < 0 || level < 1 || level > spec.Levels) continue;
            var key = (slot, s.Face, level);
            if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<SlottingDto>();
            list.Add(s);

            if (!slotsOfItem.TryGetValue(s.item_id, out var slots)) slotsOfItem[s.item_id] = slots = new List<int>();
            if (!slots.Contains(slot)) slots.Add(slot);
            facesOfItem.TryGetValue((slot, s.item_id), out int bits);
            facesOfItem[(slot, s.item_id)] = bits | (1 << s.Face);
            string g = items.TryGetValue(s.item_id, out var item) ? item.grade : null;
            if (!bestGrade.TryGetValue(slot, out string old) || GradeRank(g) < GradeRank(old)) bestGrade[slot] = g;
        }

        foreach (var kv in groups)
        {
            kv.Value.Sort((a, b) => ColumnOf(a.cell).CompareTo(ColumnOf(b.cell)));
            float x = 0f;
            foreach (var s in kv.Value)
            {
                float cellW = s.cell_size_cm != null && s.cell_size_cm.Length >= 3 ? s.cell_size_cm[0] : 0f;
                if (items.TryGetValue(s.item_id, out ItemDto item) && SlottingRules.HasDims(item))
                    AddUnits(kv.Key.slot, kv.Key.face, kv.Key.level, item, s, x, cellW, spec);
                x += cellW;
            }
        }
    }

    void AddUnits(int slot, int face, int level, ItemDto item, SlottingDto s, float cellX, float cellW, RackSpec spec)
    {
        Vector3 size = SlottingRules.PlacedSize(item);   // 면 기준 (x, y, z)
        float px = SlottingRules.PitchX(item), pz = SlottingRules.PitchZ(item), py = size.y;
        int cols = Mathf.Max(1, SlottingRules.Cols(item, cellW));
        int rows = Mathf.Max(1, SlottingRules.Rows(item, spec));

        if (!bySlot.TryGetValue(slot, out var list)) bySlot[slot] = list = new List<Box>();
        for (int k = 0; k < s.Qty; k++)
        {
            int perLayer = cols * rows;
            int layer = k / perLayer, w = k % perLayer;
            int c = w % cols, r = w / cols;
            // 간격 칸 가운데에 상자를 놓는다 (앞쪽부터)
            Vector3 faceCm = new(cellX + (c + 0.5f) * px, layer * py + py / 2f, (r + 0.5f) * pz);
            Vector3 centerCm = spec.FaceToRackCm(level, face, faceCm);
            // B면은 180° 돌아 있지만 상자는 직육면체라 x·z 크기가 그대로다
            list.Add(new Box { Center = Units.CmToM(centerCm), Size = Units.CmToM(size), ItemId = item.item_id, Grade = item.grade, Face = face });
        }
    }

    public IReadOnlyList<Box> BoxesOf(int slot) => bySlot.TryGetValue(slot, out var l) ? l : (IReadOnlyList<Box>)System.Array.Empty<Box>();

    /// <summary>이 SKU가 들어 있는 선반 칸들 (진열 JSON 순서)</summary>
    public IReadOnlyList<int> SlotsOf(string itemId) => itemId != null && slotsOfItem.TryGetValue(itemId, out var l) ? l : (IReadOnlyList<int>)System.Array.Empty<int>();

    /// <summary>선반에 든 물품 중 가장 높은 등급 (A가 가장 높음). 빈 선반은 null</summary>
    public string GradeOf(int slot) => bestGrade.TryGetValue(slot, out string g) ? g : null;

    public ItemDto Item(string id) => id != null && items.TryGetValue(id, out var it) ? it : null;

    /// <summary>이 선반에서 SKU가 든 면: 0 = A, 1 = B, A·B 둘 다면 레인 쪽 면, 없으면 -1</summary>
    public int FaceOf(int slot, string itemId)
    {
        if (itemId == null || !facesOfItem.TryGetValue((slot, itemId), out int bits)) return -1;
        return bits == 3 ? Zone.LaneFace(slot) : bits == 2 ? 1 : 0;
    }

    /// <summary>이 선반의 B면에만 물품이 있는가 (스테이션에서 돌려 보여 줄지 정할 때)</summary>
    public bool OnlyFaceB(int slot)
    {
        bool a = false, b = false;
        foreach (var box in BoxesOf(slot)) { if (box.Face == 0) a = true; else b = true; }
        return b && !a;
    }

    static int GradeRank(string g) => g == "A" ? 0 : g == "B" ? 1 : g == "C" ? 2 : 3;

    /// <summary>"L2-C3" → 3. 형식이 다르면 0</summary>
    public static int ColumnOf(string cell)
    {
        int c = cell != null ? cell.IndexOf("-C", System.StringComparison.Ordinal) : -1;
        return c >= 0 && int.TryParse(cell.Substring(c + 2), out int n) ? n : 0;
    }
}
