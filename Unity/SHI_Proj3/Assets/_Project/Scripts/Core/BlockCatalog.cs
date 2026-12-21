using System;
using System.Linq;

/// <summary>
/// 블록 크기 카탈로그 v3.0 (마스터 명세서 2026-12-21판 6장 「크기 뽑기 규칙」, 생산 일정 v0.5).
/// 크기 코드 16종 · 모양 · 곡블록을 없앴다 (2026-12-20 팀 결정): 블록은 모두 밑면이 평평한 직육면체이고, 블록마다 길이 · 폭을 범위에서 뽑는다.
///   길이 L (긴 변) 8.3 ~ 24 m, 삼각분포, 가장 흔한 값 16 m
///   폭 B (짧은 변) 5.2 ~ 20 m, 삼각분포, 가장 흔한 값 12.5 m (상한 2026-12-21에 18 → 20)
///   B &gt; L이면 둘 다 다시 뽑음, 0.1 m 반올림
///   크기 등급 = 바닥 넓이: 180 m² 이하 작은 · 300 m² 이하 중간 · 그보다 크면 큰
///   높이 = 등급별 범위에서 고르게 (작은 2 ~ 3 · 중간 3 ~ 4 · 큰 4 ~ 5 m), 화면 표시용 (배치 · 무게 · 일정 계산에 안 씀)
///   중량 = L × B × 0.64 t
///   둘 수 있는 야적장: 폭 14 m 이하 전부, 14 m 초과 동쪽 2 · 임시
/// 생산 일정 데이터가 있으면 그 값을 그대로 쓰고, 이 뽑기는 일정이 없을 때(옛 mock · 처음 적치장 채우기)만 쓴다.
/// Blender 모델(RB 30종 · 옛 14종)은 겉모습으로만 쓴다: 밑면이 평평하고 세우지 않는 모양 중 가로세로 비율이 가까운 것을 골라 L × B × 높이로 늘인다 (VisualShapes).
/// </summary>
public static class BlockCatalog
{
    /// <summary>블록 바닥 크기 (길이 L ≥ 폭 B, m). 예전 크기 코드 표 대신 블록마다 하나</summary>
    public sealed class SizeType
    {
        public string Code;     // 표기 "16.8x15.6" (실행 기록 size_code 열)
        public float L, B;      // 길이(긴 변) · 폭 m
        public float Area => L * B;
        public static SizeType Of(float l, float b)
        {
            float L0 = Math.Max(l, b), B0 = Math.Min(l, b);
            return new SizeType { L = L0, B = B0, Code = $"{L0:0.0}x{B0:0.0}" };
        }
    }

    public sealed class Shape
    {
        public int Id;          // = Blender 모델 번호 (RB01 … RB30 = 1 ~ 30, 옛 Blk_01 … 14 = 101 ~ 114)
        public string Name;
        public bool Curved;     // 모델의 밑면이 휨 (명세 v3에서는 이런 모양을 블록에 쓰지 않음, 전시용)
        public float Weight;    // 예전 기본 가중치 (안 씀)
        public float L0, B0, H0, W0;   // 모델 원래 길이 · 폭 · 높이 m, 원래 중량 t (팀 blend 사용자 속성). 옛 블록은 0
        public bool Legacy => Id > 100;
        /// <summary>세워서 두는 모양 (예전 선수·선미). 명세 v3에서는 블록에 쓰지 않음 (전시용)</summary>
        public float StandDeg => Id switch { 11 or 12 or 19 or 29 => 90f, 111 => 90f, 112 => -90f, _ => 0f };
        public bool Standing => StandDeg != 0f;
        public string[] Codes;  // 예전 허용 크기 코드 (안 씀)
    }

    public const string Version = "3.0";
    public const float LMin = 8.3f, LMode = 16f, LMax = 24f;        // 명세 6장 확정 2026-12-20
    public const float BMin = 5.2f, BMode = 12.5f, BMax = 20f;      // 상한 2026-12-21 확정
    public const float NarrowMaxWidth = 14f;                         // 이 폭 이하만 서쪽 · 동쪽 1 (통로 15 m)
    public const float WeightPerM2 = 0.64f;                          // t/m², 모든 블록 (2026-12-20 확정)
    public static readonly float[] HeightLo = { 2f, 3f, 4f }, HeightHi = { 3f, 4f, 5f };   // 등급별 높이 범위 m
    public const float HeightMin = 2f, HeightMax = 5f;
    public const float MarginDefault = 1f;     // 블록 사방 여유 m (민감도 0, 2.5)
    public const float LaneWidth = 8f;
    /// <summary>블록 + 받침 무게 상한 t = 가장 큰 트랜스포터 400 t급. 한 대가 블록 하나 (합동 운반 없음, 팀 확정)</summary>
    public const float MaxCarryT = 400f;

