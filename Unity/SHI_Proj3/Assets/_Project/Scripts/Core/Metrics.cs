using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 지표 계산은 여기서만 한다 (CLAUDE.md 코드 구조 원칙 3). 대시보드와 게임 정산이 같은 함수를 쓴다.
/// 순수 계산(MonoBehaviour 아님) → Unity 씬 없이 테스트 가능.
/// 모든 값은 JSON 단위 그대로 cm. m 변환을 거치지 않으므로 부동소수 오차가 덜 끼어든다.
/// </summary>
public static class Metrics
{
    /// <summary>
    /// 겹침·삐져나옴 판정 허용 오차 (cm).
    /// 상자끼리 면이 딱 맞닿은 경우(P-001 x 0~50, P-002 x 50~100)는 겹침이 아니다.
    /// float 계산에서 50.0000x 같은 값이 나와도 겹침으로 잡히지 않게 여유를 둔다.
    /// </summary>
    public const float EpsilonCm = 0.01f;

    /// <summary>롤테이너 좌표계에서의 상자 하나 (축 정렬 직육면체, cm)</summary>
    public readonly struct BoxCm
    {
        public readonly string Id;
        public readonly Vector3 Min;
        public readonly Vector3 Max;

        public BoxCm(string id, Vector3 min, Vector3 size)
        {
            Id = id;
            Min = min;
            Max = min + size;
        }

        public float Volume => (Max.x - Min.x) * (Max.y - Min.y) * (Max.z - Min.z);
    }

    /// <summary>배치 하나 → 직육면체. 치수 해석(rot_deg 포함)은 BoxGeometry를 그대로 쓴다</summary>
    public static BoxCm ToBox(PlacementDto p)
        => new(p.parcel, Units.ToVector3(p.pos_cm), BoxGeometry.SizeCm(p.dims_cm, p.rot_deg));

    /// <summary>
    /// 서로 겹치는 상자 쌍 목록. 비어 있으면 정상.
    /// 두 직육면체는 x, y, z 세 축 "모두"에서 구간이 겹칠 때만 겹친다 (한 축이라도 떨어져 있으면 안 겹침).
    /// n개면 n(n-1)/2 쌍 검사 (12개 → 66쌍). 롤테이너 하나 분량이라 이 정도면 충분히 빠르다.
    /// </summary>
    public static List<(string a, string b)> FindOverlaps(IReadOnlyList<PlacementDto> placements, float eps = EpsilonCm)
    {
        var result = new List<(string, string)>();
        var boxes = new BoxCm[placements.Count];
        for (int i = 0; i < boxes.Length; i++) boxes[i] = ToBox(placements[i]);

        for (int i = 0; i < boxes.Length; i++)
            for (int j = i + 1; j < boxes.Length; j++)
                if (Overlaps(boxes[i], boxes[j], eps))
                    result.Add((boxes[i].Id, boxes[j].Id));
        return result;
    }

    /// <summary>두 상자가 eps보다 깊이 파고들면 true. 맞닿기만 한 것은 false</summary>
    public static bool Overlaps(in BoxCm a, in BoxCm b, float eps = EpsilonCm)
    {
        return a.Min.x < b.Max.x - eps && b.Min.x < a.Max.x - eps
            && a.Min.y < b.Max.y - eps && b.Min.y < a.Max.y - eps
            && a.Min.z < b.Max.z - eps && b.Min.z < a.Max.z - eps;
    }

    /// <summary>롤테이너 내부(0 ~ innerCm) 밖으로 삐져나온 상자 id 목록. 비어 있으면 정상</summary>
    public static List<string> FindOutOfBounds(IReadOnlyList<PlacementDto> placements, Vector3 innerCm, float eps = EpsilonCm)
    {
        var result = new List<string>();
        foreach (var p in placements)
        {
            BoxCm b = ToBox(p);
            bool inside = b.Min.x >= -eps && b.Min.y >= -eps && b.Min.z >= -eps
                       && b.Max.x <= innerCm.x + eps && b.Max.y <= innerCm.y + eps && b.Max.z <= innerCm.z + eps;
            if (!inside) result.Add(b.Id);
        }
        return result;
    }

