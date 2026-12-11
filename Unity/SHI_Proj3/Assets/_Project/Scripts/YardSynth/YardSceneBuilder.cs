using System.Collections.Generic;
using UnityEngine;

/// <summary>마스크 렌더에서 이 렌더러를 무엇으로 칠할지</summary>
public class YardTagged
{
    public Renderer Renderer;
    public int InstanceId;      // 블록만 1 이상, 나머지 0
    public byte Class;          // YardSynthSpec.Cls*
    public bool RgbOnly;        // 구획선·물웅덩이·배경: RGB에만 그리고 마스크에서는 아래 바닥 클래스가 보이게
}

/// <summary>
/// YardFrame(무작위 장면 값)을 실제 GameObject로 만든다. 장면마다 Build → 촬영 → Clear.
/// 모든 메시·머티리얼은 여기서 만들고 Clear에서 지운다 (수천 장을 돌려도 메모리가 쌓이지 않게)
/// </summary>
public class YardSceneBuilder
{
    readonly Shader lit;
    GameObject root;
    readonly List<Object> owned = new();
    public readonly List<YardTagged> Tagged = new();

    public YardSceneBuilder()
    {
        lit = Shader.Find("Universal Render Pipeline/Lit");
    }

    public void Build(YardFrame f, Camera cam, Light sun)
    {
        Clear();
        root = new GameObject($"Yard_{f.ImageId}");
        var rng = new System.Random(f.Seed * 31 + 7);   // 색조·UV 위치 같은 겉모습 값 (장면 구성과 따로)

        SetupCamera(f, cam);
        SetupLighting(f, sun);

        bool rain = f.Weather == "rain";
        float wet = rain ? 0.3f : 0f;

        // 배경 (구역·도로 밖 땅): 화면보다 넉넉히
        float big = f.OrthoSize * 4f;
        var bgMat = GroundMat(f.Background, rng, 0.85f, 0.1f + wet);
        Add(Poly("Background", Poly2D.RectPoly(new Rect(-big, -big, 2 * big, 2 * big)), -0.05f, bgMat), 0, YardSynthSpec.ClsBackground, rgbOnly: true);

        // 도로 = 배치 사각형 전체 (구역 바닥이 그 위를 덮는다)
        var roadMat = GroundMat(f.RoadSurface, rng, 1f, (f.RoadSurface == "asphalt" ? 0.2f : 0.15f) + wet);
        Add(Poly("Road", Poly2D.RectPoly(f.Layout), 0f, roadMat), 0, YardSynthSpec.ClsRoad);

        // 적치 구역 바닥
        bool groundWet = f.Ground == "concrete_wet";
        var zoneMat = GroundMat(f.Ground, rng, groundWet ? 0.62f : 1f, (groundWet ? 0.7f : 0.15f) + wet);
        foreach (var z in f.Zones) Add(Poly($"Zone_{z.Id}", z.Polygon, 0.02f, zoneMat), 0, YardSynthSpec.ClsStorageFree);

        // 구획선 (흰색·노란색): 마스크에서는 구역 바닥으로 보이게 RgbOnly
        var lineMat = Mat(f.LineColor * (f.Ground == "snow" ? 0.85f : 1f), null, 1f, 0.3f, 0f);
        var lines = new List<(Vector2, Vector2)>();
        foreach (var z in f.Zones)
        {
            for (int i = 0; i < z.Polygon.Length; i++) lines.Add((z.Polygon[i], z.Polygon[(i + 1) % z.Polygon.Length]));
            if (f.GridLineSpacing > 0f && z.Notch == null)
                for (float x = z.Outer.xMin + f.GridLineSpacing; x < z.Outer.xMax - 2f; x += f.GridLineSpacing)
                    lines.Add((new Vector2(x, z.Outer.yMin), new Vector2(x, z.Outer.yMax)));
        }
        Add(Mesh("Lines", LineMesh(lines, 0.3f, 0.04f), lineMat), 0, YardSynthSpec.ClsStorageFree, rgbOnly: true);

        // 물웅덩이
        var puddleMat = Mat(new Color(0.16f, 0.17f, 0.18f), null, 1f, 0.92f, 0f);
        foreach (var p in f.Puddles)
        {
            var pts = new Vector2[24];
            for (int i = 0; i < pts.Length; i++)
            {
                float a = i * Mathf.PI * 2f / pts.Length;
                pts[i] = new Vector2(Mathf.Cos(a) * p.Radius.x, Mathf.Sin(a) * p.Radius.y);
            }
            Add(Poly("Puddle", Poly2D.Transform(pts, p.Pos, p.AngleDeg), 0.03f, puddleMat), 0, YardSynthSpec.ClsStorageFree, rgbOnly: true);
        }

        // 블록
        foreach (var b in f.Blocks)
        {
            Color paint = Color.Lerp(b.Paint, new Color(0.42f, 0.24f, 0.12f), b.Rust);
            var m = Mat(paint, YardTextures.Get("block"), YardTextures.TileMeters("block"), rng.U(0.15f, 0.4f) + wet * 0.5f, rng.U(0.1f, 0.35f), rng);
            var go = Mesh($"Block_{b.InstanceId:000}_{b.Shape.Type}", YardMeshes.Block(b.Shape.Layers, b.Shape.LayerHeights), m);
            go.transform.SetPositionAndRotation(new Vector3(b.Pos.x, 0.02f, b.Pos.y), Rot(b.AngleDeg));
            Add(go, b.InstanceId, YardSynthSpec.ClsBlock);
        }

        foreach (var e in f.Equipment) BuildEquipment(e, rng);
    }