    static Shape S(int id, string name, bool curved, float weight, float l0, float b0, float h0, float w0, params string[] codes) =>
        new() { Id = id, Name = name, Curved = curved, Weight = weight, L0 = l0, B0 = b0, H0 = h0, W0 = w0, Codes = codes };

    static readonly Shape[] Rb =
    {
        S(1,  "이중저 · 열린 바닥 구획",       false, 3,    13, 9,   2.8f, 90,  "B14x8", "B12x10", "B14x10", "B14x12"),
        S(2,  "이중저 · 폐쇄 탱크 구획",       false, 3,    17, 13,  3.1f, 133, "B14x12", "B16x12", "B18x12", "B18x16", "B20x16"),
        S(3,  "갑판 · 횡보 노출 구획",         false, 3,    18, 10,  2.4f, 108, "B20x10", "B18x12"),
        S(4,  "해치 코밍 · 중앙 개구",         false, 1.5f, 19, 15,  3.2f, 155, "B18x12", "B18x16", "B20x16", "B24x16"),
        S(5,  "트렁크 갑판 · 상부 단차",       false, 1,    21, 12,  4.1f, 164, "B20x10", "B18x12", "B22x14"),
        S(6,  "이중 선측 · 측면 접합부",       false, 3,    15, 9,   3.9f, 117, "B14x8", "B14x10"),
        S(7,  "곡블록 · 늑골 노출",            true,  2,    14, 11,  4.2f, 111, "B12x10", "B14x10", "B14x12", "B16x12", "B18x12"),
        S(8,  "곡블록 · 외판 노출",            true,  2,    20, 14,  4.6f, 182, "B18x12", "B22x14", "B20x16", "B24x16"),
        S(9,  "횡격벽 · 주름판",               false, 2,    13, 6.5f, 3.7f, 71, "B10x6", "B14x8"),
        S(10, "호퍼·빌지 · 편측 경사",         true,  2,    19, 13,  4.1f, 162, "B16x12", "B18x12", "B22x14", "B20x16"),
        S(11, "선수 · 구상부",                 true,  0.5f, 22, 13,  5.0f, 212, "B18x12", "B22x14", "B24x16"),
        S(12, "선미 · 스케그 구획",            true,  0.5f, 23, 14,  4.9f, 226, "B22x14", "B24x16"),
        S(13, "기관실 플랫 · 장비 기초",       false, 1,    16, 10,  2.8f, 112, "B14x8", "B14x10", "B16x12", "B18x12"),
        S(14, "데크하우스 · 외벽 구획",        false, 1,    18, 12,  4.5f, 157, "B16x12", "B18x12", "B22x14"),
        S(15, "단저 · 보강 바닥판",            false, 2,    11, 7,   2.0f, 50,  "B10x6"),
        S(16, "단일 선측 외판 · 현측 변형",    true,  2,    20, 9,   4.2f, 139, "B20x10"),
        S(17, "선행탑재 · 이중저와 선측 결합", false, 1,    28, 18,  4.8f, 300, "B24x16", "B26x18", "B28x18"),
        S(18, "광폭 이중저 · 대형 탱크",       false, 2,    26, 17,  3.3f, 240, "B20x16", "B24x16", "B26x18", "B28x18"),
        S(19, "선수 상부 · 비대칭 외판",       true,  0.5f, 25, 14,  4.6f, 245, "B22x14", "B24x16", "B26x18", "B28x18"),
        S(20, "상갑판 · 사선 접합 모서리",     false, 2,    18, 11,  2.9f, 130, "B14x10", "B16x12", "B18x12"),
        S(21, "선저 외판 · 곡률 전이",         true,  1.5f, 24, 15,  3.8f, 220, "B22x14", "B24x16", "B26x18", "B28x18"),
        S(22, "화물창 해치 · 면취 구획",       false, 1,    22, 17,  3.4f, 238, "B18x16", "B20x16", "B24x16", "B26x18"),
        S(23, "선측·갑판 · 높이 전이",         false, 2,    20, 13,  4.4f, 169, "B16x12", "B18x12", "B22x14", "B20x16"),
        S(24, "화물창 갑판 · 편심 개구",       false, 1,    24, 16,  3.6f, 251, "B22x14", "B20x16", "B24x16", "B26x18", "B28x18"),
        S(25, "비대칭 갑판 · 단차 결합",       false, 1,    21, 15,  4.3f, 190, "B18x16", "B22x14", "B20x16", "B24x16"),
        S(26, "기관실 플랫폼 · 편측 통로",     false, 1,    17, 12,  3.4f, 140, "B14x12", "B16x12", "B18x12"),
        S(27, "단차 상부 갑판 · 좁은 끝단",    false, 1,    20, 12,  4.0f, 157, "B20x10", "B18x12", "B22x14"),
        S(28, "곡면 빌지 · 벌어지는 외판",     true,  1,    26, 15,  4.5f, 235, "B22x14", "B24x16", "B26x18", "B28x18"),
        S(29, "선미 하부 · 편측 접합",         true,  0.5f, 27, 17,  4.9f, 275, "B24x16", "B26x18", "B28x18"),
        S(30, "선측 장척 보강 패널",           false, 1,    30, 5,   2.1f, 83,  "B30x6"),
    };

