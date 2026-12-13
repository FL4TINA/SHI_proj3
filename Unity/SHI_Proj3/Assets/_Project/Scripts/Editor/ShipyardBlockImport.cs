using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 블록 14종 (Blender yard_blocks.py, 갤러리 block_gallery.py → export_gallery_fbx.py로 내보낸 FBX) 임포트 설정과
/// 조선소 장면(ShipyardSite) 적치장 동쪽 빈 땅에 한 종류씩 전시.
///   1 ~ 8: v1 평·곡블록 (이중저, 갑판, 해치 코밍, 트렁크 갑판, 이중 선측, 곡블록 2)
///   9 ~ 14: 입체 블록 (횡격벽, 호퍼·빌지, 선수, 선미, 기관실, 데크하우스)
/// 원점 = 받침 바닥 가운데. 임포트 규칙은 ShipyardFleetImport와 같다. 시뮬레이션(ShipyardSim)과는 상관없는 전시용이다.
/// </summary>
public class ShipyardBlockImport : AssetPostprocessor
{
    public const string ModelFolder = "Assets/_Project/Art/ShipyardBlocks/Models/";
    const string SiteScenePath = "Assets/_Project/Scenes/ShipyardSite.unity";
    const string RootName = "BlockShowcase";
    const string FontPath = "Assets/_Project/Art/Fonts/Pretendard-SemiBold.otf";
    const string PadMatPath = "Assets/_Project/Art/ShipyardBlocks/M_BlockShowcasePad.mat";

    // 적치장(x −60 ~ 200) 동쪽 빈 땅, 큰길 북쪽 ~ 안벽 도로 남쪽
    const float XMin = 203f, XMax = 257f, ZMin = 147f, ZMax = 276f;
    const int PerRow = 3;

    static readonly (string kind, string label)[] Labels =
    {
        ("double_bottom_open", "이중저 (내저판 전)"), ("double_bottom_closed", "이중저 (내저판 덮음)"),
        ("deck_inverted", "갑판 (뒤집어 둠)"), ("hatch_coaming", "해치 코밍"), ("trunk_deck", "트렁크 갑판"),
        ("side_shell", "이중 선측"), ("curved_frames_up", "곡블록 (늑골 위)"), ("curved_shell_up", "곡블록 (외판 위)"),
        ("bulkhead_corrugated", "횡격벽 (주름)"), ("hopper_bilge", "호퍼·빌지"), ("bow_bulb", "선수 (구상부)"),
        ("stern", "선미 (스케그·보스)"), ("engine_room", "기관실 플랫"), ("deckhouse", "데크하우스"),
    };

    void OnPreprocessModel()
    {
        if (!assetPath.StartsWith(ModelFolder)) return;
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
    /// ShipyardSite 장면을 열고 블록 14종을 적치장 동쪽에 하나씩 둔다 (루트 BlockShowcase, 다시 누르면 새로 만듦).
    /// 블록 길이 방향을 z로 세워(90° 회전) 한 줄에 3개, 번호 순서로 남 → 북.
    /// </summary>
    [MenuItem("SHI/Shipyard Blocks/Place Showcase In Shipyard Site")]
    public static void PlaceShowcase()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(SiteScenePath, OpenSceneMode.Single);
        foreach (var r in scene.GetRootGameObjects())
            if (r.name == RootName) Object.DestroyImmediate(r);

        var models = AssetDatabase.FindAssets("t:Model", new[] { ModelFolder.TrimEnd('/') })
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToList();
        if (models.Count == 0) { Debug.LogError("BlockShowcase: FBX가 없음 " + ModelFolder); return; }

        var root = new GameObject(RootName).transform;
        var pad = GameObject.CreatePrimitive(PrimitiveType.Cube);
        pad.name = "Pad";
        pad.transform.SetParent(root, false);
        pad.transform.localScale = new Vector3(XMax - XMin + 4f, 0.06f, ZMax - ZMin + 2f);
        pad.transform.position = new Vector3((XMin + XMax) / 2f, 0.03f, (ZMin + ZMax) / 2f);
        Object.DestroyImmediate(pad.GetComponent<Collider>());
        pad.GetComponent<Renderer>().sharedMaterial = PadMaterial();
        Label("블록 종류 14 (하나씩)", new Vector3(XMin, 0.1f, ZMin + 0.5f), 3.0f, root, TextAnchor.LowerLeft);

        float cellW = (XMax - XMin) / PerRow;
        float rowZ = ZMin + 6f, rowDepth = 0f;
        int placed = 0;
        for (int i = 0; i < models.Count; i++)
        {
            if (i > 0 && i % PerRow == 0) { rowZ += rowDepth + 6.5f; rowDepth = 0f; }
            var path = models[i];
            var id = Path.GetFileNameWithoutExtension(path);
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, root);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 90f, 0f));
            var b = Bounds(go);
            float cx = XMin + cellW * (i % PerRow + 0.5f);
            go.transform.position = new Vector3(cx - b.center.x, -b.min.y, rowZ - b.min.z);
            rowDepth = Mathf.Max(rowDepth, b.size.z);
            var kind = id.Length > 7 ? id.Substring(7) : id;
            var name = Labels.FirstOrDefault(l => l.kind == kind).label ?? kind;
            Label($"{i + 1}. {name}", new Vector3(cx, 0.1f, rowZ - 0.6f), 1.5f, root, TextAnchor.UpperCenter);
            placed++;
        }
        if (rowZ + rowDepth > ZMax) Debug.LogWarning($"BlockShowcase: 마지막 줄이 구역 밖으로 나감 ({rowZ + rowDepth:F1} > {ZMax})");

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"BlockShowcase: 블록 {placed}종 배치, {SiteScenePath} 저장");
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

        // 1) 구역 선 → 바깥 테두리 하나 (빌더 BlockYard와 같은 선)
        Transform yardGroup = builder.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.StartsWith("03_"));
        int removedLines = 0;
        if (yardGroup != null)
        {
            var lines = yardGroup.Cast<Transform>().Where(t => t.name == "ZoneLine").ToList();
            var template = lines.FirstOrDefault();
            if (template != null)
            {
                var a = ShipyardSiteLayout.Stations.First(s => s.No == 3).Area;
                var r = new Rect(a.xMin + 1f, a.yMin + 1f, a.width - 2f, a.height - 2f);
                float y = template.position.y, w = 0.4f, h = template.localScale.y;
                var specs = new[]
                {
                    (new Vector3(r.center.x, y, r.yMin), new Vector3(r.width, h, w)), (new Vector3(r.center.x, y, r.yMax), new Vector3(r.width, h, w)),
                    (new Vector3(r.xMin, y, r.center.y), new Vector3(w, h, r.height)), (new Vector3(r.xMax, y, r.center.y), new Vector3(w, h, r.height)),
                };
                foreach (var (pos, size) in specs)
                {
                    var n = Object.Instantiate(template.gameObject, yardGroup);
                    n.name = "ZoneLine";
                    n.transform.SetPositionAndRotation(pos, Quaternion.identity);
                    n.transform.localScale = size;
                }
                foreach (var l in lines) { Object.DestroyImmediate(l.gameObject); removedLines++; }
            }
        }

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

        // 2) 처음 적치장 블록 → 실사 블록 14종
        var models = AssetDatabase.FindAssets("t:Model", new[] { ModelFolder.TrimEnd('/') })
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

    static Bounds Bounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        var b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }
}