    /// <summary>바닥 평면 각도(반시계, x → y)를 Unity Y축 회전으로. Unity는 위에서 볼 때 +Y 회전이 시계 방향</summary>
    static Quaternion Rot(float angleDeg) => Quaternion.Euler(0f, -angleDeg, 0f);

    // ───────────── 카메라·조명 ─────────────

    static void SetupCamera(YardFrame f, Camera cam)
    {
        cam.orthographic = true;
        cam.orthographicSize = f.OrthoSize;
        cam.aspect = YardSynthSpec.Width / (float)YardSynthSpec.Height;
        cam.nearClipPlane = 1f;
        cam.farClipPlane = YardSynthSpec.CameraHeight + 80f;
        // 수직으로 내려다보고(X 90°), 화면 위쪽이 yaw 방향. 그다음 임의 방향으로 0 ~ 3° 기울임
        Quaternion down = Quaternion.Euler(90f, f.YawDeg, 0f);
        float d = f.TiltDirDeg * Mathf.Deg2Rad;
        Quaternion tilt = Quaternion.AngleAxis(f.TiltDeg, new Vector3(Mathf.Cos(d), 0f, Mathf.Sin(d)));
        cam.transform.SetPositionAndRotation(new Vector3(0f, YardSynthSpec.CameraHeight, 0f), tilt * down);
    }

    static void SetupLighting(YardFrame f, Light sun)
    {
        sun.type = LightType.Directional;
        sun.transform.rotation = Quaternion.Euler(f.SunElevation, f.SunAzimuth, 0f);
        sun.shadows = LightShadows.Soft;
        float low = Mathf.InverseLerp(30f, 10f, f.SunElevation);   // 해가 낮으면 노랗게
        sun.color = Color.Lerp(new Color(1f, 0.97f, 0.92f), new Color(1f, 0.8f, 0.6f), low);
        float intensity, shadow;
        Color amb;
        (intensity, shadow, amb) = f.Weather switch
        {
            "overcast" => (0.55f, 0.35f, new Color(0.62f, 0.64f, 0.67f)),
            "fog" => (0.9f, 0.5f, new Color(0.6f, 0.62f, 0.64f)),
            "rain" => (0.45f, 0.3f, new Color(0.5f, 0.52f, 0.56f)),
            _ => (1.9f, 0.92f, new Color(0.42f, 0.46f, 0.53f)),
        };
        sun.intensity = intensity;
        sun.shadowStrength = shadow;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = amb;
        RenderSettings.fog = f.FogAmount > 0f;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = new Color(0.78f, 0.8f, 0.82f);
        RenderSettings.fogStartDistance = 0f;
        RenderSettings.fogEndDistance = f.FogAmount > 0f ? YardSynthSpec.CameraHeight / f.FogAmount : 10000f;   // 바닥까지 거리 비율만큼 뿌옇게
    }

    // ───────────── 방해물 ─────────────

    void BuildEquipment(YardEquip e, System.Random rng)
    {
        var g = new GameObject(e.Kind.ToString()).transform;
        g.SetParent(root.transform, false);
        g.SetPositionAndRotation(new Vector3(e.Pos.x, 0f, e.Pos.y), Rot(e.AngleDeg));
        var main = Mat(e.Color, null, 1f, 0.35f, 0.1f);
        var dark = Mat(new Color(0.18f, 0.18f, 0.19f), null, 1f, 0.3f, 0.2f);
        switch (e.Kind)
        {
            case EquipKind.Transporter:   // 블록 운반차: 낮은 짐칸 + 한쪽 끝 운전석
                Box(g, new Vector3(0f, 1.0f, 0f), new Vector3(e.Size.x, 1.0f, e.Size.y), dark);
                Box(g, new Vector3(0f, 1.6f, 0f), new Vector3(e.Size.x * 0.96f, 0.25f, e.Size.y * 0.94f), main);
                Box(g, new Vector3(e.Size.x / 2f - 1.4f, 2.6f, 0f), new Vector3(2.4f, 1.8f, e.Size.y * 0.5f), main);
                break;
            case EquipKind.Crane:         // 이동식 크레인: 몸체 + 비스듬히 올린 붐 (블록 위로 지나가면 가림)
                Box(g, new Vector3(0f, 1.5f, 0f), new Vector3(e.Size.x, 3f, e.Size.y), main);
                Box(g, new Vector3(-e.Size.x * 0.35f, 3.6f, 0f), new Vector3(2.2f, 1.2f, e.Size.y * 0.9f), dark);
                var boom = new GameObject("Boom").transform;
                boom.SetParent(root.transform, false);
                boom.position = new Vector3(e.Pos.x, 3.5f, e.Pos.y);
                boom.rotation = Quaternion.Euler(0f, -e.BoomYawDeg, 0f) * Quaternion.Euler(0f, 0f, e.BoomPitchDeg);
                Box(boom, new Vector3(e.BoomLength / 2f, 0f, 0f), new Vector3(e.BoomLength, 1.1f, 1.1f), main);
                break;
            case EquipKind.Person:
                Prim(PrimitiveType.Capsule, g, new Vector3(0f, 0.85f, 0f), new Vector3(0.5f, 0.85f, 0.5f), main);
                break;
            default:                      // 자재 더미: 강판 몇 장을 어긋나게
                int n = rng.Next(2, 5);
                for (int i = 0; i < n; i++)
                    Box(g, new Vector3(rng.U(-0.3f, 0.3f), 0.25f + i * 0.4f, rng.U(-0.3f, 0.3f)), new Vector3(e.Size.x * rng.U(0.8f, 1f), 0.35f, e.Size.y * rng.U(0.8f, 1f)), main);
                break;
        }
    }

