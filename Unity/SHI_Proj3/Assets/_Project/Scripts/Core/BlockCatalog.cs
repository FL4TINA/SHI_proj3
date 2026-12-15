using System;
using System.Linq;

/// <summary>
/// 블록 크기 카탈로그 v2.0 (2026-12-14, 팀 「조선소 블록 30종」 RB01 ~ RB30 기준).
/// 블록 하나 = 크기 코드(16종, 바닥을 얼마나 차지하나) + 모양(Blender 모델 RB 30종 + 옛 14종, 위에서 어떻게 생겼나).
/// v1.0(7종, 최대 B20x16, 모양 14종)에서 팀 답(2026-12-14)대로 바꿈:
///   1) 크기 코드 표를 새 블록에 맞춰 넓힘 (최대 B28x18, 긴 패널 B30x6). B16x16은 맞는 모양이 없어 뺌
///   2) 야적장 칸은 가장 큰 코드 + 여유로 자동으로 커짐 (SiteRoutes)
///   3) 중량 = 모양의 원래 중량 × 크기 보정 (늘인 부피 / 원래 부피) × 0.95 ~ 1.05
///   4) 모델은 뽑힌 크기 코드의 길이·폭으로 늘이고 줄임. 높이는 모양의 원래 높이 ± 0.3 m (2 ~ 5 m)
/// 만드는 순서: 1) 크기 코드를 출현 비율로 뽑기 2) 그 코드를 허용하는 모양을 기본 가중치로 뽑기 (곡면 가중치 × CurvedWeightFactor → 전체 곡블록 15%)
///             3) 높이·중량 (위 3, 4)
/// 허용 코드 = 모양 원래 크기와 가로세로 비율 ±20 %, 면적 0.7 ~ 1.45배인 코드 (+ 가장 가까운 코드). 길이·폭은 m, 2 m 격자. 배치 회전은 0° / 90°만.
/// 옛 블록 14종(Blk_01 ~ 14, 번호 101 ~ 114)도 같이 씀 (2026-12-14 사용자 결정, 옵션 1: 옛 기본 가중치 그대로 → 전체의 약 1/3).
///   옛 모양은 v1 크기 코드만 허용(그래서 B16x16을 다시 넣음), 높이 = 코드 기준 높이(H) ± 0.3 m (곡면 + 1 m), 중량 = 바닥 면적 × 0.576 ~ 0.633 t/m² (v1 규칙)
/// 마스터 명세 (2026-12-15) 6장: 옛 블록 섞는 비율(약 34 %)과 크기 코드 출현 비율 확정. 생산 데이터는 이 표에 맞춰 만든다 (어긋나면 데이터를 고침). 모양 16종(RB15 ~ RB30)의 기본 가중치와 곡면 여부는 우리 가정
/// </summary>
public static class BlockCatalog
{
    public sealed class SizeType
    {
        public string Code;
        public float L, B;      // 길이(긴 변) · 폭 m
        public float H;         // v1 기준 높이 m (옛 블록용, v1에 없던 코드는 0)
        public float Share;     // 출현 비율 (합 1)
        public float Area => L * B;
    }

    public sealed class Shape
    {
        public int Id;          // = Blender 모델 번호 (RB01 … RB30 = 1 ~ 30, 옛 Blk_01 … 14 = 101 ~ 114)
        public string Name;
        public bool Curved;
        public float Weight;    // 기본 가중치 (배 한 척에 그 모양이 얼마나 흔한가, 팀 가정)
        public float L0, B0, H0, W0;   // 모델 원래 길이 · 폭 · 높이 m, 원래 중량 t (팀 blend 사용자 속성). 옛 블록은 0
        public bool Legacy => Id > 100;
        /// <summary>
        /// 세워서 두는 모양 (2026-12-14 팀 요청 「선수·선미 블럭은 세워서 적치」): 길이 축을 중심으로 돌리는 각도, 0이면 눕힌 그대로.
        /// 크기는 눕힌 자세에서 코드 L × B, 높이 h로 맞춘 뒤 세운다 → 바닥은 L × h, 높이는 B.
        /// RB 선수·선미(11, 12, 19, 29)는 모델이 눕힌 자세라 90°. 옛 선수(111)·선미(112)는 Lie로 눕힌 것을 되돌려 원래 선 자세로
        /// </summary>
        public float StandDeg => Id switch { 11 or 12 or 19 or 29 => 90f, 111 => 90f, 112 => -90f, _ => 0f };
        public bool Standing => StandDeg != 0f;
        public string[] Codes;  // 허용 크기 코드
    }

