using System;
using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// 위에서 본 센터 평면도를 2D로 직접 그리는 UI Toolkit 요소 (렌더 텍스처 없이 → WebGL에서 카메라 하나 덜 그림).
/// 그리는 것: 건물 바닥, CenterLayout 구역, 보관 블록, 물품 든 선반(등급 색), 입고·출고 흐름선, 단계 점(번호), AGV들, 선택 선반, 보는 사람 위치·방향.
///
/// 좌표: 월드 x → 오른쪽, 월드 z → 위 (뒷벽 z 44가 위, 도크가 아래). 앞쪽(−z)에서 내려다보는 전체 보기 화면과 방향이 같다.
/// 비율은 유지하고 칸 가운데에 맞춘다.
/// </summary>
public class MinimapElement : VisualElement
{
    public event Action<int> StageClicked;   // CenterLayout.Stages 인덱스

    // Dashboard가 몇 프레임마다 채우고 MarkDirtyRepaint()를 부른다
    public bool HasViewer;
    public Vector3 ViewerPos;
    public Vector3 ViewerForward = Vector3.forward;
    public bool HasAgv;
    public Vector3 AgvPos;
    public readonly System.Collections.Generic.List<Vector3> Agvs = new();   // 보관 구역 AGV 여러 대
    public bool HasShelf;
    public Vector3 ShelfPos;
    public int SelectedStage = -1;
    public readonly System.Collections.Generic.List<(Vector3 pos, Color color)> ShelfMarks = new();   // 물품이 든 선반 (등급 색)

    const float StageDotRadius = 5f;
    const float ClickRadius = 14f;   // px. 이 안의 점을 누르면 그 단계로

    static readonly Color Floor    = new(1f, 1f, 1f, 0.06f);
    static readonly Color Outline  = new(1f, 1f, 1f, 0.25f);
    static readonly Color Kraft    = new Color32(0xC9, 0x9A, 0x5F, 0xFF);
    static readonly Color Yellow   = new Color32(0xFF, 0xC4, 0x00, 0xFF);
    static readonly Color Red      = new Color32(0xD9, 0x23, 0x1A, 0xFF);
    static readonly Color Agv      = new Color32(0xF0, 0x8A, 0x24, 0xFF);
    static readonly Color Viewer   = new Color32(0x4F, 0xC3, 0xF7, 0xFF);
    static readonly Color FlowIn   = new Color32(0x3D, 0xD6, 0x8C, 0xFF);
    static readonly Color FlowOut  = new Color32(0x4A, 0x9B, 0xFF, 0xFF);

    readonly Label[] stageLabels;

    public MinimapElement()
    {
        style.flexGrow = 1;
        generateVisualContent += Draw;

        // 단계 번호는 글자라 Painter2D로 못 그려서 Label을 위에 얹는다
        stageLabels = new Label[CenterLayout.Stages.Length];
        for (int i = 0; i < stageLabels.Length; i++)
        {
            var label = new Label(CenterLayout.Stages[i].Number.ToString()) { pickingMode = PickingMode.Ignore };
            label.style.position = Position.Absolute;
            label.style.fontSize = 10;
            label.style.color = Color.white;
            label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
            stageLabels[i] = label;
            Add(label);
        }

        RegisterCallback<GeometryChangedEvent>(_ => PlaceLabels());
        RegisterCallback<PointerDownEvent>(OnPointerDown);
    }

    // ───────────── 월드 ↔ 미니맵 좌표 ─────────────

    /// <summary>바닥 범위를 칸 안에 비율 유지로 맞추는 배율과 여백</summary>
    void Fit(out float scale, out Vector2 offset)
    {
        Rect r = contentRect;
        Rect b = CenterLayout.Bounds;
        scale = Mathf.Min(r.width / b.width, r.height / b.height);
        offset = new Vector2((r.width - b.width * scale) * 0.5f, (r.height - b.height * scale) * 0.5f);
    }

    Vector2 ToMap(float x, float z)
    {
        Fit(out float s, out Vector2 o);
        Rect b = CenterLayout.Bounds;
        return new Vector2(o.x + (x - b.xMin) * s, o.y + (b.yMax - z) * s);
    }

    Vector2 ToMap(Vector3 world) => ToMap(world.x, world.z);

    // ───────────── 그리기 ─────────────