    void Box(Transform parent, Vector3 localPos, Vector3 size, Material m) => Prim(PrimitiveType.Cube, parent, localPos, size, m);

    GameObject Prim(PrimitiveType type, Transform parent, Vector3 localPos, Vector3 scale, Material m)
    {
        var go = GameObject.CreatePrimitive(type);
        Object.Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = m;
        Add(go, 0, YardSynthSpec.ClsEquipment);
        return go;
    }

    // ───────────── 도우미 ─────────────

    void Add(GameObject go, int id, byte cls, bool rgbOnly = false)
    {
        if (go.transform.parent == null) go.transform.SetParent(root.transform, true);
        var r = go.GetComponent<Renderer>();
        Tagged.Add(new YardTagged { Renderer = r, InstanceId = id, Class = cls, RgbOnly = rgbOnly });
    }

    GameObject Poly(string name, Vector2[] poly, float y, Material m) => Mesh(name, YardMeshes.FlatPolygon(poly, y), m);

    GameObject Mesh(string name, Mesh mesh, Material m)
    {
        owned.Add(mesh);
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = m;
        return go;
    }

    Material GroundMat(string kind, System.Random rng, float tint, float smooth)
    {
        float k = tint * rng.U(0.9f, 1.08f);
        return Mat(new Color(k, k * rng.U(0.98f, 1.02f), k * rng.U(0.97f, 1.03f)), YardTextures.Get(kind), YardTextures.TileMeters(kind), Mathf.Clamp01(smooth), 0f, rng);
    }

    Material Mat(Color c, Texture2D tex, float tileMeters, float smooth, float metal, System.Random rng = null)
    {
        var m = new Material(lit);
        owned.Add(m);
        m.SetColor("_BaseColor", c);
        m.SetFloat("_Smoothness", smooth);
        m.SetFloat("_Metallic", metal);
        if (tex != null)
        {
            m.SetTexture("_BaseMap", tex);
            m.SetTextureScale("_BaseMap", Vector2.one / tileMeters);   // UV가 m 단위
            if (rng != null) m.SetTextureOffset("_BaseMap", new Vector2(rng.U(0f, 1f), rng.U(0f, 1f)));
        }
        return m;
    }

    /// <summary>선분들을 폭 w의 납작한 띠로 (한 메시)</summary>
    Mesh LineMesh(List<(Vector2 a, Vector2 b)> segs, float w, float y)
    {
        var v = new List<Vector3>();
        var t = new List<int>();
        foreach (var (sa, sb) in segs)
        {
            Vector2 a = sa, b = sb;
            Vector2 d = (b - a).normalized, n = new Vector2(-d.y, d.x) * (w / 2f);
            a -= d * (w / 2f); b += d * (w / 2f);   // 모서리가 이어지게 조금 늘림
            int i = v.Count;
            v.Add(new Vector3(a.x - n.x, y, a.y - n.y)); v.Add(new Vector3(b.x - n.x, y, b.y - n.y));
            v.Add(new Vector3(b.x + n.x, y, b.y + n.y)); v.Add(new Vector3(a.x + n.x, y, a.y + n.y));
            bool up = Vector3.Cross(v[i + 1] - v[i], v[i + 2] - v[i]).y > 0f;
            if (up) { t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3); }
            else { t.Add(i); t.Add(i + 2); t.Add(i + 1); t.Add(i); t.Add(i + 3); t.Add(i + 2); }
        }
        var m = new Mesh { name = "Lines" };
        m.SetVertices(v);
        m.SetTriangles(t, 0);
        m.RecalculateNormals();
        return m;
    }

    public void Clear()
    {
        Tagged.Clear();
        if (root != null) Object.Destroy(root);
        root = null;
        foreach (var o in owned) if (o != null) Object.Destroy(o);
        owned.Clear();
    }
}