    public const string Version = "2.0";
    public const float Grid = 2f;
    public const float DensityMin = 0.576f, DensityMax = 0.633f;   // t/m², 옛 블록 중량 (v1)
    public const float CurvedHeightAdd = 1f;                       // 옛 곡블록 높이 더함 (v1)
    public const float CurvedRatio = 0.15f, HeightJitter = 0.3f, HeightMin = 2f, HeightMax = 5f;
    public const float WeightJitter = 0.05f;   // 중량 ± 5 % (판 두께·의장품 차이)
    public const float MarginDefault = 1f;     // 블록 사방 여유 m (민감도 0, 2.5)
    public const float LaneWidth = 8f;
    /// <summary>
    /// 블록 + 받침 무게 상한 t = 가장 큰 트랜스포터(v1.2: 400 t급, 예전 350 t급). 2026-12-15 팀 답 「1대가 블록 하나」 + 사용자 선택 「무게 상한」:
    /// 뽑은 블록이 넘으면 다시 뽑는다 (넘는 비율 약 0.1 %라 카탈로그 비율은 거의 그대로)
    /// </summary>
    public const float MaxCarryT = 400f;         // 통로 폭: 트랜스포터 차폭 5 ~ 6 m + 양옆 1 m (팀 가정)

    public static readonly SizeType[] Types =
    {
        new() { Code = "B10x6",  L = 10, B = 6,  Share = 0.04f },
        new() { Code = "B14x8",  L = 14, B = 8,  Share = 0.05f },
        new() { Code = "B12x10", L = 12, B = 10, H = 2.0f, Share = 0.10f },
        new() { Code = "B14x10", L = 14, B = 10, Share = 0.05f },
        new() { Code = "B14x12", L = 14, B = 12, H = 3.5f, Share = 0.05f },
        new() { Code = "B16x12", L = 16, B = 12, H = 2.7f, Share = 0.07f },
        new() { Code = "B18x12", L = 18, B = 12, H = 4.2f, Share = 0.12f },
        new() { Code = "B20x10", L = 20, B = 10, Share = 0.04f },
        new() { Code = "B16x16", L = 16, B = 16, H = 3.0f, Share = 0.06f },   // 옛 블록 때문에 다시 넣음
        new() { Code = "B18x16", L = 18, B = 16, H = 2.1f, Share = 0.08f },
        new() { Code = "B20x16", L = 20, B = 16, H = 4.0f, Share = 0.12f },
        new() { Code = "B22x14", L = 22, B = 14, Share = 0.08f },
        new() { Code = "B24x16", L = 24, B = 16, Share = 0.06f },
        new() { Code = "B26x18", L = 26, B = 18, Share = 0.04f },
        new() { Code = "B28x18", L = 28, B = 18, Share = 0.025f },
        new() { Code = "B30x6",  L = 30, B = 6,  Share = 0.015f },
    };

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

    /// <summary>모양 전부: RB 30종 + 옛 14종</summary>
    public static readonly Shape[] Shapes = Rb.Concat(Legacy).ToArray();

    /// <summary>
    /// 크기 등급 (마스터 명세 2026-12-15 6장 확정): 바닥 넓이 180 m² 이하 작은, 300 m² 이하 중간, 그보다 크면 큰.
    /// 0 작은 (B10x6 ~ B14x12, B30x6) · 1 중간 · 2 큰 (B22x14 · B20x16 ~ B28x18). 야적장: 서쪽 = 작은, 동쪽 1 = 중간, 동쪽 2 = 큰 위주
    /// </summary>
    public const float SmallAreaMax = 180f, MediumAreaMax = 300f;
    /// <summary>받침: 바닥 이 넓이 이상 큰 블록은 모든 받침 자리를 지그로 (마스터 명세 8장 「300 m² 이상」)</summary>
    public const float LargeAreaMin = 300f;
    public static int SizeClass(SizeType t) => t.Area <= SmallAreaMax ? 0 : t.Area <= MediumAreaMax ? 1 : 2;
    public static readonly string[] SizeClassNames = { "작은", "중간", "큰" };

