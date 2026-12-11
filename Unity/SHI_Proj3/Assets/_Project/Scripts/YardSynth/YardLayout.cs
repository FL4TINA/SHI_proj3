using System.Collections.Generic;
using UnityEngine;

// 한 장면(이미지 1장)의 무작위 구성. 순수 C#: 시드가 같으면 늘 같은 장면 (설명서 7장 재현성).
// 바닥 평면 좌표 Vector2(x, y) = 월드 (x, z). 원점 = 카메라 바로 아래.

public class YardZone
{
    public string Id;
    public Rect Outer;
    public Rect? Notch;            // L자 구역: 바깥 사각형에서 잘라낸 모서리 (그 자리는 도로)
    public Vector2[] Polygon;      // 반시계
    public float Area;
    public float TargetOccupancy;
    public float OccupiedArea;
    public int BlockCount;
}

public class YardBlock
{
    public int InstanceId;         // 인스턴스 마스크 값 (1부터)
    public YardZone Zone;
    public YardBlockShape Shape;
    public Vector2 Pos;
    public float AngleDeg;         // 월드에서 블록 길이 축의 각도 (x축에서 반시계)
    public Vector2[][] WorldParts;
    public Rect Bounds;            // WorldParts 외접 사각형 (빠른 충돌 거르기)
    public Color Paint;
    public float Rust;             // 0 ~ 1
}

public enum EquipKind { Transporter, Crane, Person, Pile }

public class YardEquip
{
    public EquipKind Kind;
    public Vector2 Pos;
    public float AngleDeg;
    public Vector2 Size;           // 바닥 자리 (길이, 폭) m
    public float BoomLength, BoomPitchDeg, BoomYawDeg;   // 크레인만
    public Color Color;
    public Vector2[] Footprint;
}

public class YardPuddle { public Vector2 Pos; public Vector2 Radius; public float AngleDeg; }

public class YardFrame
{
    public int Index, Seed;
    public string Split, ImageId;
    public List<string> OodFactors = new();

    // 카메라
    public float OrthoSize;
    public int YawDeg;
    public float TiltDeg, TiltDirDeg;
    public float NoiseSigma;

    // 조명·날씨
    public float SunElevation, SunAzimuth;
    public string Weather;
    public float FogAmount;

    // 바닥
    public string Ground;          // 적치 구역 바닥 (images.csv ground_texture)
    public string RoadSurface;     // asphalt | concrete | snow
    public string Background;      // soil | gravel | grass | snow
    public Color LineColor;
    public float GridLineSpacing;  // 구역 안 구획선 간격 m (0 = 없음)

    public Rect Layout;            // 도로 + 구역이 깔린 사각형 (밖은 background)
    public float RoadWidth;
    public List<YardZone> Zones = new();
    public List<YardBlock> Blocks = new();
    public List<YardEquip> Equipment = new();
    public List<YardPuddle> Puddles = new();

    public float Gsd => YardSynthSpec.Gsd(OrthoSize);
}

public static class YardLayout
{
    static readonly Color[] Paints =
    {
        new(0.50f, 0.22f, 0.16f),   // 숍 프라이머 적갈색
        new(0.52f, 0.53f, 0.52f),   // 회색 프라이머
        new(0.68f, 0.69f, 0.67f),   // 밝은 회색
        new(0.42f, 0.47f, 0.38f),   // 녹색 계열 프라이머
        new(0.36f, 0.42f, 0.48f),   // 청회색
        new(0.33f, 0.33f, 0.34f),   // 검게 그을린 강판
    };
    static readonly Color Rust = new(0.42f, 0.24f, 0.12f);