    static Shape Old(int n, string name, bool curved, float weight, params string[] codes) =>
        new() { Id = 100 + n, Name = name, Curved = curved, Weight = weight, Codes = codes };

    /// <summary>옛 블록 14종 (v1 카탈로그 그대로)</summary>
    static readonly Shape[] Legacy =
    {
        Old(1,  "이중저 (내저판 덮기 전)", false, 3,    "B12x10", "B14x12", "B18x16", "B20x16"),
        Old(2,  "이중저 (내저판 덮음)",    false, 3,    "B12x10", "B14x12", "B18x16", "B20x16"),
        Old(3,  "갑판 (뒤집어 둠)",        false, 3,    "B16x12", "B18x12", "B20x16"),
        Old(4,  "해치 코밍",              false, 1.5f, "B14x12", "B16x16", "B18x16"),
        Old(5,  "트렁크 갑판",            false, 1,    "B16x12", "B18x12", "B20x16"),
        Old(6,  "이중 선측",              false, 3,    "B12x10", "B14x12", "B16x12"),
        Old(7,  "곡블록 (늑골 위)",        true,  2,    "B12x10", "B14x12", "B18x16", "B20x16"),
        Old(8,  "곡블록 (외판 위)",        true,  2,    "B12x10", "B14x12", "B16x16", "B18x16", "B20x16"),
        Old(9,  "횡격벽 (주름)",           false, 2,    "B14x12", "B16x12", "B20x16"),
        Old(10, "호퍼·빌지",              true,  2,    "B14x12", "B16x16", "B18x16"),
        Old(11, "선수 (구상부)",           true,  0.5f, "B12x10", "B14x12", "B16x16"),
        Old(12, "선미 (스케그·보스)",      true,  0.5f, "B16x12", "B18x12", "B20x16"),
        Old(13, "기관실 플랫",            false, 1,    "B14x12", "B16x16", "B18x16"),
        Old(14, "데크하우스",             false, 1,    "B16x12", "B18x12", "B20x16"),
    };

    /// <summary>모양 전부: RB 30종 + 옛 14종 (전시 · 겉모습용)</summary>
    public static readonly Shape[] Shapes = Rb.Concat(Legacy).ToArray();

    /// <summary>
    /// 블록 겉모습으로 쓰는 모양: RB 중 밑면이 평평하고 세우지 않는 것 (곡면 · 선수 · 선미 · 결합 블록 17 · 장척 패널 30 뺌).
    /// 명세 v3 블록은 모두 밑면이 평평한 직육면체라, 겉모습만 이 모델로 L × B × 높이에 맞춰 늘인다
    /// </summary>
    public static readonly Shape[] VisualShapes = Rb.Where(s => !s.Curved && !s.Standing && s.Id != 17 && s.Id != 30).ToArray();

    /// <summary>바닥 크기에 맞는 겉모습 모양: 가로세로 비율이 가까운 3개 중 key(블록 번호)로 하나 (같은 블록은 늘 같은 모양)</summary>
    public static Shape VisualFor(float L, float B, int key)
    {
        double r = Math.Log(Math.Max(L, B) / Math.Max(0.1, Math.Min(L, B)));
        var near = VisualShapes.OrderBy(s => Math.Abs(Math.Log(s.L0 / s.B0) - r)).ThenBy(s => s.Id).Take(3).ToArray();
        return near[(int)((uint)key % (uint)near.Length)];
    }

