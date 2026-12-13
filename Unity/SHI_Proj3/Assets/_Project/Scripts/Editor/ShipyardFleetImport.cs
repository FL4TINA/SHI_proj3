using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 조선 3사 블록 이송 장비 (yard_fleet, Blender 4.2에서 내보낸 FBX 39개) 임포트 설정과 미리보기 장면.
/// 원본: D:\삼성중공업 …\yard_synth_v2_assets\yard_fleet.py (FLEETS), 목록 FLEET_CATALOG.md
///
/// 임포트 규칙 (CLAUDE.md 에셋 규칙과 같음): Scale Factor 1, Convert Units 켬, Bake Axis Conversion 끔,
/// 카메라·라이트·애니메이션 끔. 재질은 FBX에 든 단색(장비 도장색)을 그대로 쓴다 (Blender 절차적 재질은 옮겨지지 않음).
/// Blender 앞(+x)은 Unity −x.
/// </summary>
public class ShipyardFleetImport : AssetPostprocessor
{
    public const string ModelFolder = "Assets/_Project/Art/ShipyardFleet/Models/";
    const string ScenePath = "Assets/_Practice/Scenes/ShipyardFleetPreview.unity";
    const string GroundMatPath = "Assets/_Project/Art/ShipyardFleet/M_FleetGround.mat";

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

    static readonly (string prefix, string label)[] Companies =
    {
        ("hd_", "HD Hyundai Heavy (Ulsan)"), ("shi_", "Samsung Heavy (Geoje)"), ("hw_", "Hanwha Ocean (Geoje)"),
    };

    static bool IsCrane(string id) => id.Contains("goliath") || id.Contains("floating");

    [MenuItem("SHI/Shipyard Fleet/Build Preview Scene")]
    public static void BuildPreviewScene()
    {
        var guids = AssetDatabase.FindAssets("t:Model", new[] { ModelFolder.TrimEnd('/') });
        var models = guids.Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToList();
        if (models.Count == 0) { Debug.LogError("ShipyardFleet: FBX가 없음 " + ModelFolder); return; }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ground.name = "Ground";
        ground.transform.localScale = new Vector3(1400f, 0.2f, 1500f);
        ground.transform.position = new Vector3(500f, -0.1f, 550f);
        ground.GetComponent<Renderer>().sharedMaterial = GroundMaterial();

        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 1.6f;
        sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(45f, -35f, 0f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.62f, 0.68f, 0.78f);
        RenderSettings.ambientEquatorColor = new Color(0.45f, 0.45f, 0.45f);
        RenderSettings.ambientGroundColor = new Color(0.2f, 0.2f, 0.2f);

        float rowZ = 0f;
        Vector3 smallFirstRowCenter = Vector3.zero;
        int placed = 0;
        foreach (var (prefix, label) in Companies)
        {
            var root = new GameObject("Fleet_" + label);
            float xs = 0f, xb = 0f;
            float zSmall = rowZ, zBig = rowZ + 110f;
            float smallMinX = float.MaxValue, smallMaxX = float.MinValue;
            foreach (var path in models.Where(p => Path.GetFileNameWithoutExtension(p).StartsWith(prefix)))
            {
                var id = Path.GetFileNameWithoutExtension(path);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, root.transform);
                var b = Bounds(go);
                bool big = IsCrane(id);
                float gap = big ? 40f : 6f;
                ref float cursor = ref (big ? ref xb : ref xs);
                float z = big ? zBig : zSmall;
                go.transform.position = new Vector3(cursor - b.min.x, 0f, z - b.center.z);
                if (!big)
                {
                    smallMinX = Mathf.Min(smallMinX, cursor);
                    smallMaxX = Mathf.Max(smallMaxX, cursor + b.size.x);
                }
                Label(id, Vector3.zero, big ? 6f : 1.2f, root.transform, go);   // 위치는 장비 bounds 앞쪽 왼쪽
                cursor += b.size.x + gap;
                placed++;
            }
            var title = Label(label, new Vector3(-10f, 0.1f, zSmall), 4f, root.transform, null);
            title.anchor = TextAnchor.MiddleRight;
            if (rowZ == 0f) smallFirstRowCenter = new Vector3((smallMinX + smallMaxX) / 2f, 0f, zSmall);
            rowZ += 300f;
        }

        var cam = new GameObject("Main Camera").AddComponent<Camera>();
        cam.tag = "MainCamera";
        cam.farClipPlane = 5000f;
        cam.transform.position = smallFirstRowCenter + new Vector3(-20f, 45f, -95f);
        cam.transform.LookAt(smallFirstRowCenter + new Vector3(-20f, 0f, 0f));

        Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log($"ShipyardFleet: {placed} 장비 배치, 장면 저장 {ScenePath}");
    }

    static Bounds Bounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        var b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    static TextMesh Label(string text, Vector3 pos, float size, Transform parent, GameObject target)
    {
        var t = new GameObject("Label_" + text).AddComponent<TextMesh>();
        t.transform.SetParent(parent, true);
        t.text = text;
        t.characterSize = size * 0.1f;
        t.fontSize = 60;
        t.anchor = TextAnchor.MiddleLeft;
        t.color = Color.white;
        if (target != null)
        {
            var b = Bounds(target);
            pos = new Vector3(b.min.x, 0.1f, b.min.z - 1.5f - size);
        }
        t.transform.position = pos;
        t.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        return t;
    }

    static Material GroundMaterial()
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(GroundMatPath);
        if (m != null) return m;
        m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m.SetColor("_BaseColor", new Color(0.36f, 0.37f, 0.38f));
        m.SetFloat("_Smoothness", 0.15f);
        AssetDatabase.CreateAsset(m, GroundMatPath);
        return m;
    }
}