    public static YardFrame Generate(int index, int seed, string split)
    {
        var r = new System.Random(seed);
        bool ood = split == "test_ood";
        var f = new YardFrame { Index = index, Seed = seed, Split = split, ImageId = index.ToString("D6") };

        // test_ood: 학습에 없던 요소를 하나 이상 (블록 종류 · 눈 바닥 · 낮은 해)
        bool oodBlocks = false, oodSnow = false, oodLowSun = false;
        if (ood)
        {
            while (!(oodBlocks || oodSnow || oodLowSun))
            {
                oodBlocks = r.Chance(0.6f); oodSnow = r.Chance(0.5f); oodLowSun = r.Chance(0.5f);
            }
            if (oodBlocks) f.OodFactors.Add("superstructure");
            if (oodSnow) f.OodFactors.Add("snow");
            if (oodLowSun) f.OodFactors.Add("low_sun");
        }

        // ── 카메라
        f.OrthoSize = r.U(YardSynthSpec.OrthoMin, YardSynthSpec.OrthoMax);
        f.YawDeg = r.Pick(YardSynthSpec.YawSteps);
        f.TiltDeg = r.U(0f, YardSynthSpec.TiltMaxDeg);
        f.TiltDirDeg = r.U(0f, 360f);
        f.NoiseSigma = r.U(YardSynthSpec.NoiseSigmaMin, YardSynthSpec.NoiseSigmaMax);

        // ── 날씨·조명
        f.Weather = r.Pick(YardSynthSpec.Weathers);
        f.SunElevation = oodLowSun ? r.U(YardSynthSpec.OodSunMin, YardSynthSpec.OodSunMax) : r.U(YardSynthSpec.SunElevationMin, YardSynthSpec.SunElevationMax);
        f.SunAzimuth = r.U(0f, 360f);
        f.FogAmount = f.Weather == "fog" ? r.U(0.15f, 0.45f) : 0f;

        // ── 바닥
        if (oodSnow) { f.Ground = "snow"; f.RoadSurface = "snow"; f.Background = "snow"; }
        else
        {
            f.Ground = r.Pick(YardSynthSpec.GroundTextures);
            f.RoadSurface = r.Chance(0.6f) ? "asphalt" : "concrete";
            f.Background = r.Pick(new[] { "soil", "gravel", "grass" });
        }
        f.LineColor = r.Chance(0.5f) ? new Color(0.92f, 0.92f, 0.9f) : new Color(0.95f, 0.75f, 0.1f);
        f.GridLineSpacing = r.Chance(0.5f) ? r.U(10f, 20f) : 0f;

        // ── 배치 사각형: 화면에 보이는 땅 넓이에서 여백(기울기 대비)을 빼고, 가끔 줄여 배경이 보이게
        float viewH = f.OrthoSize * 2f, viewW = viewH * YardSynthSpec.Width / YardSynthSpec.Height;
        if (f.YawDeg % 180 != 0) (viewW, viewH) = (viewH, viewW);
        const float margin = 6f;
        float lw = (viewW - 2 * margin) * (r.Chance(0.6f) ? 1f : r.U(0.8f, 1f));
        float lh = (viewH - 2 * margin) * (r.Chance(0.6f) ? 1f : r.U(0.8f, 1f));
        float sx = (viewW - 2 * margin - lw) / 2f, sy = (viewH - 2 * margin - lh) / 2f;
        f.Layout = new Rect(-lw / 2 + r.U(-sx, sx), -lh / 2 + r.U(-sy, sy), lw, lh);

        MakeZones(f, r);
        foreach (var z in f.Zones) FillZone(f, z, r, oodBlocks);
        PlaceEquipment(f, r);

        int puddles = f.Weather == "rain" ? r.Next(2, YardSynthSpec.PuddlesMax + 1) : r.Next(0, YardSynthSpec.PuddlesMax + 1);
        for (int i = 0; i < puddles; i++)
        {
            var c = new Vector2(r.U(f.Layout.xMin, f.Layout.xMax), r.U(f.Layout.yMin, f.Layout.yMax));
            f.Puddles.Add(new YardPuddle { Pos = c, Radius = new Vector2(r.U(1.5f, 5f), r.U(1.2f, 3.5f)), AngleDeg = r.U(0f, 180f) });
        }
        return f;
    }

    // ───────────── 구역 ─────────────

