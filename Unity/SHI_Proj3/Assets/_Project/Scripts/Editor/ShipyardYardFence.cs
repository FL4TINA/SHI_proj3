using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 적치장 울타리 (2026-12-13): 적치장 둘레에 높이 2 m 철창 울타리를 치고, 출입구는 남·북 각각 2개(양끝 세로 통로 입구, 폭 9 m)만 비운다.
/// 서쪽·동쪽은 막힘. 모든 칸은 울타리 안 통로에서 들어간다 (SiteRoutes).
/// 철창: 기둥·위아래 가로대는 메시, 세로 창살은 알파 잘라내기 텍스처를 붙인 판 (CLAUDE.md: 철망·격자는 메시 대신 알파 텍스처).
/// 기둥·가로대 메시 하나, 창살 판 메시 하나로 합쳐 에셋으로 저장 (오브젝트 수·WebGL 부담을 줄임).
/// 막힌 구간마다 BoxCollider → 1인칭으로 걸어서 넘을 수 없다 (출입구로는 들어갈 수 있음).
/// 칸 배치(SiteRoutes)를 바꾸면 이 메뉴를 다시 실행한다. 장면 전체 다시 굽기(Bake)를 하면 지워지므로 그 뒤에도 다시 실행
/// </summary>
public static class ShipyardYardFence
{
    const string ScenePath = "Assets/_Project/Scenes/ShipyardSite.unity";
    const string AssetDir = "Assets/_Project/Art/ShipyardSite/YardFence";
    const float Height = 2f, GateWidth = 9f, PostStep = 2.5f, Offset = 0.5f;   // 적치장 가장자리에서 바깥으로 0.5 m
    const float BarPitch = 0.15f;   // 창살 간격 m (텍스처 한 칸)
    const int TexW = 32, TexH = 8, BarPx = 9;   // 한 칸 32 px 중 창살 9 px → 굵기 약 4 cm
    static readonly Color FrameColor = new(0.16f, 0.17f, 0.18f), BarColor = new(0.2f, 0.21f, 0.22f);

