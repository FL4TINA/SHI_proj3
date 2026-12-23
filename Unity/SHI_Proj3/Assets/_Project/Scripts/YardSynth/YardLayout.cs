using System.Collections.Generic;
using UnityEngine;

// 한 장면(이미지 1장)의 무작위 구성. 순수 C#: 시드가 같으면 늘 같은 장면 (설명서 7장 재현성).
// 바닥 평면 좌표 Vector2(x, y) = 월드 (x, z). 카메라는 월드 원점 바로 위.
// 적치장 좌표(설명서 v0.4) = 월드 바닥 좌표 − Origin (Origin = 적치장 바닥 왼쪽 아래 모서리). 축 방향은 같다 (+x 오른쪽, +y 위, 반시계 각도).

public class YardZone
{
    public string Id;
    public Rect Outer;
    public Rect? Notch;            // L자 구역: 바깥 사각형에서 잘라낸 모서리 (그 자리는 도로)
    public Vector2[] Polygon;      // 반시계
    public List<Rect> Aisles = new();      // 구역 안 통로: 구역을 가로지르는 띠 (한 구역 안에서는 모두 같은 방향)
    public List<Rect> NoStorage = new();   // 적치 금지 구역
    public float Area, AisleArea, NoStorageArea;
    public float StorableArea => Area - AisleArea - NoStorageArea;
    public float TargetOccupancy;
    public float OccupiedArea;
    public int BlockCount;
}

public class YardBlock
{
    public int InstanceId;         // 인스턴스 마스크 값 (1부터)
    public string ShipId, BlockNo; // 가상 호선·블록 번호
    public YardZone Zone;
    public YardBlockShape Shape;
    public Vector2 Pos;            // 월드 바닥 좌표 (윤곽을 감싸는 사각형의 가운데)
    public float AngleDeg;         // 월드에서 블록 길이 축의 각도 (x축에서 반시계)
    public Vector2[][] WorldParts;
    public Rect Bounds;            // WorldParts 외접 사각형 (빠른 충돌 거르기)
    public Color Paint;
    public float Rust;             // 0 ~ 1
}

/// <summary>가상 운반 기록 1건 (하차). 위치·각도는 정답 + 오차, 적치장 좌표</summary>
public class YardLog
{
    public YardBlock Block;
    public string TransporterId;
    public Vector2 YardPos;
    public float AngleDeg;
    public System.DateTime Time;
}