    /// <summary>롤테이너 적재율 = 상자 부피 합 / 내부 부피 (0~1). 겹침이 있으면 실제보다 크게 나오니 FindOverlaps와 같이 본다</summary>
    public static float FillRatio(IReadOnlyList<PlacementDto> placements, Vector3 innerCm)
    {
        float inner = innerCm.x * innerCm.y * innerCm.z;
        if (inner <= 0f) return 0f;

        float sum = 0f;
        foreach (var p in placements) sum += ToBox(p).Volume;
        return sum / inner;
    }

    // ───────────── P7: 지지 관계 · 안정성 예측 · 무게 규칙 (물리 없이 계획만으로 계산) ─────────────

    /// <summary>
    /// 위 상자 밑면과 아래 상자 윗면이 "같은 높이"로 보는 허용 오차 (cm).
    /// 계획 좌표가 30.0 / 30.000002 처럼 어긋나도 맞닿은 것으로 본다. 0.5 cm 이상 떠 있으면 받치지 않는 것.
    /// </summary>
    public const float ContactToleranceCm = 0.5f;

    // TODO(팀 확정) 밑면의 몇 % 이상이 받쳐져야 "안정"인가. 50 % 미만이면 무게중심이 안에 있어도 불안정으로 본다
    public const float MinSupportRatio = 0.5f;

    // TODO(팀 확정) 위 상자가 아래 상자보다 이만큼(kg) 넘게 무거우면 위반. 0이면 조금이라도 무거우면 위반
    public const float HeavyOnLightToleranceKg = 0f;

    /// <summary>위 상자 하나가 아래 상자(또는 바닥) 하나에 얹힌 관계. lower가 null이면 롤테이너 바닥</summary>
    public readonly struct Support
    {
        public readonly int Upper;       // placements 인덱스
        public readonly int Lower;       // placements 인덱스, 바닥이면 -1
        public readonly Rect Contact;    // 맞닿은 면 (x, z 평면, cm)

        public Support(int upper, int lower, Rect contact)
        {
            Upper = upper;
            Lower = lower;
            Contact = contact;
        }

        public bool IsFloor => Lower < 0;
        public float Area => Contact.width * Contact.height;
    }

    /// <summary>
    /// 모든 "받침" 관계. 위 상자 밑면 높이 == 아래 상자 윗면 높이(±허용 오차)이고, 위에서 볼 때(x·z) 면이 겹치면 받친다.
    /// 밑면 높이가 0이면 롤테이너 바닥이 받친다 (바닥 전체가 받침면)
    /// </summary>
    public static List<Support> FindSupports(IReadOnlyList<PlacementDto> placements, float tolCm = ContactToleranceCm)
    {
        var boxes = new BoxCm[placements.Count];
        for (int i = 0; i < boxes.Length; i++) boxes[i] = ToBox(placements[i]);

        var result = new List<Support>();
        for (int u = 0; u < boxes.Length; u++)
        {
            BoxCm up = boxes[u];
            if (up.Min.y <= tolCm)
            {
                result.Add(new Support(u, -1, Footprint(up)));
                continue;
            }
            for (int l = 0; l < boxes.Length; l++)
            {
                if (l == u) continue;
                BoxCm low = boxes[l];
                if (Mathf.Abs(up.Min.y - low.Max.y) > tolCm) continue;
                if (TryIntersect(Footprint(up), Footprint(low), out Rect contact))
                    result.Add(new Support(u, l, contact));
            }
        }
        return result;
    }

    /// <summary>상자를 위에서 본 사각형 (x → Rect.x, z → Rect.y)</summary>
    static Rect Footprint(in BoxCm b) => Rect.MinMaxRect(b.Min.x, b.Min.z, b.Max.x, b.Max.z);

    static bool TryIntersect(Rect a, Rect b, out Rect r)
    {
        float xMin = Mathf.Max(a.xMin, b.xMin), xMax = Mathf.Min(a.xMax, b.xMax);
        float yMin = Mathf.Max(a.yMin, b.yMin), yMax = Mathf.Min(a.yMax, b.yMax);
        r = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        return xMax - xMin > EpsilonCm && yMax - yMin > EpsilonCm;   // 모서리만 닿은 것은 받침 아님
    }