    [MenuItem("SHI/Shipyard Site/Fence Stockyard")]
    public static void Build()
    {
        if (EditorApplication.isPlaying) { Debug.LogError("Play 중에는 안 됨"); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var builder = Object.FindAnyObjectByType<ShipyardSiteBuilder>();
        if (builder == null) { Debug.LogError("ShipyardSiteBuilder가 없는 장면"); return; }
        var yardGroup = builder.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.StartsWith("03_"));
        if (yardGroup == null) { Debug.LogError("적치장 묶음(03_)이 없음"); return; }
        var old = yardGroup.Find("YardFence");
        if (old != null) Object.DestroyImmediate(old.gameObject);

        Rect yard = ShipyardSiteLayout.Stations.First(s => s.No == 3).Area;
        float s0 = yard.yMin - Offset, n0 = yard.yMax + Offset, w0 = yard.xMin - Offset, e0 = yard.xMax + Offset;

        // 출입구: 양끝 세로 통로 입구만 (남·북 각각 2개)
        var southGates = new List<float>();
        var northGates = new List<float>();
        foreach (var name in new[] { "M_VW", "M_VE" })
            if (SiteRoutes.Graph.Pos.TryGetValue(name, out var p)) { southGates.Add(p.x); northGates.Add(p.x); }

        var segments = new List<(Vector3 a, Vector3 b)>();
        AddLine(segments, new Vector3(w0, 0f, s0), new Vector3(e0, 0f, s0), southGates);
        AddLine(segments, new Vector3(w0, 0f, n0), new Vector3(e0, 0f, n0), northGates);
        AddLine(segments, new Vector3(w0, 0f, s0), new Vector3(w0, 0f, n0), null);
        AddLine(segments, new Vector3(e0, 0f, s0), new Vector3(e0, 0f, n0), null);

        var root = new GameObject("YardFence").transform;
        root.SetParent(yardGroup, false);
        var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        var frame = new List<CombineInstance>();
        var panelV = new List<Vector3>();
        var panelUv = new List<Vector2>();
        var panelTri = new List<int>();
        int posts = 0;
        foreach (var (a, b) in segments)
        {
            Vector3 d = b - a;
            float len = d.magnitude;
            var rot = Quaternion.LookRotation(d / len, Vector3.up);
            Vector3 mid = (a + b) / 2f;
            // 기둥: 양끝 + 3 m 이하 간격
            int n = Mathf.Max(1, Mathf.CeilToInt(len / PostStep));
            for (int i = 0; i <= n; i++)
            {
                var at = Vector3.Lerp(a, b, i / (float)n);
                frame.Add(Box(cube, at + Vector3.up * Height / 2f, rot, new Vector3(0.08f, Height, 0.08f)));
                posts++;
            }
            // 가로대 2줄 (아래·위)
            foreach (float y in new[] { 0.12f, Height - 0.05f })
                frame.Add(Box(cube, mid + Vector3.up * y, rot, new Vector3(0.06f, 0.06f, len)));
            // 창살 판: 세로 막대 텍스처를 길이 방향으로 반복 (u = 거리 / 창살 간격). 재질이 양면이라 판 하나
            int v0 = panelV.Count;
            panelV.Add(a + Vector3.up * 0.12f); panelV.Add(b + Vector3.up * 0.12f);
            panelV.Add(b + Vector3.up * (Height - 0.05f)); panelV.Add(a + Vector3.up * (Height - 0.05f));
            float u = len / BarPitch;
            panelUv.Add(new Vector2(0f, 0f)); panelUv.Add(new Vector2(u, 0f)); panelUv.Add(new Vector2(u, 1f)); panelUv.Add(new Vector2(0f, 1f));
            panelTri.AddRange(new[] { v0, v0 + 2, v0 + 1, v0, v0 + 3, v0 + 2 });
            // 막힌 구간 충돌 (조금 높게: 점프로 못 넘게)
            var col = new GameObject("FenceCollider").AddComponent<BoxCollider>();
            col.transform.SetParent(root, false);
            col.transform.SetPositionAndRotation(mid + Vector3.up * 1.5f, rot);
            col.size = new Vector3(0.3f, 3f, len);
        }

        if (!AssetDatabase.IsValidFolder(AssetDir)) AssetDatabase.CreateFolder("Assets/_Project/Art/ShipyardSite", "YardFence");
        var frameMesh = SaveMesh(frame, "YardFence_Frame");
        var bars = new Mesh { name = "YardFence_Bars" };
        bars.SetVertices(panelV); bars.SetUVs(0, panelUv); bars.SetTriangles(panelTri, 0);
        bars.RecalculateNormals(); bars.RecalculateBounds();
        var panelMesh = SaveAsset(bars, "YardFence_Bars");
        var frameMat = SaveMat("M_YardFence_Frame", FrameColor, null);
        var barMat = SaveMat("M_YardFence_Bars", BarColor, BarTexture());
        Part(root, "Frame", frameMesh, frameMat, true);
        Part(root, "Bars", panelMesh, barMat, true);
        foreach (var oldName in new[] { "YardFence_Mesh.asset", "M_YardFence_Mesh.mat" }) AssetDatabase.DeleteAsset($"{AssetDir}/{oldName}");   // 이전 철망

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        float total = segments.Sum(t => (t.b - t.a).magnitude);
        Debug.Log($"YardFence: 구간 {segments.Count}개, 길이 {total:0} m, 기둥 {posts}개, 출입구 남 {southGates.Count} · 북 {northGates.Count} (폭 {GateWidth} m), " +
                  $"삼각형 {frameMesh.triangles.Length / 3 + panelMesh.triangles.Length / 3}, {ScenePath} 저장");
    }