    void Draw(MeshGenerationContext mgc)
    {
        if (contentRect.width < 1f || contentRect.height < 1f) return;
        var p = mgc.painter2D;
        Rect b = CenterLayout.Bounds;

        FillRect(p, ToMap(b.xMin, b.yMin), ToMap(b.xMax, b.yMax), Floor, Outline);

        foreach (var zone in CenterLayout.Zones)
        {
            Color c = ZoneColor(zone.Kind);
            FillRect(p, ToMap(zone.Area.xMin, zone.Area.yMin), ToMap(zone.Area.xMax, zone.Area.yMax),
                new Color(c.r, c.g, c.b, 0.28f), new Color(c.r, c.g, c.b, 0.8f));
        }

        // 보관 블록 (선반 12칸 묶음)
        for (int r = 0; r < StorageGrid.BlockRows; r++)
            for (int c = 0; c < StorageGrid.BlockCols; c++)
            {
                Rect k = StorageGrid.BlockRect(r, c);
                FillRect(p, ToMap(k.xMin, k.yMin), ToMap(k.xMax, k.yMax), new Color(0.27f, 0.45f, 0.8f, 0.7f), new Color(0f, 0f, 0f, 0f));
            }

        // 물품이 든 선반 (StoragePanel이 채움)
        foreach (var (pos, color) in ShelfMarks)
        {
            Vector2 m = ToMap(pos);
            FillRect(p, m - new Vector2(1.5f, 1.5f), m + new Vector2(1.5f, 1.5f), color, new Color(0f, 0f, 0f, 0f));
        }

        // 입고·출고 흐름선
        Polyline(p, CenterLayout.InboundFlow, FlowIn);
        Polyline(p, CenterLayout.OutboundFlow, FlowOut);

        // 단계 점
        for (int i = 0; i < CenterLayout.Stages.Length; i++)
        {
            bool selected = i == SelectedStage;
            Circle(p, ToMap(CenterLayout.Stages[i].Position), selected ? StageDotRadius + 2f : StageDotRadius,
                selected ? Yellow : Kraft, selected ? Color.white : new Color(0f, 0f, 0f, 0.5f));
        }

        if (HasAgv) AgvDot(p, AgvPos);
        foreach (var a in Agvs) AgvDot(p, a);

        if (HasShelf)
        {
            Vector2 s = ToMap(ShelfPos);
            FillRect(p, s - new Vector2(4f, 4f), s + new Vector2(4f, 4f), new Color(0f, 0f, 0f, 0f), Yellow);
        }

        if (HasViewer) DrawViewer(p);
    }

    /// <summary>보는 사람: 위치에 점 + 바라보는 방향으로 뾰족한 삼각형</summary>
    void DrawViewer(Painter2D p)
    {
        Vector2 c = ToMap(ViewerPos);
        Vector2 dir = new Vector2(ViewerForward.x, -ViewerForward.z);   // 화면 y는 아래로 → z를 뒤집음
        if (dir.sqrMagnitude < 1e-4f) dir = Vector2.down;
        dir.Normalize();
        Vector2 side = new Vector2(-dir.y, dir.x);

        p.fillColor = Viewer;
        p.BeginPath();
        p.MoveTo(c + dir * 11f);
        p.LineTo(c - dir * 4f + side * 6f);
        p.LineTo(c - dir * 4f - side * 6f);
        p.ClosePath();
        p.Fill();
    }

    void AgvDot(Painter2D p, Vector3 world)
    {
        Vector2 a = ToMap(world);
        FillRect(p, a - new Vector2(2.5f, 2.5f), a + new Vector2(2.5f, 2.5f), Agv, Color.black);
    }

    void Polyline(Painter2D p, Vector3[] points, Color color)
    {
        p.strokeColor = color;
        p.lineWidth = 2f;
        p.lineJoin = LineJoin.Round;
        p.BeginPath();
        p.MoveTo(ToMap(points[0]));
        for (int i = 1; i < points.Length; i++) p.LineTo(ToMap(points[i]));
        p.Stroke();
    }

    static void FillRect(Painter2D p, Vector2 a, Vector2 b, Color fill, Color stroke)
    {
        p.fillColor = fill;
        p.strokeColor = stroke;
        p.lineWidth = 1f;
        p.BeginPath();
        p.MoveTo(new Vector2(a.x, a.y));
        p.LineTo(new Vector2(b.x, a.y));
        p.LineTo(new Vector2(b.x, b.y));
        p.LineTo(new Vector2(a.x, b.y));
        p.ClosePath();
        p.Fill();
        p.Stroke();
    }

    static void Circle(Painter2D p, Vector2 c, float r, Color fill, Color stroke)
    {
        p.fillColor = fill;
        p.strokeColor = stroke;
        p.lineWidth = 1f;
        p.BeginPath();
        p.Arc(c, r, Angle.Degrees(0f), Angle.Degrees(360f));
        p.ClosePath();
        p.Fill();
        p.Stroke();
    }

    static Color ZoneColor(CenterLayout.ZoneKind kind) => kind switch
    {
        CenterLayout.ZoneKind.Dock => new Color(0.35f, 0.75f, 0.45f),
        CenterLayout.ZoneKind.Conveyor => new Color(0.75f, 0.75f, 0.75f),
        CenterLayout.ZoneKind.Storage => Kraft,
        CenterLayout.ZoneKind.Cold => new Color(0.55f, 0.8f, 0.95f),
        CenterLayout.ZoneKind.Cell => Yellow,
        CenterLayout.ZoneKind.Sort => new Color(0.4f, 0.6f, 1f),
        _ => Color.gray,
    };

    // ───────────── 번호 라벨 · 클릭 ─────────────

    void PlaceLabels()
    {
        for (int i = 0; i < stageLabels.Length; i++)
        {
            Vector2 m = ToMap(CenterLayout.Stages[i].Position);
            stageLabels[i].style.left = m.x + 4f;
            stageLabels[i].style.top = m.y - 15f;
        }
        MarkDirtyRepaint();
    }

    void OnPointerDown(PointerDownEvent evt)
    {
        Vector2 local = evt.localPosition;
        int best = -1;
        float bestSq = ClickRadius * ClickRadius;
        for (int i = 0; i < CenterLayout.Stages.Length; i++)
        {
            float sq = (ToMap(CenterLayout.Stages[i].Position) - local).sqrMagnitude;
            if (sq < bestSq) { bestSq = sq; best = i; }
        }
        if (best >= 0) StageClicked?.Invoke(best);
        evt.StopPropagation();
    }
}