    /// <summary>상자별 지지율 = 받쳐진 밑면 넓이 / 밑면 넓이 (0~1). 바닥에 놓이면 1</summary>
    public static float[] SupportRatios(IReadOnlyList<PlacementDto> placements, List<Support> supports = null)
    {
        supports ??= FindSupports(placements);
        var ratios = new float[placements.Count];
        foreach (var s in supports)
        {
            BoxCm up = ToBox(placements[s.Upper]);
            float bottom = (up.Max.x - up.Min.x) * (up.Max.z - up.Min.z);
            if (bottom > 0f) ratios[s.Upper] += s.Area / bottom;
        }
        for (int i = 0; i < ratios.Length; i++) ratios[i] = Mathf.Min(ratios[i], 1f);   // 아래 상자끼리 겹친 계획이면 1을 넘을 수 있음
        return ratios;
    }

    /// <summary>
    /// 계획만 보고 "무너질 것"으로 예측되는 상자 id. 둘 중 하나라도 해당하면 불안정:
    ///   1) 지지율 &lt; minRatio
    ///   2) 무게중심(상자 중심)을 위에서 내려 봤을 때 받침면 밖
    ///      받침면 = 맞닿은 사각형들을 모두 감싸는 사각형 (실제 받침 다각형보다 약간 넓다 → 관대한 근사)
    /// 연쇄 붕괴(아래 상자가 무너져 위 상자도 무너짐)는 세지 않는다. 그건 물리 시뮬레이션(StackChecker)이 본다
    /// </summary>
    public static List<string> FindUnsupported(IReadOnlyList<PlacementDto> placements, float minRatio = MinSupportRatio)
    {
        var supports = FindSupports(placements);
        float[] ratios = SupportRatios(placements, supports);

        var result = new List<string>();
        for (int i = 0; i < placements.Count; i++)
        {
            BoxCm b = ToBox(placements[i]);
            Vector2 com = new((b.Min.x + b.Max.x) * 0.5f, (b.Min.z + b.Max.z) * 0.5f);

            bool any = false;
            Rect hull = default;
            foreach (var s in supports)
            {
                if (s.Upper != i) continue;
                hull = any ? Rect.MinMaxRect(Mathf.Min(hull.xMin, s.Contact.xMin), Mathf.Min(hull.yMin, s.Contact.yMin),
                                             Mathf.Max(hull.xMax, s.Contact.xMax), Mathf.Max(hull.yMax, s.Contact.yMax))
                           : s.Contact;
                any = true;
            }

            bool comInside = any && com.x >= hull.xMin - EpsilonCm && com.x <= hull.xMax + EpsilonCm
                                 && com.y >= hull.yMin - EpsilonCm && com.y <= hull.yMax + EpsilonCm;
            if (ratios[i] < minRatio || !comInside) result.Add(placements[i].parcel);
        }
        return result;
    }

    /// <summary>
    /// 연쇄 붕괴까지 포함한 위험 상자 id. FindUnsupported(직접 불안정)에서 시작해서,
    /// 위험 상자 위에 (조금이라도) 얹힌 상자를 위쪽으로 따라가며 모두 위험으로 본다.
    /// 아래가 무너지면 위도 같이 무너진다는 보수적인 가정 (실제로는 다른 받침 덕에 버티는 경우도 있다)
    /// </summary>
    public static List<string> FindAtRisk(IReadOnlyList<PlacementDto> placements, float minRatio = MinSupportRatio)
    {
        var supports = FindSupports(placements);
        var direct = new HashSet<string>(FindUnsupported(placements, minRatio));
        var risk = new bool[placements.Count];
        var queue = new Queue<int>();
        for (int i = 0; i < placements.Count; i++)
            if (direct.Contains(placements[i].parcel)) { risk[i] = true; queue.Enqueue(i); }

        while (queue.Count > 0)
        {
            int low = queue.Dequeue();
            foreach (var s in supports)
                if (s.Lower == low && !risk[s.Upper])
                {
                    risk[s.Upper] = true;
                    queue.Enqueue(s.Upper);
                }
        }

        var result = new List<string>();
        for (int i = 0; i < placements.Count; i++) if (risk[i]) result.Add(placements[i].parcel);
        return result;
    }

    /// <summary>무거운 상자가 가벼운 상자 위에 바로 얹힌 쌍 (upper = 무거운 위 상자, lower = 가벼운 아래 상자)</summary>
    public static List<(string upper, string lower)> FindHeavyOnLight(IReadOnlyList<PlacementDto> placements,
        float toleranceKg = HeavyOnLightToleranceKg)
    {
        var result = new List<(string, string)>();
        foreach (var s in FindSupports(placements))
        {
            if (s.IsFloor) continue;
            PlacementDto up = placements[s.Upper], low = placements[s.Lower];
            if (up.weight_kg > low.weight_kg + toleranceKg) result.Add((up.parcel, low.parcel));
        }
        return result;
    }