    static void MakeZones(YardFrame f, System.Random r)
    {
        float w = r.U(YardSynthSpec.RoadWidthMin, YardSynthSpec.RoadWidthMax);
        f.RoadWidth = w;
        Rect inner = Poly2D.Shrink(f.Layout, w);   // 둘레 도로

        int MaxCount(float len) { int n = 1; while (n < 4 && (len - n * w) / (n + 1) >= YardSynthSpec.ZoneMinSize) n++; return n; }
        int cols = r.Next(1, MaxCount(inner.width) + 1), rows = r.Next(1, MaxCount(inner.height) + 1);
        float cw = (inner.width - (cols - 1) * w) / cols, ch = (inner.height - (rows - 1) * w) / rows;

        int k = 0;
        for (int j = 0; j < rows; j++)
            for (int i = 0; i < cols; i++)
            {
                var outer = new Rect(inner.xMin + i * (cw + w), inner.yMin + j * (ch + w), cw, ch);
                var z = new YardZone { Id = ((char)('A' + k++)).ToString(), Outer = outer };
                if (r.Chance(YardSynthSpec.LZoneChance))
                {
                    float nw = outer.width * r.U(0.3f, 0.45f), nh = outer.height * r.U(0.3f, 0.45f);
                    bool right = r.Chance(0.5f), top = r.Chance(0.5f);
                    z.Notch = new Rect(right ? outer.xMax - nw : outer.xMin, top ? outer.yMax - nh : outer.yMin, nw, nh);
                }
                z.Polygon = ZonePolygon(z);
                z.Area = Poly2D.Area(z.Polygon);
                z.TargetOccupancy = r.U(YardSynthSpec.OccupancyMin, YardSynthSpec.OccupancyMax);
                f.Zones.Add(z);
            }
    }

    /// <summary>구역 외곽선 (반시계). L자면 잘린 모서리를 따라 6각형</summary>
    static Vector2[] ZonePolygon(YardZone z)
    {
        Rect o = z.Outer;
        if (z.Notch == null) return Poly2D.RectPoly(o);
        Rect n = z.Notch.Value;
        bool right = n.xMax >= o.xMax - 1e-3f, top = n.yMax >= o.yMax - 1e-3f;
        // 사각형 꼭짓점 4개(반시계: 왼아래, 오아래, 오위, 왼위) 중 잘린 모서리를 3점으로 바꾼다
        var pts = new List<Vector2>();
        var corners = new[] { new Vector2(o.xMin, o.yMin), new Vector2(o.xMax, o.yMin), new Vector2(o.xMax, o.yMax), new Vector2(o.xMin, o.yMax) };
        int cut = (right, top) switch { (false, false) => 0, (true, false) => 1, (true, true) => 2, _ => 3 };
        for (int i = 0; i < 4; i++)
        {
            if (i != cut) { pts.Add(corners[i]); continue; }
            Vector2 c = corners[i];
            Vector2 inner = new(right ? n.xMin : n.xMax, top ? n.yMin : n.yMax);
            // 반시계로 돌 때: 앞 꼭짓점에서 오는 변 위의 점 → 안쪽 모서리 → 다음 꼭짓점으로 가는 변 위의 점
            Vector2 a, b;
            if (i == 0 || i == 2) { a = new Vector2(c.x, inner.y); b = new Vector2(inner.x, c.y); }   // 들어오는 변이 세로
            else { a = new Vector2(inner.x, c.y); b = new Vector2(c.x, inner.y); }                    // 들어오는 변이 가로
            pts.Add(a); pts.Add(inner); pts.Add(b);
        }
        return pts.ToArray();
    }

    static bool InZone(YardZone z, Vector2[][] parts)
    {
        Rect safe = Poly2D.Shrink(z.Outer, YardSynthSpec.ZoneEdgeMargin);
        foreach (var p in parts) if (!Poly2D.Inside(safe, p)) return false;
        if (z.Notch is Rect n)
        {
            var notch = new[] { Poly2D.RectPoly(n) };
            if (Poly2D.Near(parts, notch, YardSynthSpec.ZoneEdgeMargin)) return false;
        }
        return true;
    }

    // ───────────── 블록 ─────────────

    static void FillZone(YardFrame f, YardZone z, System.Random r, bool oodBlocks)
    {
        // 목표 적치율이 높으면 줄(띠)로 촘촘히, 낮으면 아무 데나 흩어 놓기
        if (z.TargetOccupancy > 0.45f) FillRows(f, z, r, oodBlocks);
        else FillRandom(f, z, r, oodBlocks);
    }