    public static SizeType TypeOf(string code) => Types.First(t => t.Code == code);
    public static Shape ShapeOf(int id) => Shapes.First(s => s.Id == id);
    public static float MaxLength => Types.Max(t => t.L);
    public static float MaxWidth => Types.Max(t => t.B);

    static float curvedK = -1f;
    /// <summary>곡면 모양 가중치 보정 계수: 전체 곡블록 비율이 CurvedRatio(15%)가 되는 값 (이분 탐색)</summary>
    public static float CurvedWeightFactor
    {
        get
        {
            if (curvedK > 0f) return curvedK;
            double lo = 0.01, hi = 10;
            for (int i = 0; i < 60; i++)
            {
                double mid = (lo + hi) / 2;
                if (CurvedTotal(mid) < CurvedRatio) lo = mid; else hi = mid;
            }
            return curvedK = (float)((lo + hi) / 2);
        }
    }

    static double CurvedTotal(double k)
    {
        double total = 0;
        foreach (var t in Types)
        {
            var al = Shapes.Where(s => s.Codes.Contains(t.Code)).ToArray();
            double sum = al.Sum(s => s.Weight * (s.Curved ? k : 1));
            if (sum <= 0) continue;
            total += t.Share * al.Where(s => s.Curved).Sum(s => s.Weight * k) / sum;
        }
        return total;
    }

    /// <summary>뽑힌 블록 하나: 크기 코드 · 모양 · 이번 블록의 높이 · 중량</summary>
    public struct Pick
    {
        public SizeType Type;
        public Shape Shape;
        public float Height, WeightT;
    }

    /// <summary>문서 순서대로 하나 뽑는다 (rng 시드를 고정하면 같은 결과)</summary>
    public static Pick Sample(Random rng)
    {
        Pick p = default;
        for (int guard = 0; guard < 100; guard++)
        {
            var t = Choose(Types, x => x.Share, rng);
            var al = Shapes.Where(s => s.Codes.Contains(t.Code)).ToArray();
            float k = CurvedWeightFactor;
            var sh = Choose(al, s => s.Weight * (s.Curved ? k : 1f), rng);
            p = Finish(t, sh, rng);
            if (UnderCap(p)) break;
        }
        return p;
    }

    /// <summary>블록 + 받침(상한) 무게가 MaxCarryT 이하</summary>
    public static bool UnderCap(Pick p) => p.WeightT + SiteSupports.UpperWeightT(p.Type.L, p.Type.B) <= MaxCarryT;

    /// <summary>모양을 정해 두고 크기 코드만 그 모양에 허용된 것 중에서 출현 비율로 뽑는다 (처음 적치장에 모양을 하나씩 놓을 때)</summary>
    public static Pick SampleForShape(int shapeId, Random rng)
    {
        var sh = ShapeOf(shapeId);
        Pick p = default;
        for (int guard = 0; guard < 100; guard++)
        {
            var t = Choose(Types.Where(x => sh.Codes.Contains(x.Code)).ToArray(), x => x.Share, rng);
            p = Finish(t, sh, rng);
            if (UnderCap(p)) break;
        }
        return p;
    }

    static Pick Finish(SizeType t, Shape sh, Random rng)
    {
        if (sh.Legacy)
        {
            float hl = Math.Clamp(t.H + (float)(rng.NextDouble() * 2 - 1) * HeightJitter + (sh.Curved ? CurvedHeightAdd : 0f), HeightMin, HeightMax);
            float dens = DensityMin + (float)rng.NextDouble() * (DensityMax - DensityMin);
            return new Pick { Type = t, Shape = sh, Height = hl, WeightT = (float)Math.Round(t.Area * dens, 1) };
        }
        float h = Math.Clamp(sh.H0 + (float)(rng.NextDouble() * 2 - 1) * HeightJitter, HeightMin, HeightMax);
        float volume = t.Area * h / (sh.L0 * sh.B0 * sh.H0);   // 늘인 부피 / 원래 부피
        float w = sh.W0 * volume * (1f + (float)(rng.NextDouble() * 2 - 1) * WeightJitter);
        return new Pick { Type = t, Shape = sh, Height = h, WeightT = (float)Math.Round(w, 1) };
    }

    static T Choose<T>(T[] items, Func<T, float> weight, Random rng)
    {
        double sum = items.Sum(x => (double)weight(x)), u = rng.NextDouble() * sum, acc = 0;
        foreach (var x in items) { acc += weight(x); if (u < acc) return x; }
        return items[items.Length - 1];
    }
}