    /// <summary>파손주의 상자 위에 다른 상자가 얹힌 쌍 (fragile = 깔린 파손주의 상자, upper = 얹힌 상자)</summary>
    public static List<(string fragile, string upper)> FindLoadedFragile(IReadOnlyList<PlacementDto> placements)
    {
        var result = new List<(string, string)>();
        foreach (var s in FindSupports(placements))
        {
            if (s.IsFloor) continue;
            PlacementDto low = placements[s.Lower];
            if (low.fragile) result.Add((low.parcel, placements[s.Upper].parcel));
        }
        return result;
    }

    // ───────────── P8: 진열·포장 지표 (대시보드 카드, 게임 정산 공통) ─────────────

    // TODO(팀 확정) 상자 채움률이 이 값 미만이면 과대포장 (= 빈 공간 50 % 초과, CLAUDE.md 2단계 정산 규칙)
    public const float OverPackFillThreshold = 0.5f;

    public static bool IsOverPacked(PackingDto p) => p != null && p.fill_ratio < OverPackFillThreshold;

    /// <summary>포장 상자 채움률 = 물품 부피 합 / 상자 부피 (0~1)</summary>
    public static float PackFillRatio(IReadOnlyList<float[]> itemDims, float[] box)
    {
        float sum = 0f;
        foreach (var d in itemDims) sum += d[0] * d[1] * d[2];
        return sum / (box[0] * box[1] * box[2]);
    }

    /// <summary>예측 치수와 실제 치수가 가장 많이 다른 변의 차이 (cm)</summary>
    public static float WorstDimErrorCm(float[] predicted, float[] actual)
    {
        float worst = 0f;
        for (int k = 0; k < 3; k++) worst = Mathf.Max(worst, Mathf.Abs(predicted[k] - actual[k]));
        return worst;
    }

    /// <summary>물품 치수(외접 직육면체) 부피 cm³. 비정형 물품도 외접 상자로 본다</summary>
    public static float ItemVolume(ItemDto item)
    {
        if (item?.dims_cm == null || item.dims_cm.Length < 3) return 0f;
        return item.dims_cm[0] * item.dims_cm[1] * item.dims_cm[2];
    }

    /// <summary>
    /// 선반 칸 용적 활용률 = 진열된 물품 부피 합 / 그 칸들 부피 합 (0~1, 부피 가중 평균).
    /// 칸마다 비율을 내서 평균하면 작은 칸 하나가 전체를 흔들어서, 부피 합끼리 나눈다.
    /// items에 없는 item_id(아직 검수 전)는 건너뛴다. matched = 계산에 들어간 칸 수
    /// </summary>
    public static float ShelfCellUtilization(IReadOnlyList<SlottingDto> slotting, IReadOnlyList<ItemDto> items, out int matched)
    {
        var byId = new Dictionary<string, ItemDto>();
        foreach (var it in items) if (it?.item_id != null) byId[it.item_id] = it;

        float itemSum = 0f, cellSum = 0f;
        matched = 0;
        foreach (var s in slotting)
        {
            if (s?.cell_size_cm == null || s.cell_size_cm.Length < 3) continue;
            if (!byId.TryGetValue(s.item_id, out ItemDto item)) continue;
            itemSum += ItemVolume(item) * s.Qty;   // 칸 하나에 낱개 여러 개 (qty 없는 예전 mock은 1)
            cellSum += s.cell_size_cm[0] * s.cell_size_cm[1] * s.cell_size_cm[2];
            matched++;
        }
        return cellSum > 0f ? itemSum / cellSum : 0f;
    }

    /// <summary>포장 상자 채움률 평균 (0~1). 포장 JSON의 fill_ratio를 그대로 평균</summary>
    public static float AveragePackingFill(IReadOnlyList<PackingDto> packing)
    {
        if (packing == null || packing.Count == 0) return 0f;
        float sum = 0f;
        foreach (var p in packing) sum += p.fill_ratio;
        return sum / packing.Count;
    }