    /// <summary>
    /// 크기 등급 (명세 6장 확정): 바닥 넓이 180 m² 이하 작은(0), 300 m² 이하 중간(1), 그보다 크면 큰(2).
    /// 야적장: 서쪽 = 작은, 동쪽 1 = 중간, 동쪽 2 = 큰 위주
    /// </summary>
    public const float SmallAreaMax = 180f, MediumAreaMax = 300f;
    /// <summary>받침: 바닥 이 넓이 이상 큰 블록은 모든 받침 자리를 지그로 (명세 8장 「300 m² 이상」)</summary>
    public const float LargeAreaMin = 300f;
    public static int SizeClass(float area) => area <= SmallAreaMax ? 0 : area <= MediumAreaMax ? 1 : 2;
    public static int SizeClass(SizeType t) => SizeClass(t.Area);
    public static readonly string[] SizeClassNames = { "작은", "중간", "큰" };
    /// <summary>생산 일정 size_class S · M · L → 0 · 1 · 2 (모르면 −1)</summary>
    public static int SizeClassOf(string sml) => sml switch { "S" => 0, "M" => 1, "L" => 2, _ => -1 };

    public static Shape ShapeOf(int id) => Shapes.FirstOrDefault(s => s.Id == id) ?? VisualShapes[0];
    public static float MaxLength => LMax;
    public static float MaxWidth => BMax;
    /// <summary>폭 b 블록을 둘 수 있는 야적장인가 (명세 7장: 14 m 초과는 동쪽 2 · 임시만)</summary>
    public static bool FitsNarrowYard(float b) => b <= NarrowMaxWidth + 1e-3f;

    /// <summary>뽑힌 블록 하나: 바닥 크기 · 겉모습 모양 · 높이 · 중량</summary>
    public struct Pick
    {
        public SizeType Type;
        public Shape Shape;
        public float Height, WeightT;
    }

    static double Tri(Random rng, double a, double c, double b)
    {
        double u = rng.NextDouble(), f = (c - a) / (b - a);
        return u < f ? a + Math.Sqrt(u * (b - a) * (c - a)) : b - Math.Sqrt((1 - u) * (b - a) * (b - c));
    }

    /// <summary>명세 6장 규칙으로 바닥 크기 하나 (B &gt; L이면 둘 다 다시, 0.1 m 반올림)</summary>
    public static SizeType SampleSize(Random rng)
    {
        for (int guard = 0; guard < 1000; guard++)
        {
            float l = (float)Math.Round(Tri(rng, LMin, LMode, LMax), 1), b = (float)Math.Round(Tri(rng, BMin, BMode, BMax), 1);
            if (b <= l) return SizeType.Of(l, b);
        }
        return SizeType.Of(LMode, BMode);
    }

    /// <summary>크기 · 높이 · 중량 · 겉모습을 규칙대로 하나 뽑는다 (rng 시드를 고정하면 같은 결과)</summary>
    public static Pick Sample(Random rng)
    {
        Pick p = default;
        for (int guard = 0; guard < 100; guard++)
        {
            p = Finish(SampleSize(rng), rng.Next(), rng);
            if (UnderCap(p)) break;
        }
        return p;
    }

    /// <summary>모양을 정해 두고 크기만 뽑는다 (전시용)</summary>
    public static Pick SampleForShape(int shapeId, Random rng)
    {
        var p = Sample(rng);
        p.Shape = ShapeOf(shapeId);
        return p;
    }

    /// <summary>생산 일정 값으로 블록 하나 (L · B · 높이 · 중량 그대로, 겉모습만 고름). 높이 · 중량이 0이면 규칙으로 채움</summary>
    public static Pick FromSchedule(float l, float b, float heightM, float weightT, int key)
    {
        var t = SizeType.Of(l, b);
        int cls = SizeClass(t);
        float h = heightM > 0f ? heightM : (HeightLo[cls] + HeightHi[cls]) / 2f;
        float w = weightT > 0f ? weightT : (float)Math.Round(t.Area * WeightPerM2, 1);
        return new Pick { Type = t, Shape = VisualFor(t.L, t.B, key), Height = h, WeightT = w };
    }

    /// <summary>블록 + 받침(상한) 무게가 MaxCarryT 이하</summary>
    public static bool UnderCap(Pick p) => p.WeightT + SiteSupports.UpperWeightT(p.Type.L, p.Type.B) <= MaxCarryT;

    static Pick Finish(SizeType t, int key, Random rng)
    {
        int cls = SizeClass(t);
        float h = (float)Math.Round(HeightLo[cls] + rng.NextDouble() * (HeightHi[cls] - HeightLo[cls]), 1);
        return new Pick { Type = t, Shape = VisualFor(t.L, t.B, key), Height = h, WeightT = (float)Math.Round(t.Area * WeightPerM2, 1) };
    }
}