public enum EquipKind { Transporter, Truck, Person, Pile, Crane }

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
    public string LayoutType, LayoutId;    // random | reference, 기준 적치장 이름 (랜덤이면 "")

    // 카메라
    public float OrthoSize;
    public int YawDeg;             // Unity 카메라 Y 회전 (위에서 볼 때 시계 방향)
    public float TiltDeg, TiltDirDeg;
    public float NoiseSigma;

    // 조명·날씨
    public float SunElevation, SunAzimuth;
    public string Weather;
    public float FogAmount;
    public string Extreme = "";    // "" | dense_fog | dark
    public bool Dark => Extreme == "dark";

    // 바닥
    public string Ground;          // 적치 구역 바닥 (images.csv ground_texture)
    public string RoadSurface;     // asphalt | concrete | snow
    public string Background;      // soil | gravel | grass | snow
    public Color LineColor;
    public float GridLineSpacing;  // 구역 안 구획선 간격 m (0 = 없음)

    public Vector2 Origin;         // 적치장 좌표 원점의 월드 바닥 좌표
    public Rect Layout;            // 적치장 바닥 = 도로 + 구역 (월드). 밖은 background
    public float RoadWidth;
    public List<YardZone> Zones = new();
    public List<YardBlock> Blocks = new();
    public List<YardLog> Logs = new();
    public List<YardEquip> Equipment = new();
    public List<YardPuddle> Puddles = new();

    public float Gsd => YardSynthSpec.Gsd(OrthoSize);
    public Vector2 ToYard(Vector2 world) => world - Origin;
    /// <summary>설명서 좌표계의 카메라 회전: 이미지 위쪽이 +y축에서 반시계로 돌아간 각도</summary>
    public int CamYawDeg => (360 - YawDeg) % 360;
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

    const float ViewMargin = 6f;    // 화면 가장자리 여백 m (기울기 3° × 높이 80 m ≈ 4.2 m 밀림 대비)

    public static YardFrame Generate(int index, int seed, string split)
    {
        var r = new System.Random(seed);
        bool ood = split == "test_ood";
        var f = new YardFrame { Index = index, Seed = seed, Split = split, ImageId = index.ToString("D6") };

        // 배치 종류: train은 랜덤 80 % + 기준 적치장 20 %, val·test는 기준 적치장, test_ood는 새 랜덤 배치
        bool reference = split == "val" || split == "test" || (split == "train" && r.Chance(YardSynthSpec.ReferenceRatioTrain));
        f.LayoutType = reference ? "reference" : "random";
        f.LayoutId = reference ? r.Pick(YardSynthSpec.ReferenceLayouts) : "";

        // test_ood: 학습에 없던 요소를 하나 이상 (블록 종류 · 눈 바닥 · 낮은 해)
        bool oodBlocks = false, oodSnow = false, oodLowSun = false;
        if (ood)
        {
            int guard = 0;
            while (!(oodBlocks || oodSnow || oodLowSun))
            {
                Guard(ref guard, "ood");
                oodBlocks = r.Chance(0.6f); oodSnow = r.Chance(0.5f); oodLowSun = r.Chance(0.5f);
            }
            if (oodBlocks) f.OodFactors.Add("superstructure");
            if (oodSnow) f.OodFactors.Add("snow");
            if (oodLowSun) f.OodFactors.Add("low_sun");
        }

        // ── 카메라 (기준 적치장은 아래에서 적치장 전체가 들어오게 다시 정한다)
        f.OrthoSize = r.U(YardSynthSpec.OrthoMin, YardSynthSpec.OrthoMax);
        f.YawDeg = r.Pick(YardSynthSpec.YawSteps);
        f.TiltDeg = r.U(0f, YardSynthSpec.TiltMaxDeg);
        f.TiltDirDeg = r.U(0f, 360f);
        f.NoiseSigma = r.U(YardSynthSpec.NoiseSigmaMin, YardSynthSpec.NoiseSigmaMax);

        // ── 날씨·조명. 극단 조건(짙은 안개·아주 어두움)은 장면의 약 8 %만
        f.Weather = r.Pick(YardSynthSpec.Weathers);
        f.SunElevation = oodLowSun ? r.U(YardSynthSpec.OodSunMin, YardSynthSpec.OodSunMax) : r.U(YardSynthSpec.SunElevationMin, YardSynthSpec.SunElevationMax);
        f.SunAzimuth = r.U(0f, 360f);
        bool extreme = r.Chance(YardSynthSpec.ExtremeChance);
        if (extreme) f.Extreme = f.Weather == "fog" ? "dense_fog" : "dark";
        f.FogAmount = f.Weather != "fog" ? 0f : extreme ? r.U(0.38f, 0.5f) : r.U(0.12f, 0.28f);

        if (reference) BuildReference(f, r);
        else BuildRandom(f, r, oodSnow);

        foreach (var z in f.Zones) FillZone(f, z, r, oodBlocks);
        AssignNumbers(f, r);
        MakeLogs(f, new System.Random(seed ^ 0x2c1b3c6d));
        PlaceEquipment(f, r);

        int puddles = f.Weather == "rain" ? r.Next(2, YardSynthSpec.PuddlesMax + 1) : r.Next(0, YardSynthSpec.PuddlesMax + 1);
        for (int i = 0; i < puddles; i++)
        {
            var c = new Vector2(r.U(f.Layout.xMin, f.Layout.xMax), r.U(f.Layout.yMin, f.Layout.yMax));
            f.Puddles.Add(new YardPuddle { Pos = c, Radius = new Vector2(r.U(1.5f, 5f), r.U(1.2f, 3.5f)), AngleDeg = r.U(0f, 180f) });
        }
        return f;
    }

    // ───────────── 랜덤 배치 ─────────────

    static void BuildRandom(YardFrame f, System.Random r, bool snow)
    {
        if (snow) { f.Ground = "snow"; f.RoadSurface = "snow"; f.Background = "snow"; }
        else
        {
            f.Ground = r.Pick(YardSynthSpec.GroundTextures);
            f.RoadSurface = r.Chance(0.6f) ? "asphalt" : "concrete";
            f.Background = r.Pick(new[] { "soil", "gravel", "grass" });
        }
        f.LineColor = r.Chance(0.5f) ? new Color(0.92f, 0.92f, 0.9f) : new Color(0.95f, 0.75f, 0.1f);
        f.GridLineSpacing = r.Chance(0.5f) ? r.U(10f, 20f) : 0f;

        // 배치 사각형: 화면에 보이는 땅 넓이에서 여백을 빼고, 가끔 줄여 배경이 보이게
        float viewH = f.OrthoSize * 2f, viewW = viewH * YardSynthSpec.Width / YardSynthSpec.Height;
        if (f.YawDeg % 180 != 0) (viewW, viewH) = (viewH, viewW);
        float lw = (viewW - 2 * ViewMargin) * (r.Chance(0.6f) ? 1f : r.U(0.8f, 1f));
        float lh = (viewH - 2 * ViewMargin) * (r.Chance(0.6f) ? 1f : r.U(0.8f, 1f));
        float sx = (viewW - 2 * ViewMargin - lw) / 2f, sy = (viewH - 2 * ViewMargin - lh) / 2f;
        f.Layout = new Rect(-lw / 2 + r.U(-sx, sx), -lh / 2 + r.U(-sy, sy), lw, lh);
        f.Origin = f.Layout.min;

        float w = r.U(YardSynthSpec.RoadWidthMin, YardSynthSpec.RoadWidthMax);
        f.RoadWidth = w;
        Rect inner = Poly2D.Shrink(f.Layout, w);   // 둘레 도로

        int MaxCount(float len) { int n = 1; while (n < 4 && (len - n * w) / (n + 1) >= YardSynthSpec.ZoneMinSize) n++; return n; }
        int cols = r.Next(1, MaxCount(inner.width) + 1), rows = r.Next(1, MaxCount(inner.height) + 1);
        float cw = (inner.width - (cols - 1) * w) / cols, ch = (inner.height - (rows - 1) * w) / rows;

        for (int j = 0; j < rows; j++)
            for (int i = 0; i < cols; i++)
            {
                var outer = new Rect(inner.xMin + i * (cw + w), inner.yMin + j * (ch + w), cw, ch);
                Rect? notch = null;
                if (r.Chance(YardSynthSpec.LZoneChance))
                {
                    float nw = outer.width * r.U(0.3f, 0.45f), nh = outer.height * r.U(0.3f, 0.45f);
                    bool right = r.Chance(0.5f), top = r.Chance(0.5f);
                    notch = new Rect(right ? outer.xMax - nw : outer.xMin, top ? outer.yMax - nh : outer.yMin, nw, nh);
                }
                var z = NewZone(f, outer, notch, r);
                RandomFeatures(z, r);
                FinishZone(z);
            }
    }

    static YardZone NewZone(YardFrame f, Rect outer, Rect? notch, System.Random r)
    {
        var z = new YardZone { Id = ((char)('A' + f.Zones.Count)).ToString(), Outer = outer, Notch = notch };
        z.Polygon = ZonePolygon(z);
        z.Area = Poly2D.Area(z.Polygon);
        z.TargetOccupancy = r.U(YardSynthSpec.OccupancyMin, YardSynthSpec.OccupancyMax);
        f.Zones.Add(z);
        return z;
    }

    static void FinishZone(YardZone z)
    {
        z.AisleArea = 0f; z.NoStorageArea = 0f;
        foreach (var a in z.Aisles) z.AisleArea += a.width * a.height;
        foreach (var n in z.NoStorage) z.NoStorageArea += n.width * n.height;
    }

    /// <summary>
    /// 구역 안 통로 0 ~ 2개(폭 4 ~ 6 m, 구역을 끝에서 끝까지 가로지르는 띠, 같은 방향)와 적치 금지 구역 0 ~ 2개(6 ~ 14 m 사각형).
    /// 통로·가장자리 사이에 블록 한 줄(12 m 이상)이 들어갈 자리를 남긴다. L자 구역의 통로는 잘린 모서리를 지나지 않는 높이에만
    /// </summary>
    static void RandomFeatures(YardZone z, System.Random r)
    {
        Rect o = z.Outer;
        double ra = r.NextDouble();
        int na = ra < 0.45 ? 0 : ra < 0.8 ? 1 : 2;
        bool horizontal = r.Chance(0.5f);   // true: x 방향으로 가로지르는 띠 (y 범위를 차지)
        float spanMin = horizontal ? o.yMin : o.xMin, spanMax = horizontal ? o.yMax : o.xMax;
        const float keep = 12f;
        for (int k = 0; k < na; k++)
            for (int t = 0; t < 20; t++)
            {
                float w = r.U(YardSynthSpec.AisleWidthMin, YardSynthSpec.AisleWidthMax);
                if (spanMax - spanMin < 2 * keep + w) break;
                float a0 = r.U(spanMin + keep, spanMax - keep - w), a1 = a0 + w;
                bool ok = true;
                foreach (var e in z.Aisles)
                {
                    float e0 = horizontal ? e.yMin : e.xMin, e1 = horizontal ? e.yMax : e.xMax;
                    if (a0 < e1 + keep && a1 > e0 - keep) { ok = false; break; }
                }
                if (ok && z.Notch is Rect n)
                {
                    float n0 = horizontal ? n.yMin : n.xMin, n1 = horizontal ? n.yMax : n.xMax;
                    if (a0 < n1 + 1f && a1 > n0 - 1f) ok = false;
                }
                if (!ok) continue;
                z.Aisles.Add(horizontal ? Rect.MinMaxRect(o.xMin, a0, o.xMax, a1) : Rect.MinMaxRect(a0, o.yMin, a1, o.yMax));
                break;
            }

        double rn = r.NextDouble();
        int nn = rn < 0.6 ? 0 : rn < 0.9 ? 1 : 2;
        for (int k = 0; k < nn; k++)
            for (int t = 0; t < 20; t++)
            {
                float w = r.U(6f, 14f), h = r.U(6f, 14f);
                if (w > o.width * 0.5f || h > o.height * 0.5f) continue;
                // 가장자리·모서리에 붙는 경우가 많게
                float x = r.Chance(0.5f) ? (r.Chance(0.5f) ? o.xMin : o.xMax - w) : r.U(o.xMin, o.xMax - w);
                float y = r.Chance(0.5f) ? (r.Chance(0.5f) ? o.yMin : o.yMax - h) : r.U(o.yMin, o.yMax - h);
                var rect = new Rect(x, y, w, h);
                if (Overlaps(rect, z, 1f)) continue;
                z.NoStorage.Add(rect);
                break;
            }
    }

    /// <summary>사각형이 구역의 잘린 모서리·통로·금지 구역과 gap 안으로 겹치면 true</summary>
    static bool Overlaps(Rect a, YardZone z, float gap)
    {
        bool Hit(Rect b) => a.xMin < b.xMax + gap && b.xMin < a.xMax + gap && a.yMin < b.yMax + gap && b.yMin < a.yMax + gap;
        if (z.Notch is Rect n && Hit(n)) return true;
        foreach (var e in z.Aisles) if (Hit(e)) return true;
        foreach (var e in z.NoStorage) if (Hit(e)) return true;
        return false;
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
            Vector2 a, b;
            if (i == 0 || i == 2) { a = new Vector2(c.x, inner.y); b = new Vector2(inner.x, c.y); }   // 들어오는 변이 세로
            else { a = new Vector2(inner.x, c.y); b = new Vector2(c.x, inner.y); }                    // 들어오는 변이 가로
            pts.Add(a); pts.Add(inner); pts.Add(b);
        }
        return pts.ToArray();
    }

    // ───────────── 기준 적치장 (바닥 모양 고정, 블록 배치만 랜덤) ─────────────

    class ZoneDef
    {
        public Rect Outer; public Rect? Notch;
        public Rect[] Aisles = new Rect[0], NoStorage = new Rect[0];
    }

    class RefDef
    {
        public Vector2 Size;
        public string[] Grounds; public string Road, Background;
        public Color Line; public float Grid, RoadWidth;
        public ZoneDef[] Zones;
    }

    static Rect R(float x0, float y0, float x1, float y1) => Rect.MinMaxRect(x0, y0, x1, y1);

    /// <summary>
    /// REF_A 150 × 104 m: 구역 3열 × 2줄 (37 × 37 m), 둘레 도로 10 m · 사이 도로 9·10 m, 흰 구획선 15 m 간격
    /// REF_B 130 × 120 m: 구역 2 × 2 (47 × 42 m), 도로 12 m, 노란 구획선
    /// 좌표는 적치장 좌표(m, 왼쪽 아래 원점). 팀이 실제 적치장 도면을 주면 여기만 바꾼다 TODO(팀 확정)
    /// </summary>
    static RefDef Reference(string id) => id switch
    {
        "REF_A" => new RefDef
        {
            Size = new Vector2(150f, 104f), Grounds = new[] { "concrete", "concrete_wet" }, Road = "asphalt", Background = "grass",
            Line = new Color(0.92f, 0.92f, 0.9f), Grid = 15f, RoadWidth = 10f,
            Zones = new[]
            {
                new ZoneDef { Outer = R(10f, 10f, 47.33f, 47f), Aisles = new[] { R(26.2f, 10f, 31.2f, 47f) } },
                new ZoneDef { Outer = R(56.33f, 10f, 93.67f, 47f), NoStorage = new[] { R(56.33f, 10f, 66.33f, 18f) } },
                new ZoneDef { Outer = R(102.67f, 10f, 140f, 47f) },
                new ZoneDef { Outer = R(10f, 57f, 47.33f, 94f), Notch = R(32.33f, 79f, 47.33f, 94f) },
                new ZoneDef { Outer = R(56.33f, 57f, 93.67f, 94f), Aisles = new[] { R(56.33f, 73f, 93.67f, 78f) } },
                new ZoneDef { Outer = R(102.67f, 57f, 140f, 94f), NoStorage = new[] { R(130f, 84f, 140f, 94f) } },
            },
        },
        _ => new RefDef
        {
            Size = new Vector2(130f, 120f), Grounds = new[] { "concrete", "concrete_wet", "asphalt" }, Road = "concrete", Background = "gravel",
            Line = new Color(0.95f, 0.75f, 0.1f), Grid = 0f, RoadWidth = 12f,
            Zones = new[]
            {
                new ZoneDef { Outer = R(12f, 12f, 59f, 54f), Aisles = new[] { R(25f, 12f, 30f, 54f), R(42f, 12f, 47f, 54f) } },
                new ZoneDef { Outer = R(71f, 12f, 118f, 54f), NoStorage = new[] { R(71f, 12f, 81f, 22f), R(108f, 44f, 118f, 54f) } },
                new ZoneDef { Outer = R(12f, 66f, 59f, 108f), Notch = R(12f, 90f, 30f, 108f) },
                new ZoneDef { Outer = R(71f, 66f, 118f, 108f), Aisles = new[] { R(71f, 84f, 118f, 89.5f) }, NoStorage = new[] { R(106f, 66f, 118f, 74f) } },
            },
        },
    };

    static void BuildReference(YardFrame f, System.Random r)
    {
        var d = Reference(f.LayoutId);
        f.Ground = r.Pick(d.Grounds);
        if (f.Weather == "rain" && f.Ground == "concrete") f.Ground = "concrete_wet";
        f.RoadSurface = d.Road;
        f.Background = d.Background;
        f.LineColor = d.Line;
        f.GridLineSpacing = d.Grid;
        f.RoadWidth = d.RoadWidth;

        // 적치장 전체가 화면에 들어오는 배율 (세로로 돌린 장면은 더 멀리서)
        bool turned = f.YawDeg % 180 != 0;
        float ex = turned ? d.Size.y : d.Size.x, ey = turned ? d.Size.x : d.Size.y;   // 화면 가로·세로 방향의 적치장 길이
        float need = Mathf.Max((ey + 2 * ViewMargin) / 2f, (ex + 2 * ViewMargin) * YardSynthSpec.Height / (2f * YardSynthSpec.Width));
        f.OrthoSize = r.U(Mathf.Max(YardSynthSpec.OrthoMin, need), YardSynthSpec.OrthoMax);
        float viewH = f.OrthoSize * 2f, viewW = viewH * YardSynthSpec.Width / YardSynthSpec.Height;
        if (turned) (viewW, viewH) = (viewH, viewW);   // 적치장 x·y 방향으로 보이는 넓이
        float sx = Mathf.Max(0f, (viewW - d.Size.x) / 2f - ViewMargin), sy = Mathf.Max(0f, (viewH - d.Size.y) / 2f - ViewMargin);
        var camYard = new Vector2(d.Size.x / 2f + r.U(-sx, sx), d.Size.y / 2f + r.U(-sy, sy));
        f.Origin = -camYard;                       // 카메라(월드 원점)가 적치장 좌표 camYard 위
        f.Layout = new Rect(f.Origin, d.Size);

        foreach (var zd in d.Zones)
        {
            Rect Shift(Rect q) => new(q.position + f.Origin, q.size);
            var z = NewZone(f, Shift(zd.Outer), zd.Notch is Rect n ? Shift(n) : (Rect?)null, r);
            foreach (var a in zd.Aisles) z.Aisles.Add(Shift(a));
            foreach (var a in zd.NoStorage) z.NoStorage.Add(Shift(a));
            FinishZone(z);
        }
    }

    // ───────────── 블록 ─────────────

    static bool InZone(YardZone z, Vector2[][] parts)
    {
        float m = YardSynthSpec.ZoneEdgeMargin;
        Rect safe = Poly2D.Shrink(z.Outer, m);
        foreach (var p in parts) if (!Poly2D.Inside(safe, p)) return false;
        if (z.Notch is Rect n && Poly2D.Near(parts, new[] { Poly2D.RectPoly(n) }, m)) return false;
        foreach (var a in z.Aisles) if (Poly2D.Near(parts, new[] { Poly2D.RectPoly(a) }, m)) return false;
        foreach (var a in z.NoStorage) if (Poly2D.Near(parts, new[] { Poly2D.RectPoly(a) }, m)) return false;
        return true;
    }

    static void FillZone(YardFrame f, YardZone z, System.Random r, bool oodBlocks)
    {
        // 목표 적치율이 높으면 줄(띠)로 촘촘히, 낮으면 아무 데나 흩어 놓기
        if (z.TargetOccupancy > 0.45f) FillRows(f, z, r, oodBlocks);
        else FillRandom(f, z, r, oodBlocks);
    }

    static float Occupancy(YardZone z) => z.StorableArea > 1f ? z.OccupiedArea / z.StorableArea : 1f;

    static string PickType(System.Random r, bool oodBlocks) =>
        oodBlocks && r.Chance(0.45f) ? YardSynthSpec.OodBlockTypes[0] : r.Pick(YardSynthSpec.BlockTypes);

    /// <summary>윤곽: 평블록은 사각형 위주, 곡블록은 곡선 윤곽 위주</summary>
    static string PickOutline(string type, System.Random r)
    {
        double x = r.NextDouble();
        if (type == "curved") return x < 0.5 ? "arc" : x < 0.7 ? "rect" : x < 0.9 ? "chamfered" : "l_shape";
        return x < 0.45 ? "rect" : x < 0.65 ? "chamfered" : x < 0.9 ? "l_shape" : "arc";
    }

    static void FillRandom(YardFrame f, YardZone z, System.Random r, bool oodBlocks)
    {
        float baseAngle = r.Chance(0.5f) ? 0f : 90f;   // 구역 안 블록이 놓인 큰 방향
        var inZone = new List<YardBlock>();
        int fails = 0;
        const int maxFails = 50;
        int guard = 0;
        while (Occupancy(z) < z.TargetOccupancy && fails < maxFails)
        {
            Guard(ref guard, "FillRandom");
            float sizeScale = Mathf.Lerp(1f, 0f, fails / (float)maxFails);   // 자꾸 실패하면 작은 블록으로
            string type = PickType(r, oodBlocks);
            var shape = YardBlockShape.Make(type, PickOutline(type, r), r, sizeScale);
            float angle = baseAngle + r.U(-YardSynthSpec.BlockRotationMaxDeg, YardSynthSpec.BlockRotationMaxDeg) + (r.Chance(0.5f) ? 180f : 0f);
            Vector2? pos = RandomFit(z, shape, angle, inZone, r);
            if (pos == null) { fails++; continue; }
            AddBlock(f, z, inZone, shape, pos.Value, angle, r);
            fails = 0;
        }
    }

    /// <summary>
    /// 줄 채우기: 구역을 아래부터 띠로 나눠, 띠 높이에 맞는 블록을 왼쪽부터 간격 1 m로 붙여 놓는다.
    /// 띠 높이 11.5 ~ 17.5 m, 자리마다 후보 블록 10개 중 가장 잘 채우는 것. 회전은 ±3°로 작게.
    /// 줄과 나란한 통로는 건너뛰고, 가로지르는 통로·금지 구역은 자리 검사에서 걸러진다
    /// </summary>
    static void FillRows(YardFrame f, YardZone z, System.Random r, bool oodBlocks)
    {
        bool alongX = z.Aisles.Count > 0
            ? z.Aisles[0].width >= z.Outer.width - 0.01f ? r.Chance(0.8f) : r.Chance(0.2f)   // 줄은 통로와 나란한 쪽이 흔하다
            : z.Outer.width >= z.Outer.height ? r.Chance(0.7f) : r.Chance(0.3f);
        float baseAngle = alongX ? 0f : 90f;
        float m = YardSynthSpec.ZoneEdgeMargin;
        Rect safe = Poly2D.Shrink(z.Outer, m);
        float uMin = alongX ? safe.xMin : safe.yMin, uMax = alongX ? safe.xMax : safe.yMax;
        float vMin = alongX ? safe.yMin : safe.xMin, vMax = alongX ? safe.yMax : safe.xMax;
        var bands = new List<Vector2>();   // 줄과 나란한 통로의 v 범위
        foreach (var a in z.Aisles)
        {
            bool parallel = alongX ? a.width >= z.Outer.width - 0.01f : a.height >= z.Outer.height - 0.01f;
            if (parallel) bands.Add(alongX ? new Vector2(a.yMin, a.yMax) : new Vector2(a.xMin, a.xMax));
        }
        var inZone = new List<YardBlock>();
        float g = YardSynthSpec.BlockGap;
        const float rowMin = 11.5f;

        // 아주 촘촘한 구역은 사각 평블록 위주 (L형·곡선 윤곽은 감싸는 사각형을 덜 채운다)
        float flatBias = Mathf.InverseLerp(0.6f, 0.9f, z.TargetOccupancy) * 0.8f;
        float v = vMin;
        int guard = 0;
        while (v < vMax - rowMin && Occupancy(z) < z.TargetOccupancy)
        {
            Guard(ref guard, "FillRows v");
            float rowH = Mathf.Min(r.U(rowMin, 17.5f), vMax - v);
            bool skip = false;
            foreach (var bnd in bands)
            {
                if (!(v < bnd.y + m && v + rowH > bnd.x - m)) continue;
                if (bnd.x - m - v >= rowMin) rowH = bnd.x - m - v;     // 통로 앞까지만
                // 통로 건너편부터. 0.01 m 더 가야 한다: 딱 bnd.y + m에 두면 부동소수 반올림으로 다음 바퀴에도 "겹침"으로 보여 무한 반복
                else { v = bnd.y + m + 0.01f; skip = true; break; }
            }
            if (skip) continue;
            float u = uMin;
            bool any = false;
            while (u < uMax - 10f && Occupancy(z) < z.TargetOccupancy)
            {
                Guard(ref guard, "FillRows u");
                YardBlockShape best = null; float bestAngle = 0f, bestScore = -1f; Vector2[][] bestLocal = null; Rect bestLb = default;
                for (int c = 0; c < 10; c++)
                {
                    bool plain = r.Chance(flatBias);
                    string type = plain ? "flat" : PickType(r, oodBlocks);
                    string outline = plain ? "rect" : PickOutline(type, r);
                    // 사각·팔각 평블록 절반은 폭을 줄 높이에 맞춰 만든다 (기울기 ±3°만큼 여유)
                    float fit = type == "flat" && (outline == "rect" || outline == "chamfered") && r.Chance(0.5f + flatBias * 0.5f) ? rowH * 0.95f - 1.2f : 0f;
                    var shape = YardBlockShape.Make(type, outline, r, r.U(0.2f, 1f), fit);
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
                else u += 2f;   // 가로지르는 통로·금지 구역·잘린 모서리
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

    /// <summary>적치장 좌표의 블록 회전: 대칭 윤곽(사각·팔각)은 (−90, 90], 방향이 있는 윤곽(L형·곡선)은 (−180, 180]</summary>
    public static float YardAngle(YardBlock b)
    {
        float a = b.AngleDeg;
        bool symmetric = b.Shape.Outline == "rect" || b.Shape.Outline == "chamfered";
        float period = symmetric ? 180f : 360f;
        float half = period / 2f;
        a %= period;
        if (a > half) a -= period;
        if (a <= -half) a += period;
        return a;
    }

    // ───────────── 호선·블록 번호, 가상 운반 기록 ─────────────

    /// <summary>장면마다 호선 1 ~ 3척, 블록 번호 B + 구역 숫자 1 ~ 6 + 두 자리 (호선 안에서 겹치지 않게). 모두 가상 값</summary>
    static void AssignNumbers(YardFrame f, System.Random r)
    {
        int nShips = r.Next(1, 4);
        var ships = new List<string>();
        int guard = 0;
        while (ships.Count < nShips)
        {
            Guard(ref guard, "ships");
            string s = $"H{r.Next(24, 27)}{r.Next(1, 41):00}";
            if (!ships.Contains(s)) ships.Add(s);
        }
        var used = new HashSet<string>();
        foreach (var b in f.Blocks)
        {
            b.ShipId = r.Pick(ships);
            string no;
            do { no = $"B{r.Next(1, 7)}{r.Next(0, 100):00}"; Guard(ref guard, "block_no"); } while (!used.Add(b.ShipId + no));
            b.BlockNo = no;
        }
    }

    /// <summary>블록마다 하차 기록 1건: 위치 = 정답 + N(0, 1 m), 각도 = 정답 + N(0, 1.5°), 약 2 %는 빠뜨림. 시각은 놓은 순서대로</summary>
    static void MakeLogs(YardFrame f, System.Random r)
    {
        var day = new System.DateTime(2026, 3, 2, 7, 0, 0).AddDays(r.Next(0, 270));
        var t = day.AddMinutes(r.Next(0, 60));
        int fleet = r.Next(3, 9);
        foreach (var b in f.Blocks)
        {
            t = t.AddMinutes(r.Next(4, 35));
            var log = new YardLog
            {
                Block = b,
                TransporterId = $"TP-{r.Next(1, fleet + 1):00}",
                YardPos = f.ToYard(b.Pos) + new Vector2(r.Gauss(), r.Gauss()) * YardSynthSpec.LogNoiseStdM,
                AngleDeg = YardAngle(b) + r.Gauss() * 1.5f,
                Time = t,
            };
            if (r.Chance(YardSynthSpec.LogMissingRatio)) continue;   // 기록 누락
            f.Logs.Add(log);
        }
    }

    /// <summary>무한 반복 방지: 정상이면 절대 닿지 않는 횟수에서 예외 (편집기가 멈추지 않게)</summary>
    static void Guard(ref int n, string where)
    {
        if (++n > 200000) throw new System.InvalidOperationException("YardLayout 반복이 끝나지 않음: " + where);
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

    /// <summary>
    /// 이 자리에 놓을 수 있으면 true. 못 놓으면 false, 막은 블록이 있으면 blocker에 (구역 경계·통로 때문이면 null).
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
            if (Blocker(z, WorldParts(s, pos, angle), others, out _)) return pos;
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

    // ───────────── 장비·방해물 ─────────────

    /// <summary>
    /// 0 ~ 4개, 트랜스포터 중심 (설명서 가중치 트랜스포터 0.70 · 트럭 0.15 · 사람/자재 0.10 · 크레인 0.05).
    /// 크레인은 장면 단위로 4 %만 (물건 단위 5 %로 뽑으면 장면의 약 10 %에 나와 설명서 기준 5 %를 넘는다)
    /// </summary>
    static void PlaceEquipment(YardFrame f, System.Random r)
    {
        int n = r.Next(YardSynthSpec.EquipmentMin, YardSynthSpec.EquipmentMax + 1);
        bool crane = r.Chance(YardSynthSpec.CraneSceneChance);
        if (crane && n == 0) n = 1;
        var bodyColors = new[] { new Color(0.95f, 0.72f, 0.08f), new Color(0.92f, 0.45f, 0.1f), new Color(0.85f, 0.85f, 0.82f), new Color(0.2f, 0.45f, 0.75f) };
        float wSum = YardSynthSpec.WTransporter + YardSynthSpec.WTruck + YardSynthSpec.WPersonOrMaterial;
        for (int i = 0; i < n; i++)
        {
            EquipKind kind;
            if (crane && i == 0) kind = EquipKind.Crane;
            else
            {
                double roll = r.NextDouble() * wSum;
                kind = roll < YardSynthSpec.WTransporter ? EquipKind.Transporter
                    : roll < YardSynthSpec.WTransporter + YardSynthSpec.WTruck ? EquipKind.Truck
                    : r.Chance(0.5f) ? EquipKind.Person : EquipKind.Pile;
            }
            for (int t = 0; t < 30; t++)
            {
                var e = new YardEquip
                {
                    Kind = kind,
                    Pos = new Vector2(r.U(f.Layout.xMin, f.Layout.xMax), r.U(f.Layout.yMin, f.Layout.yMax)),
                    AngleDeg = (r.Chance(0.5f) ? 0f : 90f) + r.U(-8f, 8f),
                    Color = r.Pick(bodyColors),
                };
                e.Size = kind switch
                {
                    EquipKind.Transporter => new Vector2(r.U(18f, 26f), r.U(5f, 7f)),
                    EquipKind.Truck => new Vector2(r.U(9f, 12f), r.U(2.4f, 2.6f)),
                    EquipKind.Crane => new Vector2(r.U(8f, 11f), r.U(4f, 5f)),
                    EquipKind.Person => new Vector2(0.5f, 0.5f),
                    _ => new Vector2(r.U(3f, 8f), r.U(2f, 5f)),
                };
                if (kind == EquipKind.Person) e.Color = r.Chance(0.5f) ? new Color(0.95f, 0.5f, 0.1f) : new Color(0.2f, 0.35f, 0.7f);
                if (kind == EquipKind.Pile) e.Color = r.Chance(0.5f) ? new Color(0.45f, 0.43f, 0.4f) : new Color(0.4f, 0.27f, 0.17f);
                if (kind == EquipKind.Truck) e.Color = r.Pick(new[] { new Color(0.85f, 0.85f, 0.83f), new Color(0.2f, 0.35f, 0.65f), new Color(0.7f, 0.15f, 0.12f) });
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