    /// <summary>과대포장 건수 (채움률 &lt; OverPackFillThreshold)</summary>
    public static int CountOverPacked(IReadOnlyList<PackingDto> packing)
    {
        int n = 0;
        if (packing != null) foreach (var p in packing) if (IsOverPacked(p)) n++;
        return n;
    }

    // ───────────── P10: 선반 단별 상태 (진열 JSON + 물품 JSON) ─────────────

    /// <summary>선반 한 단(양면 합)의 상태. 물품 모양은 SlottingRules.PlacedSize (눕히거나 액체는 세워서)</summary>
    public class LevelStat
    {
        public int Level;                          // 1부터 (아래가 1단)
        public float LoadKg;                       // 물품 무게 합
        public float MaxHeightCm;                  // 가장 높은 물품 높이 (짧은 변)
        public float FloorRatio;                   // 바닥 점유율 = 물품 바닥 면적 합 / 단 바닥 면적(양면) (0~1)
        public readonly List<string> Items = new();      // item_id (진열 JSON 순서)
        public readonly List<int> Qty = new();            // Items와 같은 순서의 수량
        public readonly List<int> Face = new();           // Items와 같은 순서의 면 (0 = A, 1 = B)
    }

    /// <summary>진열 cell "L3-C2" → 단 3. 형식이 다르면 0</summary>
    public static int LevelOfCell(string cell)
    {
        if (string.IsNullOrEmpty(cell) || cell[0] != 'L') return 0;
        int dash = cell.IndexOf('-');
        string num = dash > 1 ? cell.Substring(1, dash - 1) : cell.Substring(1);
        return int.TryParse(num, out int n) ? n : 0;
    }

    /// <summary>선반 하나의 단별 상태 (1단 ~ spec.Levels). 진열 JSON에서 shelf가 같은 줄만 본다. 치수를 모르는 물품은 무게·면적 0</summary>
    public static LevelStat[] ShelfLevels(string shelfId, IReadOnlyList<SlottingDto> slotting, IReadOnlyList<ItemDto> items, RackSpec spec)
    {
        var stats = new LevelStat[spec.Levels];
        for (int k = 0; k < stats.Length; k++) stats[k] = new LevelStat { Level = k + 1 };

        var byId = new Dictionary<string, ItemDto>();
        if (items != null) foreach (var it in items) if (it?.item_id != null) byId[it.item_id] = it;

        float floorArea = spec.InnerWidthCm * spec.InnerDepthCm * RackSpec.Faces;
        if (slotting == null) return stats;
        foreach (var s in slotting)
        {
            if (s == null || s.shelf != shelfId) continue;
            int level = LevelOfCell(s.cell);
            if (level < 1 || level > stats.Length) continue;
            var st = stats[level - 1];
            st.Items.Add(s.item_id);
            st.Qty.Add(s.Qty);
            st.Face.Add(s.Face);
            if (!byId.TryGetValue(s.item_id, out ItemDto it) || !SlottingRules.HasDims(it)) continue;
            Vector3 size = SlottingRules.PlacedSize(it);
            st.LoadKg += it.weight_kg * s.Qty;
            st.MaxHeightCm = Mathf.Max(st.MaxHeightCm, size.y * s.Layers);
            // 바닥에 깔린 낱개 수 = 수량 ÷ 층수 (올림)
            st.FloorRatio += size.x * size.z * Mathf.Ceil(s.Qty / (float)s.Layers) / floorArea;
        }
        return stats;
    }

    /// <summary>단 하중 한도·높이를 넘었는가</summary>
    public static bool LevelOver(LevelStat l, RackSpec spec) =>
        l.LoadKg > spec.LevelLoadKg(l.Level) + 1e-3f || l.MaxHeightCm > spec.LevelHeightCm(l.Level) + 1e-3f;

    /// <summary>선반 총하중 = 선반 자체 무게 + 단별 물품 무게 (AGV 적재 한도와 비교)</summary>
    public static float ShelfTotalKg(LevelStat[] levels)
    {
        float kg = RackSpec.ShelfWeightKg;
        foreach (var l in levels) kg += l.LoadKg;
        return kg;
    }

    // ───────────── P10 3단계: 진열 결과 요약 ─────────────

