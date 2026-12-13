using System;
using System.Linq;

/// <summary>
/// 블록 크기 카탈로그 (팀 문서 「테트리스 블록 7종 · 야적장 배치 최적화용 블록 크기 정의」 block_catalog.json v1.0, 2026-12-13).
/// 블록 하나 = 크기 코드(7종, 바닥을 얼마나 차지하나) + 모양(Blender 모델 14종, 위에서 어떻게 생겼나).
/// 만드는 순서: 1) 크기 코드를 출현 비율로 뽑기 2) 그 코드에 허용된 모양을 기본 가중치로 뽑기 (곡면 가중치 × CurvedWeightFactor → 전체 곡블록 15%)
///             3) 높이 = 코드 기준 높이 ± 0.3 m, 곡면이면 + 1.0 m, 2 ~ 5 m로 자름 4) 중량 = 바닥 면적 × 밀도(0.576 ~ 0.633 t/m²)
/// 길이·폭은 m, 2 m 격자. 배치 회전은 0° / 90°만. 높이는 2D 배치 제약에 쓰지 않음 (영상·시각화용).
/// TODO(팀 확정): 문서가 바뀌면 이 파일만 고친다. 데크하우스(14)를 학습용으로 넣을지 test_ood 전용으로 둘지 팀 결정 전 (문서는 학습용으로 계산)
/// </summary>
public static class BlockCatalog
{
    public sealed class SizeType
    {
        public string Code;
        public float L, B, H;   // 길이(긴 변) · 폭 · 기준 높이 m
        public float Share;     // 출현 비율 (합 1)
        public float Area => L * B;
        /// <summary>기준 중량: 0.624 t/m² × 바닥 면적, 5 t 단위 반올림</summary>
        public float BaseWeight => (float)Math.Round(DensityBase * Area / 5f) * 5f;
    }

    public sealed class Shape
    {
        public int Id;          // = Blender 모델 번호 (Blk_01 … Blk_14)
        public string Name;
        public bool Curved;
        public float Weight;    // 기본 가중치 (배 한 척에 그 모양이 얼마나 흔한가, 팀 가정)
        public string Outline;  // rect | chamfered | l_shape | arc
        public string[] Codes;  // 허용 크기 코드 (원래 가로세로 비율과 12% 안쪽)
    }

    public const string Version = "1.0";
    public const float Grid = 2f;
    public const float DensityBase = 0.624f, DensityMin = 0.576f, DensityMax = 0.633f;   // t/m²
    public const float CurvedRatio = 0.15f, CurvedHeightAdd = 1f, HeightJitter = 0.3f, HeightMin = 2f, HeightMax = 5f;
    public const float MarginDefault = 1f;   // 블록 사방 여유 m (민감도 0, 2.5)
    public const float LaneWidth = 8f;       // 통로 폭: 트랜스포터 차폭 5 ~ 6 m + 양옆 1 m (팀 가정)

    public static readonly SizeType[] Types =
    {
        new() { Code = "B12x10", L = 12, B = 10, H = 2.0f, Share = 0.17f },
        new() { Code = "B14x12", L = 14, B = 12, H = 3.5f, Share = 0.06f },
        new() { Code = "B16x12", L = 16, B = 12, H = 2.7f, Share = 0.07f },
        new() { Code = "B18x12", L = 18, B = 12, H = 4.2f, Share = 0.18f },
        new() { Code = "B16x16", L = 16, B = 16, H = 3.0f, Share = 0.12f },
        new() { Code = "B18x16", L = 18, B = 16, H = 2.1f, Share = 0.12f },
        new() { Code = "B20x16", L = 20, B = 16, H = 4.0f, Share = 0.28f },
    };