    static string PickType(System.Random r, bool oodBlocks) =>
        oodBlocks && r.Chance(0.45f) ? YardSynthSpec.OodBlockTypes[0] : r.Pick(YardSynthSpec.BlockTypes);

    static void FillRandom(YardFrame f, YardZone z, System.Random r, bool oodBlocks)
    {
        float baseAngle = r.Chance(0.5f) ? 0f : 90f;   // 구역 안 블록이 놓인 큰 방향
        var inZone = new List<YardBlock>();
        int fails = 0;
        const int maxFails = 50;
        while (z.OccupiedArea / z.Area < z.TargetOccupancy && fails < maxFails)
        {
            float sizeScale = Mathf.Lerp(1f, 0.45f, fails / (float)maxFails);   // 자꾸 실패하면 작은 블록으로
            var shape = YardBlockShape.Make(PickType(r, oodBlocks), r, sizeScale);
            float angle = baseAngle + r.U(-YardSynthSpec.BlockRotationMaxDeg, YardSynthSpec.BlockRotationMaxDeg) + (r.Chance(0.5f) ? 180f : 0f);
            Vector2? pos = RandomFit(z, shape, angle, inZone, r);
            if (pos == null) { fails++; continue; }
            AddBlock(f, z, inZone, shape, pos.Value, angle, r);
            fails = 0;
        }
    }

    /// <summary>
    /// 줄 채우기: 구역을 아래부터 띠로 나눠, 띠 높이에 맞는 블록을 왼쪽부터 간격 1 m로 붙여 놓는다.
    /// 띠 높이 9 ~ 22 m, 자리마다 후보 블록 10개 중 가장 잘 채우는 것. 회전은 ±3°로 작게 (촘촘히 놓인 실제 적치장처럼)
    /// </summary>
    static void FillRows(YardFrame f, YardZone z, System.Random r, bool oodBlocks)
    {
        bool alongX = z.Outer.width >= z.Outer.height ? r.Chance(0.7f) : r.Chance(0.3f);   // 줄 방향
        float baseAngle = alongX ? 0f : 90f;
        Rect safe = Poly2D.Shrink(z.Outer, YardSynthSpec.ZoneEdgeMargin);
        // 줄 방향을 u, 쌓는 방향을 v로 생각한다 (alongX면 u = x, v = y)
        float uMin = alongX ? safe.xMin : safe.yMin, uMax = alongX ? safe.xMax : safe.yMax;
        float vMin = alongX ? safe.yMin : safe.xMin, vMax = alongX ? safe.yMax : safe.xMax;
        var inZone = new List<YardBlock>();
        float g = YardSynthSpec.BlockGap;

        // 아주 촘촘한 구역은 사각 평블록 위주 (L형·곡블록은 외접 사각형을 덜 채워 90%에 못 간다)
        float flatBias = Mathf.InverseLerp(0.6f, 0.9f, z.TargetOccupancy) * 0.8f;
        float v = vMin;
        while (v < vMax - 5f && z.OccupiedArea / z.Area < z.TargetOccupancy)
        {
            float rowH = Mathf.Min(r.U(9f, 22f), vMax - v), u = uMin;
            bool any = false;
            while (u < uMax - 5f && z.OccupiedArea / z.Area < z.TargetOccupancy)
            {
                // 후보 10개 중 줄 높이 안에서 가장 크게 채우는 블록
                YardBlockShape best = null; float bestAngle = 0f, bestScore = -1f; Vector2[][] bestLocal = null; Rect bestLb = default;
                for (int c = 0; c < 10; c++)
                {
                    string type = r.Chance(flatBias) ? "flat" : PickType(r, oodBlocks);
                    // 평블록 절반은 폭을 줄 높이에 맞춰 만든다 (기울기 ±3°만큼 여유)
                    float fit = type == "flat" && r.Chance(0.5f + flatBias * 0.5f) ? rowH * 0.95f - 0.5f : 0f;
                    var shape = YardBlockShape.Make(type, r, r.U(0.35f, 1f), fit);
                    float angle = baseAngle + r.U(-3f, 3f) + (r.Chance(0.5f) ? 180f : 0f);
                    var local = WorldParts(shape, Vector2.zero, angle);
                    Rect lb = PartsBounds(local);
                    float bu = alongX ? lb.width : lb.height, bv = alongX ? lb.height : lb.width;
                    if (bv > rowH || u + bu > uMax) continue;
                    float score = shape.FootprintArea / (bu + g) * (bv / rowH);   // 줄 길이당 채우는 넓이
                    if (score > bestScore) { best = shape; bestAngle = angle; bestScore = score; bestLocal = local; bestLb = lb; }
                }
                if (best == null) break;
                float bu2 = alongX ? bestLb.width : bestLb.height;
                float cu = u - (alongX ? bestLb.xMin : bestLb.yMin), cv = v - (alongX ? bestLb.yMin : bestLb.xMin);
                var pos = alongX ? new Vector2(cu, cv) : new Vector2(cv, cu);
                if (Blocker(z, Offset(bestLocal, pos), inZone, out _))
                {
                    AddBlock(f, z, inZone, best, pos, bestAngle, r);
                    any = true;
                    u += bu2 + g;
                }
                else u += 2f;   // L자 구역의 잘린 모서리 등
            }
            v += (any ? rowH : 4f) + g;
        }
    }

