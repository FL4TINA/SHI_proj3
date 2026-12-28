using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 팀 RB 블록 30종 (2026-12-14, blender/ship_blocks_rb30.blend → blender/tools/export_rb_blocks.py로 내보낸 FBX) 임포트 설정과
/// 조선소 장면(ShipyardSite) 큰길 남쪽 빈 땅에 한 종류씩 원래 크기로 전시.
/// 원점 = 바닥 가운데, 길이 = x. 이름 표는 BlockCatalog.Shapes. 옛 블록 14종(Blk_*, Art/ShipyardBlocks/Models)도 시뮬레이션에서 같이 쓴다 (전시는 자리가 없어 RB만). 임포트 규칙은 ShipyardFleetImport와 같다. 시뮬레이션(ShipyardSim)과는 상관없는 전시용이다.
/// </summary>
public class ShipyardBlockImport : AssetPostprocessor
{
    public const string ModelFolder = "Assets/_Project/Art/ShipyardBlocks/ModelsRB/";
    public const string LegacyFolder = "Assets/_Project/Art/ShipyardBlocks/Models/";   // 옛 블록 14종 (Blk_*, 2026-12-14부터 RB와 같이 씀. 전시도 같이)
    const string SiteScenePath = "Assets/_Project/Scenes/ShipyardSite.unity";
    const string RootName = "BlockShowcase";
    const string FontPath = "Assets/_Project/Art/Fonts/Pretendard-SemiBold.otf";
    const string PadMatPath = "Assets/_Project/Art/ShipyardBlocks/M_BlockShowcasePad.mat";

    // 조선소 남쪽 밖, 회사별 장비 전시(FleetPark, x −225 ~ −65 · z −205 ~ −75) 오른쪽(동쪽) (2026-12-14 사용자 요청: 44종 모두)
    const float XMin = -50f, XMax = 110f, ZMin = -205f, ZMax = -62f;
    const float GroupGap = 6f;   // 묶음 사이 m
    const float Gap = 3f, LabelRow = 4f;   // 블록 사이 m, 줄 앞 이름 칸 m

    void OnPreprocessModel()
    {
        if (!assetPath.StartsWith(ModelFolder) && !assetPath.StartsWith(LegacyFolder)) return;
        var mi = (ModelImporter)assetImporter;
        mi.globalScale = 1f;
        mi.useFileScale = true;
        mi.bakeAxisConversion = false;
        mi.importCameras = false;
        mi.importLights = false;
        mi.importAnimation = false;
        mi.animationType = ModelImporterAnimationType.None;
        mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
        mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
        mi.isReadable = false;
    }

    /// <summary>
    /// ShipyardSite 장면을 열고 RB 블록 30종을 하나씩 둔다 (루트 BlockShowcase, 다시 누르면 새로 만듦).
    /// 길이 방향 x 그대로, 폭이 넓은 것부터 줄을 채운다 (줄 남은 길이에 들어가면 앞줄에 넣음, 남 → 북).
    /// </summary>
    [MenuItem("SHI/Shipyard Blocks/Place Showcase In Shipyard Site")]
    public static void PlaceShowcase()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(SiteScenePath, OpenSceneMode.Single);
        foreach (var r in scene.GetRootGameObjects())
            if (r.name == RootName) Object.DestroyImmediate(r);