    public static readonly Shape[] Shapes =
    {
        new() { Id = 1,  Name = "이중저 (내저판 덮기 전)", Curved = false, Weight = 3,   Outline = "rect",      Codes = new[] { "B12x10", "B14x12", "B18x16", "B20x16" } },
        new() { Id = 2,  Name = "이중저 (내저판 덮음)",    Curved = false, Weight = 3,   Outline = "chamfered", Codes = new[] { "B12x10", "B14x12", "B18x16", "B20x16" } },
        new() { Id = 3,  Name = "갑판 (뒤집어 둠)",        Curved = false, Weight = 3,   Outline = "rect",      Codes = new[] { "B16x12", "B18x12", "B20x16" } },
        new() { Id = 4,  Name = "해치 코밍",              Curved = false, Weight = 1.5f, Outline = "rect",      Codes = new[] { "B14x12", "B16x16", "B18x16" } },
        new() { Id = 5,  Name = "트렁크 갑판",            Curved = false, Weight = 1,   Outline = "chamfered", Codes = new[] { "B16x12", "B18x12", "B20x16" } },
        new() { Id = 6,  Name = "이중 선측",              Curved = false, Weight = 3,   Outline = "l_shape",   Codes = new[] { "B12x10", "B14x12", "B16x12" } },
        new() { Id = 7,  Name = "곡블록 (늑골 위)",        Curved = true,  Weight = 2,   Outline = "arc",       Codes = new[] { "B12x10", "B14x12", "B18x16", "B20x16" } },
        new() { Id = 8,  Name = "곡블록 (외판 위)",        Curved = true,  Weight = 2,   Outline = "arc",       Codes = new[] { "B12x10", "B14x12", "B16x16", "B18x16", "B20x16" } },
        new() { Id = 9,  Name = "횡격벽 (주름)",           Curved = false, Weight = 2,   Outline = "rect",      Codes = new[] { "B14x12", "B16x12", "B20x16" } },
        new() { Id = 10, Name = "호퍼·빌지",              Curved = true,  Weight = 2,   Outline = "arc",       Codes = new[] { "B14x12", "B16x16", "B18x16" } },
        new() { Id = 11, Name = "선수 (구상부)",           Curved = true,  Weight = 0.5f, Outline = "arc",      Codes = new[] { "B12x10", "B14x12", "B16x16" } },
        new() { Id = 12, Name = "선미 (스케그·보스)",      Curved = true,  Weight = 0.5f, Outline = "arc",      Codes = new[] { "B16x12", "B18x12", "B20x16" } },
        new() { Id = 13, Name = "기관실 플랫",            Curved = false, Weight = 1,   Outline = "rect",      Codes = new[] { "B14x12", "B16x16", "B18x16" } },
        new() { Id = 14, Name = "데크하우스",             Curved = false, Weight = 1,   Outline = "rect",      Codes = new[] { "B16x12", "B18x12", "B20x16" } },
    };

    public static SizeType TypeOf(string code) => Types.First(t => t.Code == code);
    public static Shape ShapeOf(int id) => Shapes.First(s => s.Id == id);
    public static float MaxLength => Types.Max(t => t.L);
    public static float MaxWidth => Types.Max(t => t.B);

    static float curvedK = -1f;
    /// <summary>곡면 모양 가중치 보정 계수: 전체 곡블록 비율이 CurvedRatio(15%)가 되는 값 (이분 탐색, 문서와 같은 계산)</summary>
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
        var t = Choose(Types, x => x.Share, rng);
        var al = Shapes.Where(s => s.Codes.Contains(t.Code)).ToArray();
        float k = CurvedWeightFactor;
        var sh = Choose(al, s => s.Weight * (s.Curved ? k : 1f), rng);
        return Finish(t, sh, rng);
    }

    /// <summary>모양을 정해 두고 크기 코드만 그 모양에 허용된 것 중에서 출현 비율로 뽑는다 (처음 적치장에 14종을 하나씩 놓을 때)</summary>
    public static Pick SampleForShape(int shapeId, Random rng)
    {
        var sh = ShapeOf(shapeId);
        var t = Choose(Types.Where(x => sh.Codes.Contains(x.Code)).ToArray(), x => x.Share, rng);
        return Finish(t, sh, rng);
    }

    static Pick Finish(SizeType t, Shape sh, Random rng)
    {
        float h = t.H + (float)(rng.NextDouble() * 2 - 1) * HeightJitter + (sh.Curved ? CurvedHeightAdd : 0f);
        h = Math.Clamp(h, HeightMin, HeightMax);
        float dens = DensityMin + (float)rng.NextDouble() * (DensityMax - DensityMin);
        return new Pick { Type = t, Shape = sh, Height = h, WeightT = t.Area * dens };
    }

    static T Choose<T>(T[] items, Func<T, float> weight, Random rng)
    {
        double sum = items.Sum(x => (double)weight(x)), u = rng.NextDouble() * sum, acc = 0;
        foreach (var x in items) { acc += weight(x); if (u < acc) return x; }
        return items[items.Length - 1];
    }
}