    public class SlottingSummary
    {
        public int Skus;              // 진열된 SKU 종류 수
        public int Units;             // 진열된 낱개 합
        public int Shelves;           // 쓴 선반 수
        public int Unplaced;          // 입고 수량을 다 못 넣은 SKU 수 (배치 실패, 팔레트 랙 대상 제외)
        public int Pallet;            // 선반 대신 팔레트 랙으로 가는 SKU 수 (SlottingRules.IsPallet)
        public int OverLevels;        // 단 하중·높이 초과한 단 수
        public int OverShelves;       // 물품 합 400 kg 또는 AGV 한도 넘는 선반 수
        public float VolumeUtil;      // 물품 부피 합 / 쓴 선반 유효 부피 합 (0~1)
        public float FloorUtil;       // 쓴 선반 단들의 바닥 점유율 평균 (0~1)
        public float MaxShelfKg;      // 가장 무거운 선반 총하중 (선반 무게 포함)
        public string MaxShelf;
        public float AvgTripA;        // A등급 진열 칸 → 가까운 스테이션 AGV 이동 거리 평균 (m)
        public float AvgTripAll;      // 모든 진열 칸 평균 (m)
    }

    /// <summary>진열 JSON 전체 요약. 입고 물품(items)의 qty와 비교해 덜 넣은 SKU를 센다</summary>
    public static SlottingSummary SummarizeSlotting(IReadOnlyList<SlottingDto> slotting, IReadOnlyList<ItemDto> items, RackSpec spec)
    {
        var sum = new SlottingSummary();
        var byId = new Dictionary<string, ItemDto>();
        if (items != null) foreach (var it in items) if (it?.item_id != null) byId[it.item_id] = it;
        if (slotting == null) return sum;

        var placed = new Dictionary<string, int>();
        var shelves = new HashSet<string>();
        float goodsCm3 = 0f, tripA = 0f, tripAll = 0f;
        int nA = 0, nAll = 0;
        foreach (var s in slotting)
        {
            if (s == null) continue;
            placed.TryGetValue(s.item_id, out int q);
            placed[s.item_id] = q + s.Qty;
            shelves.Add(s.shelf);
            sum.Units += s.Qty;
            if (byId.TryGetValue(s.item_id, out ItemDto it) && SlottingRules.HasDims(it)) goodsCm3 += ItemVolume(it) * s.Qty;

            GridZone zone = StorageGrid.Ambient;
            int index = zone.IndexOf(s.shelf);
            if (index < 0) continue;
            float d = zone.DistanceToNearestStop(index);
            tripAll += d; nAll++;
            if (it != null && it.grade == "A") { tripA += d; nA++; }
        }
        sum.Skus = placed.Count;
        sum.Shelves = shelves.Count;
        sum.AvgTripA = nA > 0 ? tripA / nA : 0f;
        sum.AvgTripAll = nAll > 0 ? tripAll / nAll : 0f;
        if (items != null)
            foreach (var it in items)
            {
                if (it == null || it.station != "inbound" || it.qty <= 0) continue;
                if (SlottingRules.IsPallet(it)) { sum.Pallet++; continue; }
                if (!placed.TryGetValue(it.item_id, out int q) || q < it.qty) sum.Unplaced++;
            }

        float floor = 0f;
        int levelCount = 0;
        foreach (string shelf in shelves)
        {
            var levels = ShelfLevels(shelf, slotting, items, spec);
            foreach (var l in levels)
            {
                floor += Mathf.Clamp01(l.FloorRatio);
                levelCount++;
                if (LevelOver(l, spec)) sum.OverLevels++;
            }
            float kg = ShelfTotalKg(levels);
            if (kg - RackSpec.ShelfWeightKg > RackSpec.MaxGoodsKg || kg > AgvSpec.MaxPayloadKg) sum.OverShelves++;
            if (kg > sum.MaxShelfKg) { sum.MaxShelfKg = kg; sum.MaxShelf = shelf; }
        }
        sum.FloorUtil = levelCount > 0 ? floor / levelCount : 0f;
        sum.VolumeUtil = shelves.Count > 0 ? goodsCm3 / (shelves.Count * spec.UsableVolumeCm3) : 0f;
        return sum;
    }

    /// <summary>확신도 경고 건수 (confidence &lt; 0.6, ItemDto.IsLowConfidence)</summary>
    public static int CountLowConfidence(IReadOnlyList<ItemDto> items)
    {
        int n = 0;
        if (items != null) foreach (var i in items) if (i.IsLowConfidence) n++;
        return n;
    }
}
