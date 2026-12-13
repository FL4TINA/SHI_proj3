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