        var root = new GameObject(RootName).transform;
        // 두 묶음: 팀 RB 30종 → 그 위(북쪽)에 옛 블록 14종. 묶음마다 바닥 띠 + 제목
        float z = ZMin;
        int placed = 0;
        foreach (var (folder, title) in new[] { (ModelFolder, "팀 RB 블록 30종"), (LegacyFolder, "옛 Blender 블록 14종") })
        {
            var models = AssetDatabase.FindAssets("t:Model", new[] { folder.TrimEnd('/') })
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToList();
            if (models.Count == 0) { Debug.LogError("BlockShowcase: FBX가 없음 " + folder); continue; }
            float z0 = z;
            int n = PlaceGroup(models, root, ref z);
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pad.name = "Pad";
            pad.transform.SetParent(root, false);
            pad.transform.localScale = new Vector3(XMax - XMin + 4f, 0.06f, z - z0 + 2f);
            pad.transform.position = new Vector3((XMin + XMax) / 2f, 0.03f, (z0 + z) / 2f);
            Object.DestroyImmediate(pad.GetComponent<Collider>());
            pad.GetComponent<Renderer>().sharedMaterial = PadMaterial();
            Label($"{title} (원래 크기·자세)", new Vector3(XMin, 0.1f, z0 + 0.5f), 3.0f, root, TextAnchor.LowerLeft);
            placed += n;
            z += GroupGap;
        }
        if (z - GroupGap > ZMax) Debug.LogWarning($"BlockShowcase: 북쪽 끝이 구역 밖으로 나감 ({z - GroupGap:F1} > {ZMax})");

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"BlockShowcase: 블록 {placed}종 배치 (x {XMin} ~ {XMax}, z {ZMin} ~ {z - GroupGap:F0}), {SiteScenePath} 저장");
    }

    /// <summary>블록 묶음 하나를 z부터 북쪽으로 줄 나눠 놓는다 (폭 큰 순서로 들어가는 첫 줄에). z는 묶음 끝으로 옮겨짐</summary>
    static int PlaceGroup(System.Collections.Generic.List<string> models, Transform root, ref float z)
    {
        var items = models.Select(p => (path: p, go: AssetDatabase.LoadAssetAtPath<GameObject>(p)))
            .Select(m => (m.path, m.go, b: AssetBounds(m.go))).OrderByDescending(m => m.b.size.z).ThenByDescending(m => m.b.size.x).ToList();
        var rows = new System.Collections.Generic.List<System.Collections.Generic.List<(string path, GameObject go, Bounds b)>>();
        var used = new System.Collections.Generic.List<float>();
        foreach (var m in items)
        {
            int r = used.FindIndex(u => u + m.b.size.x <= XMax - XMin);
            if (r < 0) { rows.Add(new System.Collections.Generic.List<(string, GameObject, Bounds)>()); used.Add(0f); r = rows.Count - 1; }
            rows[r].Add(m);
            used[r] += m.b.size.x + Gap;
        }

        float rowZ = z + LabelRow + 3f, rowDepth = 0f;   // 앞 3 m는 묶음 제목
        int placed = 0;
        for (int r = 0; r < rows.Count; r++)
        {
            if (r > 0) rowZ += rowDepth + LabelRow;
            rowDepth = rows[r].Max(m => m.b.size.z);
            float x = XMin;
            foreach (var m in rows[r].OrderBy(m => m.path))
            {
                var name = Path.GetFileNameWithoutExtension(m.path);
                var go = (GameObject)PrefabUtility.InstantiatePrefab(m.go, root);
                go.transform.position = new Vector3(x - m.b.min.x, -m.b.min.y, rowZ - m.b.min.z);
                float cx = x + m.b.size.x / 2f;
                // 모양 번호: RB01_… → 1, Blk_01_… → 101 (BlockCatalog 번호)
                int sid = name.StartsWith("RB") && int.TryParse(name.Substring(2, 2), out var a) ? a
                    : name.StartsWith("Blk_") && int.TryParse(name.Substring(4, 2), out var o) ? 100 + o : 0;
                var shape = BlockCatalog.Shapes.FirstOrDefault(sh => sh.Id == sid);
                string code = sid > 100 ? $"#{sid}" : $"RB{sid:00}";
                Label($"{code} {(shape != null ? shape.Name : name)}" + (shape != null && shape.Curved ? " · 곡" : ""), new Vector3(cx, 0.1f, rowZ - 0.6f), 1.4f, root, TextAnchor.UpperCenter);
                x += m.b.size.x + Gap;
                placed++;
            }
        }
        z = rowZ + rowDepth;
        return placed;
    }

    /// <summary>
    /// ShipyardSite 적치장 정리 (2026-12-13): 구역 선 8개를 지우고 바깥 테두리 하나로, 처음 적치장 블록을
    /// Blender 실사 블록 14종으로 바꾼다 (지금은 칸을 모두 채움, SpawnInitialYard). ShipyardSim.blockModels를 채우고 SpawnInitialYard로 놓은 뒤 장면 저장.
    /// 전체 다시 굽기(Tools/Shipyard Site/Bake Scene) 없이 적치장 부분만 고친다 (메시 에셋을 새로 만들지 않음).
    /// </summary>
    [MenuItem("SHI/Shipyard Blocks/Put Blocks In Stockyard")]
    public static void PutBlocksInStockyard()
    {
        if (EditorApplication.isPlaying) { Debug.LogError("Play 중에는 안 됨"); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(SiteScenePath, OpenSceneMode.Single);
        var builder = Object.FindAnyObjectByType<ShipyardSiteBuilder>();
        var sim = builder != null ? builder.GetComponent<ShipyardSim>() : null;
        if (sim == null) { Debug.LogError("ShipyardSim이 없는 장면"); return; }

        // 1) 구역 선: 빌더가 야적장마다 테두리를 그리므로 할 일 없음 (2026-12-14 배치 바꾸며 옛 구역 선 정리 단계는 뺌)
        int removedLines = 0;

        // 1-2) 빌더가 지었던 장식용 회색 평·곡블록(이름 "Block", 조립 공장 안)과 그 밑 받침목 지우기
        int removedProps = 0;
        var props = builder.GetComponentsInChildren<Transform>(true)
            .Where(t => t.name == "Block" && t.GetComponent<MeshFilter>() != null && t.GetComponentInParent<SiteBlockInfo>() == null).ToList();
        foreach (var p in props)
        {
            var pb = p.GetComponent<Renderer>().bounds;
            pb.Expand(new Vector3(2f, 4f, 2f));
            foreach (var s in p.parent.Cast<Transform>().Where(t => t.name == "Support" && pb.Contains(t.position)).ToList())
            { Object.DestroyImmediate(s.gameObject); removedProps++; }
            Object.DestroyImmediate(p.gameObject);
            removedProps++;
        }

        // 2) 처음 적치장 블록 → RB 30종 + 옛 14종
        var models = AssetDatabase.FindAssets("t:Model", new[] { ModelFolder.TrimEnd('/'), LegacyFolder.TrimEnd('/') })
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).Select(AssetDatabase.LoadAssetAtPath<GameObject>).ToArray();
        var so = new SerializedObject(sim);
        var prop = so.FindProperty("blockModels");
        prop.arraySize = models.Length;
        for (int i = 0; i < models.Length; i++) prop.GetArrayElementAtIndex(i).objectReferenceValue = models[i];
        so.ApplyModifiedPropertiesWithoutUndo();
        int removedBlocks = 0;
        foreach (var info in builder.Rig.Dynamic.GetComponentsInChildren<SiteBlockInfo>(true)) { Object.DestroyImmediate(info.gameObject); removedBlocks++; }
        sim.SpawnInitialYard(builder.Rig);
        int placed = builder.Rig.Dynamic.GetComponentsInChildren<SiteBlockInfo>(true).Length;

        EditorUtility.SetDirty(sim);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"Stockyard: 장식 회색 블록·받침 {removedProps}개 지움, 구역 선 {removedLines}개 → 테두리 4개, 처음 블록 {removedBlocks}개 지움 → 실사 블록 {placed}개, {SiteScenePath} 저장");
    }

    const string ProfilesPath = "Assets/_Project/Art/ShipyardBlocks/BlockBottomProfiles.asset";

    /// <summary>
    /// 블록 모양마다 밑면 높이 지도를 계산해 BlockBottomProfiles.asset에 저장하고 장면의 ShipyardSim에 넣는다 (2026-12-14).
    /// 모양마다 블록을 하나 만들어(눕힌 자세) 폭 16 × 길이 24 칸 가운데에서 위로 선을 쏘아 처음 닿는 삼각형 높이를 잰다.
    /// 세우는 선수·선미는 뺀다 (세운 블록은 반목 + 서포트로 받침). 핀 지그 · 스크류 잭이 이 값을 쓴다
    /// </summary>
    [MenuItem("SHI/Shipyard Blocks/Bake Bottom Profiles")]
    public static void BakeBottomProfiles()
    {
        if (EditorApplication.isPlaying) { Debug.LogError("Play 중에는 안 됨"); return; }
        var builder = Object.FindAnyObjectByType<ShipyardSiteBuilder>();
        var sim = builder != null ? builder.GetComponent<ShipyardSim>() : null;
        var models = AssetDatabase.FindAssets("t:Model", new[] { ModelFolder.TrimEnd('/'), LegacyFolder.TrimEnd('/') })
            .Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<GameObject>).ToArray();
        var prof = AssetDatabase.LoadAssetAtPath<BlockBottomProfiles>(ProfilesPath);
        if (prof == null) { prof = ScriptableObject.CreateInstance<BlockBottomProfiles>(); AssetDatabase.CreateAsset(prof, ProfilesPath); }
        prof.Entries.Clear();
        const int nx = 16, nz = 24;
        var rng = new System.Random(1);
        var log = new System.Text.StringBuilder();
        foreach (var sh in BlockCatalog.Shapes)
        {
            if (sh.Standing) continue;
            string prefix = sh.Id > 100 ? $"Blk_{sh.Id - 100:00}_" : $"RB{sh.Id:00}_";
            var model = models.FirstOrDefault(m => m != null && m.name.StartsWith(prefix));
            if (model == null) { log.Append($" {sh.Id}:모델없음"); continue; }
            var pick = BlockCatalog.SampleForShape(sh.Id, rng);
            var b = SiteBlock.Create(null, "ProfileProbe", model, pick);
            var root = b.Go.transform;
            float B = pick.Type.B, L = pick.Type.L, H = root.GetComponent<SiteBlockInfo>().HeightM;
            var h = new float[nx * nz];
            for (int i = 0; i < h.Length; i++) h[i] = float.MaxValue;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
            {
                var mesh = mf.sharedMesh;
                if (mesh == null) continue;
                var v = mesh.vertices;
                var t = mesh.triangles;
                var m = root.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                for (int j = 0; j < v.Length; j++) v[j] = m.MultiplyPoint3x4(v[j]);
                for (int j = 0; j < t.Length; j += 3)
                {
                    Vector3 p0 = v[t[j]], p1 = v[t[j + 1]], p2 = v[t[j + 2]];
                    float den = (p1.z - p2.z) * (p0.x - p2.x) + (p2.x - p1.x) * (p0.z - p2.z);
                    if (Mathf.Abs(den) < 1e-8f) continue;   // 위에서 보면 선인 삼각형 (옆면)
                    // 삼각형을 감싸는 칸만 본다
                    float minX = Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x)), maxX = Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x));
                    float minZ = Mathf.Min(p0.z, Mathf.Min(p1.z, p2.z)), maxZ = Mathf.Max(p0.z, Mathf.Max(p1.z, p2.z));
                    int i0 = Mathf.Max(0, Mathf.FloorToInt((minX / B + 0.5f) * nx - 0.5f)), i1 = Mathf.Min(nx - 1, Mathf.CeilToInt((maxX / B + 0.5f) * nx - 0.5f));
                    int k0 = Mathf.Max(0, Mathf.FloorToInt((minZ / L + 0.5f) * nz - 0.5f)), k1 = Mathf.Min(nz - 1, Mathf.CeilToInt((maxZ / L + 0.5f) * nz - 0.5f));
                    for (int i = i0; i <= i1; i++)
                        for (int k = k0; k <= k1; k++)
                        {
                            float px = -B / 2f + (i + 0.5f) * B / nx, pz = -L / 2f + (k + 0.5f) * L / nz;
                            float w1 = ((p1.z - p2.z) * (px - p2.x) + (p2.x - p1.x) * (pz - p2.z)) / den;
                            float w2 = ((p2.z - p0.z) * (px - p2.x) + (p0.x - p2.x) * (pz - p2.z)) / den;
                            float w3 = 1f - w1 - w2;
                            if (w1 < 0f || w2 < 0f || w3 < 0f) continue;
                            float y = w1 * p0.y + w2 * p1.y + w3 * p2.y;
                            if (y < h[i + nx * k]) h[i + nx * k] = y;
                        }
                }
            }
            int empty = 0;
            for (int i = 0; i < h.Length; i++)
            {
                if (h[i] == float.MaxValue) { h[i] = -1f; empty++; }
                else h[i] = Mathf.Clamp01(h[i] / H);
            }
            prof.Entries.Add(new BlockBottomProfiles.Entry { ShapeId = sh.Id, Nx = nx, Nz = nz, H = h });
            float maxV = h.Max();
            log.Append($" {sh.Id}:{(sh.Curved ? "곡" : "평")} 최고 {maxV * H:0.0}m 빈칸 {empty}");
            Object.DestroyImmediate(b.Go);
        }
        EditorUtility.SetDirty(prof);
        AssetDatabase.SaveAssets();
        if (sim != null)
        {
            var so = new SerializedObject(sim);
            so.FindProperty("bottomProfiles").objectReferenceValue = prof;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(sim.gameObject.scene);
        }
        Debug.Log($"Bottom profiles: {prof.Entries.Count}종 → {ProfilesPath}{(sim != null ? ", ShipyardSim에 넣음" : "")}\n{log}");
    }

    /// <summary>
    /// 처음 적치장 블록만 다시 놓기 (2026-12-13): 장면에 저장된 적치장 블록을 지우고 SpawnInitialYard로 모든 칸(지금 52개)을 Blender 블록으로 채운 뒤 장면 저장.
    /// 구역 선·장비는 건드리지 않는다
    /// </summary>
    [MenuItem("SHI/Shipyard Blocks/Refill Stockyard")]
    public static void RefillStockyard()
    {
        if (EditorApplication.isPlaying) { Debug.LogError("Play 중에는 안 됨"); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(SiteScenePath, OpenSceneMode.Single);
        var builder = Object.FindAnyObjectByType<ShipyardSiteBuilder>();
        var sim = builder != null ? builder.GetComponent<ShipyardSim>() : null;
        if (sim == null) { Debug.LogError("ShipyardSim이 없는 장면"); return; }
        int removed = 0;
        foreach (var info in builder.Rig.Dynamic.GetComponentsInChildren<SiteBlockInfo>(true)) { Object.DestroyImmediate(info.gameObject); removed++; }
        sim.SpawnInitialYard(builder.Rig);
        var placed = builder.Rig.Dynamic.GetComponentsInChildren<SiteBlockInfo>(true);
        var kinds = placed.GroupBy(i => $"{i.ShapeId:00} {i.ShapeName}").OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")
            .Concat(new[] { "\n크기: " + string.Join(", ", placed.GroupBy(i => i.SizeCode).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")) });
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"Stockyard refill: 블록 {removed}개 지움 → {placed.Length}개 놓음, {SiteScenePath} 저장\n" + string.Join(", ", kinds));
    }

    /// <summary>바닥에 눕힌 글자 (Pretendard). height = 글자 높이 m</summary>
    static void Label(string text, Vector3 pos, float height, Transform parent, TextAnchor anchor)
    {
        var t = new GameObject("Label_" + text).AddComponent<TextMesh>();
        t.transform.SetParent(parent, true);
        var font = AssetDatabase.LoadAssetAtPath<Font>(FontPath);
        if (font != null)
        {
            t.font = font;
            t.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        }
        t.text = text;
        t.fontSize = 64;
        t.characterSize = height / 6.4f;
        t.anchor = anchor;
        t.color = Color.white;
        t.transform.SetPositionAndRotation(pos, Quaternion.Euler(90f, 0f, 0f));
    }

    static Material PadMaterial()
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(PadMatPath);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, PadMatPath);
        }
        m.SetColor("_BaseColor", new Color(0.50f, 0.50f, 0.47f));
        m.SetFloat("_Smoothness", 0.1f);
        EditorUtility.SetDirty(m);
        return m;
    }

    /// <summary>프리팹 에셋(장면에 안 놓인 것)의 메시 상자, 루트 기준 (Renderer.bounds는 장면 밖에서 0)</summary>
    static Bounds AssetBounds(GameObject root)
    {
        bool first = true;
        var b = new Bounds();
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;
            var mb = mf.sharedMesh.bounds;
            var m = root.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                var c = m.MultiplyPoint3x4(new Vector3((i & 1) == 0 ? mb.min.x : mb.max.x, (i & 2) == 0 ? mb.min.y : mb.max.y, (i & 4) == 0 ? mb.min.z : mb.max.z));
                if (first) { b = new Bounds(c, Vector3.zero); first = false; } else b.Encapsulate(c);
            }
        }
        return b;
    }

    static Bounds Bounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        var b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }
}