    static void AddBlock(YardFrame f, YardZone z, List<YardBlock> inZone, YardBlockShape shape, Vector2 pos, float angle, System.Random r)
    {
        var parts = WorldParts(shape, pos, angle);
        var b = new YardBlock
        {
            InstanceId = f.Blocks.Count + 1,
            Zone = z,
            Shape = shape,
            Pos = pos,
            AngleDeg = angle,
            WorldParts = parts,
            Bounds = PartsBounds(parts),
            Paint = shape.Type == "superstructure" ? Color.Lerp(new Color(0.85f, 0.86f, 0.84f), r.Pick(Paints), r.U(0f, 0.2f)) : Jitter(r.Pick(Paints), r),
            Rust = r.Chance(0.4f) ? r.U(0.1f, 0.6f) : 0f,
        };
        f.Blocks.Add(b);
        inZone.Add(b);
        z.OccupiedArea += shape.FootprintArea;
        z.BlockCount++;
    }

    static Color Jitter(Color c, System.Random r)
    {
        float k = r.U(0.85f, 1.12f);
        return new Color(Mathf.Clamp01(c.r * k + r.U(-0.03f, 0.03f)), Mathf.Clamp01(c.g * k + r.U(-0.03f, 0.03f)), Mathf.Clamp01(c.b * k + r.U(-0.03f, 0.03f)));
    }

    static Vector2[][] WorldParts(YardBlockShape s, Vector2 pos, float angle)
    {
        var o = new Vector2[s.Parts.Length][];
        for (int i = 0; i < o.Length; i++) o[i] = Poly2D.Transform(s.Parts[i], pos, angle);
        return o;
    }

    static bool Fits(YardZone z, Vector2[][] parts, List<YardBlock> others) => Blocker(z, parts, others, out _);

    /// <summary>
    /// 이 자리에 놓을 수 있으면 true. 못 놓으면 false, 막은 블록이 있으면 blocker에 (구역 경계 때문이면 null).
    /// 외접 사각형이 간격보다 멀면 분리축 검사를 건너뛴다
    /// </summary>
    static bool Blocker(YardZone z, Vector2[][] parts, List<YardBlock> others, out YardBlock blocker)
    {
        blocker = null;
        if (!InZone(z, parts)) return false;
        Rect pb = PartsBounds(parts);
        float g = YardSynthSpec.BlockGap;
        foreach (var o in others)
        {
            Rect ob = o.Bounds;
            if (pb.xMin >= ob.xMax + g || ob.xMin >= pb.xMax + g || pb.yMin >= ob.yMax + g || ob.yMin >= pb.yMax + g) continue;
            if (Poly2D.Near(parts, o.WorldParts, g)) { blocker = o; return false; }
        }
        return true;
    }