    /// <summary>a → b 직선에서 출입구(가운데 x 또는 z, 폭 GateWidth)를 뺀 구간들</summary>
    static void AddLine(List<(Vector3, Vector3)> segs, Vector3 a, Vector3 b, List<float> gates)
    {
        bool alongX = Mathf.Abs(b.x - a.x) > Mathf.Abs(b.z - a.z);
        float lo = alongX ? a.x : a.z, hi = alongX ? b.x : b.z;
        var cuts = new List<(float, float)>();
        if (gates != null)
            foreach (float g in gates.Distinct().OrderBy(v => v)) cuts.Add((g - GateWidth / 2f, g + GateWidth / 2f));
        float cur = lo;
        foreach (var (g0, g1) in cuts)
        {
            if (g0 - cur > 0.5f) segs.Add((At(a, alongX, cur), At(a, alongX, Mathf.Min(g0, hi))));
            cur = Mathf.Max(cur, g1);
        }
        if (hi - cur > 0.5f) segs.Add((At(a, alongX, cur), At(a, alongX, hi)));
    }

    static Vector3 At(Vector3 a, bool alongX, float v) => alongX ? new Vector3(v, 0f, a.z) : new Vector3(a.x, 0f, v);

    static CombineInstance Box(Mesh cube, Vector3 pos, Quaternion rot, Vector3 size) =>
        new() { mesh = cube, transform = Matrix4x4.TRS(pos, rot, size) };

    static Mesh SaveMesh(List<CombineInstance> parts, string name)
    {
        var m = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        m.CombineMeshes(parts.ToArray(), true, true);
        m.RecalculateBounds();
        return SaveAsset(m, name);
    }

    static Mesh SaveAsset(Mesh m, string name)
    {
        string path = $"{AssetDir}/{name}.asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null) { EditorUtility.CopySerialized(m, existing); return existing; }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    /// <summary>창살 텍스처: 가로 한 칸에 세로 막대 하나 (알파 0 / 1). 위아래로는 같아서 높이 8 px</summary>
    static Texture2D BarTexture()
    {
        string path = $"{AssetDir}/T_YardFence_Bars.png";
        var tex = new Texture2D(TexW, TexH, TextureFormat.RGBA32, false);
        for (int y = 0; y < TexH; y++)
            for (int x = 0; x < TexW; x++)
            {
                bool bar = Mathf.Abs(x - TexW / 2f + 0.5f) < BarPx / 2f;
                // 막대 가운데가 조금 밝게 (둥근 쇠막대처럼)
                float shade = bar ? 1f - Mathf.Abs(x - TexW / 2f + 0.5f) / BarPx * 0.6f : 1f;
                tex.SetPixel(x, y, new Color(shade, shade, shade, bar ? 1f : 0f));
            }
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.textureType = TextureImporterType.Default;
        imp.alphaIsTransparency = true;
        imp.wrapModeU = TextureWrapMode.Repeat;
        imp.wrapModeV = TextureWrapMode.Clamp;
        imp.mipmapEnabled = true;
        imp.mipMapsPreserveCoverage = true;   // 멀리서도 창살이 사라지지 않게
        imp.alphaTestReferenceValue = 0.5f;
        imp.filterMode = FilterMode.Bilinear;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    /// <summary>URP Lit. tex가 있으면 알파 잘라내기 + 양면 (창살)</summary>
    static Material SaveMat(string name, Color c, Texture2D tex)
    {
        string path = $"{AssetDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name }; AssetDatabase.CreateAsset(mat, path); }
        mat.color = c;
        mat.SetColor("_BaseColor", c);
        mat.SetFloat("_Smoothness", 0.45f);
        mat.SetFloat("_Metallic", 0.6f);
        if (tex != null)
        {
            mat.SetTexture("_BaseMap", tex);
            mat.mainTexture = tex;
            mat.SetFloat("_AlphaClip", 1f);
            mat.SetFloat("_Cutoff", 0.5f);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.SetFloat("_Cull", 0f);   // 양면
            mat.SetOverrideTag("RenderType", "TransparentCutout");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static void Part(Transform root, string name, Mesh mesh, Material mat, bool shadows)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
    }
}
