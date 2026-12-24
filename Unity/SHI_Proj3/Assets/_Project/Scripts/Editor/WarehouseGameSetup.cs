using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 게임 장면 만들기: P10_Demo를 복사해 자동 흐름(입고 · 출고 · 대시보드 · AGV 데모)을 끄고 WarehouseGame을 넣는다.
/// P10_Demo 자체는 바꾸지 않는다. P10_Demo가 바뀌면 이 메뉴를 다시 실행 (WarehouseGame.unity를 손으로 고친 것은 사라짐)
/// </summary>
public static class WarehouseGameSetup
{
    public const string ScenePath = "Assets/_Project/Scenes/WarehouseGame.unity";
    const string Source = "Assets/_Practice/Scenes/P10_Demo.unity", Art = "Assets/_Project/Art/";

    [MenuItem("SHI/Game/1 Build Warehouse Game Scene")]
    public static void Build()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = CopyDemo(ScenePath, out var roots, out var player, out var cam);
        GameObject Root(string n) => roots.First(r => r.name == n);
        var container = Root("RollContainer_RC-01").transform.Find("Container");
        for (int i = container.childCount - 1; i >= 0; i--) Object.DestroyImmediate(container.GetChild(i).gameObject);

        // 포장대 = 출고 컨베이어 뒤 (12.5, 12) 둘레의 넓은 판
        var table = Root("Center").GetComponentsInChildren<MeshRenderer>().Where(r => r.bounds.size.x is > 1.2f and < 4f && r.bounds.size.z is > 0.5f and < 2f
            && r.bounds.max.y is > 0.6f and < 1.1f && Mathf.Abs(r.bounds.center.x - 12.5f) < 1.5f && r.bounds.center.z is > 11.5f and < 13f)
            .OrderBy(r => Mathf.Abs(r.bounds.center.z - 12.1f)).First().bounds;
        Vector3 pack = new(table.center.x, table.max.y, table.center.z);

        var game = new GameObject("WarehouseGame").AddComponent<WarehouseGame>();
        var so = new SerializedObject(game);
        void Set(string f, Object v) { if (v == null) throw new System.Exception($"{f} 없음"); so.FindProperty(f).objectReferenceValue = v; }
        Set("cam", cam); Set("player", player); Set("cameraPivot", player.transform.Find("CameraPivot")); Set("container", container);
        Set("rackPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(Art + "Models/SM_GtpRack.fbx"));
        Set("parcelPrefab", AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Parcels/Parcel.prefab"));
        Set("itemMaterial", Mat("M_ItemBlue")); Set("fillerMaterial", Mat("M_Kraft")); Set("lineMaterial", Mat("M_SafetyYellow")); Set("beaconMaterial", Mat("M_SafetyYellow"));
        Set("ghostOk", Ghost("M_GameGhostOk", new Color(0.3f, 1f, 0.5f, 0.4f))); Set("ghostBad", Ghost("M_GameGhostBad", new Color(1f, 0.2f, 0.15f, 0.5f)));

        var spots = so.FindProperty("spots");
        spots.arraySize = 4;
        void Spot(int i, string t, Vector3 stand, Vector3 camPos, Vector3 look, Vector3 work)
        {
            var p = spots.GetArrayElementAtIndex(i);
            p.FindPropertyRelative("title").stringValue = t;
            p.FindPropertyRelative("stand").vector3Value = stand; p.FindPropertyRelative("camPos").vector3Value = camPos;
            p.FindPropertyRelative("camLook").vector3Value = look; p.FindPropertyRelative("work").vector3Value = work;
        }
        Spot(0, "검수", new(-15.4f, 0f, 4.6f), new(-17.1f, 1.65f, 5.0f), new(-17.1f, 0.9f, 6f), new(-17f, 0.8f, 6f));
        Spot(1, "진열", new(-8f, 0f, 15.4f), new(-8.35f, 1.55f, 16.75f), new(-8.35f, 1.12f, 19.2f), new(-8f, 0f, 19.2f));
        Spot(2, "포장", new(12.5f, 0f, 9.8f), pack + new Vector3(-0.2f, 0.95f, -1.35f), pack + new Vector3(-0.2f, 0.1f, 0f), pack);
        Spot(3, "적재", new(26.5f, 0f, 7.2f), new(28.35f, 2.9f, 8.9f), new(28.35f, 0.75f, 11f), new(28.7f, 0f, 11f));
        so.ApplyModifiedPropertiesWithoutUndo();

        // 걷는 시점에서 바로 시작하도록 카메라 화각만 맞춤
        cam.nearClipPlane = 0.05f;
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"[Game] 장면 저장 {ScenePath}, 포장대 {pack}");
    }

    /// <summary>P10_Demo를 path로 복사해 열고 자동 흐름을 끈다 (게임 장면 두 개가 같이 씀)</summary>
    public static UnityEngine.SceneManagement.Scene CopyDemo(string path, out GameObject[] roots, out FirstPersonController player, out Camera cam)
    {
        var scene = EditorSceneManager.OpenScene(Source);
        EditorSceneManager.SaveScene(scene, path);   // 여기서부터 복사본
        var all = roots = scene.GetRootGameObjects();
        GameObject Root(string n) => all.First(r => r.name == n);
        foreach (var n in new[] { "Dashboard", "InboundFeeder", "OutboundFlow", "Worker_Inbound", "Worker_Picking", "RollContainer_EX" }) Root(n).SetActive(false);
        foreach (var r in roots)
            foreach (var m in r.GetComponentsInChildren<MonoBehaviour>(true))
                if (m is LoadingPlayer or ArmBoxPlacer or ViewpointMenu or CameraModeSwitcher or OrbitCamera) m.enabled = false;
        var storage = Root("StorageController").GetComponent<StorageController>();
        storage.Ambient = false;
        EditorUtility.SetDirty(storage);
        player = roots.SelectMany(r => r.GetComponentsInChildren<FirstPersonController>(true)).First();
        cam = roots.SelectMany(r => r.GetComponentsInChildren<Camera>(true)).First(c => c.CompareTag("MainCamera"));
        return scene;
    }

    public static Material Mat(string n) => AssetDatabase.LoadAssetAtPath<Material>($"{Art}Materials/{n}.mat");

    /// <summary>반투명 미리보기 머티리얼 (펜스 철망 머티리얼의 투명 설정을 복사하고 무늬만 뺌)</summary>
    static Material Ghost(string n, Color c)
    {
        var m = Mat(n);
        if (m == null) { m = new Material(Mat("M_FenceMesh")); AssetDatabase.CreateAsset(m, $"{Art}Materials/{n}.mat"); }
        foreach (var t in m.GetTexturePropertyNames()) m.SetTexture(t, null);
        m.SetColor("_BaseColor", c);
        EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssetIfDirty(m);
        return m;
    }
}