    static Vector2? RandomFit(YardZone z, YardBlockShape s, float angle, List<YardBlock> others, System.Random r)
    {
        for (int t = 0; t < 40; t++)
        {
            var pos = new Vector2(r.U(z.Outer.xMin, z.Outer.xMax), r.U(z.Outer.yMin, z.Outer.yMax));
            var parts = WorldParts(s, pos, angle);
            if (Fits(z, parts, others)) return pos;
        }
        return null;
    }

    static Vector2[][] Offset(Vector2[][] parts, Vector2 d)
    {
        var o = new Vector2[parts.Length][];
        for (int i = 0; i < parts.Length; i++)
        {
            o[i] = new Vector2[parts[i].Length];
            for (int k = 0; k < parts[i].Length; k++) o[i][k] = parts[i][k] + d;
        }
        return o;
    }

    static Rect PartsBounds(Vector2[][] parts)
    {
        var all = new List<Vector2>();
        foreach (var p in parts) all.AddRange(p);
        return Poly2D.Bounds(all.ToArray());
    }

    // ───────────── 방해물 ─────────────

    static void PlaceEquipment(YardFrame f, System.Random r)
    {
        int n = r.Next(YardSynthSpec.EquipmentMin, YardSynthSpec.EquipmentMax + 1);
        var yellow = new[] { new Color(0.95f, 0.72f, 0.08f), new Color(0.92f, 0.45f, 0.1f), new Color(0.85f, 0.85f, 0.82f), new Color(0.2f, 0.45f, 0.75f) };
        for (int i = 0; i < n; i++)
        {
            double roll = r.NextDouble();
            var kind = roll < 0.3 ? EquipKind.Transporter : roll < 0.45 ? EquipKind.Crane : roll < 0.8 ? EquipKind.Person : EquipKind.Pile;
            for (int t = 0; t < 30; t++)
            {
                var e = new YardEquip
                {
                    Kind = kind,
                    Pos = new Vector2(r.U(f.Layout.xMin, f.Layout.xMax), r.U(f.Layout.yMin, f.Layout.yMax)),
                    AngleDeg = (r.Chance(0.5f) ? 0f : 90f) + r.U(-8f, 8f),
                    Color = r.Pick(yellow),
                };
                e.Size = kind switch
                {
                    EquipKind.Transporter => new Vector2(r.U(18f, 26f), r.U(5f, 7f)),
                    EquipKind.Crane => new Vector2(r.U(8f, 11f), r.U(4f, 5f)),
                    EquipKind.Person => new Vector2(0.5f, 0.5f),
                    _ => new Vector2(r.U(3f, 8f), r.U(2f, 5f)),
                };
                if (kind == EquipKind.Person) e.Color = r.Chance(0.5f) ? new Color(0.95f, 0.5f, 0.1f) : new Color(0.2f, 0.35f, 0.7f);
                if (kind == EquipKind.Pile) e.Color = r.Chance(0.5f) ? new Color(0.45f, 0.43f, 0.4f) : new Color(0.4f, 0.27f, 0.17f);
                if (kind == EquipKind.Crane)
                {
                    e.BoomLength = r.U(25f, 45f);
                    e.BoomPitchDeg = r.U(15f, 35f);
                    e.BoomYawDeg = r.U(0f, 360f);   // 붐은 블록 위로 지나가도 된다 (가림)
                }
                e.Footprint = Poly2D.Transform(Poly2D.RectPoly(new Rect(-e.Size.x / 2, -e.Size.y / 2, e.Size.x, e.Size.y)), e.Pos, e.AngleDeg);
                if (!Poly2D.Inside(f.Layout, e.Footprint)) continue;
                var fp = new[] { e.Footprint };
                bool hit = false;
                foreach (var b in f.Blocks) if (Poly2D.Near(fp, b.WorldParts, 0.5f)) { hit = true; break; }
                if (!hit) foreach (var o in f.Equipment) if (Poly2D.Near(e.Footprint, o.Footprint, 0.5f)) { hit = true; break; }
                if (hit) continue;
                f.Equipment.Add(e);
                break;
            }
        }
    }
}
