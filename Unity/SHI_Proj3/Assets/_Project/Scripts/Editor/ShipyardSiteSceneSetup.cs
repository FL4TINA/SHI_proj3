using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 가상 조선소 장면 메뉴 (Tools ▸ Shipyard Site):
///  - Create Scene: 장면(Scenes/ShipyardSite.unity)을 새로 만든다 — 카메라·해·플레이어·ShipyardSite(빌더·시뮬레이션·화면) + 굽기
///  - Bake Scene:   지금 장면의 조선소를 다시 굽는다 — ShipyardSiteBuilder.Build()로 지은 오브젝트와 처음 적치장 블록을 장면에 저장.
///                  코드로 만든 메시는 Art/ShipyardSite/SiteMeshes.asset 하나에, 머티리얼은 Art/ShipyardSite/Materials/에 저장.
///                  움직이지 않는 것(Built 아래)은 Batching Static으로 표시 → Play 때 Unity가 묶어 그린다
/// 기존 연습 스크립트(OrbitCamera, FirstPersonController, CameraModeSwitcher)를 그대로 쓰고, 조선소 크기에 맞게 값만 바꾼다.
/// </summary>
public static class ShipyardSiteSceneSetup
{
    public const string ScenePath = "Assets/_Project/Scenes/ShipyardSite.unity";
    const string ArtFolder = "Assets/_Project/Art/ShipyardSite";
    const string MaterialFolder = ArtFolder + "/Materials";
    const string MeshAsset = ArtFolder + "/SiteMeshes.asset";

    [MenuItem("Tools/Shipyard Site/Create Scene")]
    static void CreateMenu()
    {
        if (System.IO.File.Exists(ScenePath) &&
            !EditorUtility.DisplayDialog("Shipyard Site", ScenePath + " 를 새로 만들까요? (기존 장면을 덮어씀)", "덮어쓰기", "취소"))
            return;
        Create();
    }

    public static string Create()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // 해: 오후 햇빛, 남서쪽에서
        var sun = Object.FindAnyObjectByType<Light>();
        sun.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
        sun.shadows = LightShadows.Soft;

        // 카메라: 조선소는 수백 m라 멀리까지 그리고, 오빗 거리 한도를 늘린다
        var camGo = Camera.main.gameObject;
        var cam = camGo.GetComponent<Camera>();
        cam.farClipPlane = 4000f;
        cam.nearClipPlane = 0.3f;
        camGo.transform.SetPositionAndRotation(new Vector3(35f, 580f, -300f), Quaternion.Euler(50f, 0f, 0f));
        var orbit = camGo.AddComponent<OrbitCamera>();
        Set(orbit, so =>
        {
            so.FindProperty("target").vector3Value = new Vector3(35f, 0f, 190f);
            so.FindProperty("minDistance").floatValue = 3f;
            so.FindProperty("maxDistance").floatValue = 1300f;
        });

        // 플레이어: 첫 공정(서쪽 조립 공장) 동문 앞. 눈높이 1.65 m
        var site1 = ShipyardSiteLayout.Stations[0];
        var player = new GameObject("Player");
        player.transform.SetPositionAndRotation(site1.WalkPoint + Vector3.up * 0.05f, Quaternion.Euler(0f, site1.WalkYaw, 0f));
        var cc = player.AddComponent<CharacterController>();
        cc.height = 1.8f; cc.radius = 0.35f; cc.center = new Vector3(0f, 0.9f, 0f); cc.stepOffset = 0.4f;
        var pivot = new GameObject("CameraPivot").transform;
        pivot.SetParent(player.transform, false);
        pivot.localPosition = new Vector3(0f, 1.65f, 0f);
        var fps = player.AddComponent<FirstPersonController>();
        Set(fps, so =>
        {
            so.FindProperty("cameraPivot").objectReferenceValue = pivot;
            so.FindProperty("runSpeed").floatValue = 20f;   // 조선소는 넓어서 달리기를 물류센터(7.5)보다 빠르게
        });
        fps.enabled = false;

        var rig = new GameObject("CameraRig");
        var switcher = rig.AddComponent<CameraModeSwitcher>();
        Set(switcher, so =>
        {
            so.FindProperty("cameraTransform").objectReferenceValue = camGo.transform;
            so.FindProperty("orbit").objectReferenceValue = orbit;
            so.FindProperty("firstPerson").objectReferenceValue = fps;
            so.FindProperty("cameraPivot").objectReferenceValue = pivot;
            so.FindProperty("startMode").enumValueIndex = 0;   // Orbit
            so.FindProperty("orbitLookAhead").floatValue = 25f;
            so.FindProperty("orbitEntryDistance").floatValue = 60f;
        });

        var site = new GameObject("ShipyardSite");
        site.AddComponent<ShipyardSiteBuilder>();
        var sim = site.AddComponent<ShipyardSim>();
        var hud = site.AddComponent<ShipyardSiteHud>();
        Set(hud, so =>
        {
            so.FindProperty("orbit").objectReferenceValue = orbit;
            so.FindProperty("switcher").objectReferenceValue = switcher;
            so.FindProperty("player").objectReferenceValue = cc;
            so.FindProperty("sim").objectReferenceValue = sim;
        });

        EditorSceneManager.SaveScene(scene, ScenePath);
        Bake();
        return ScenePath;
    }

    [MenuItem("Tools/Shipyard Site/Bake Scene")]
    static void BakeMenu()
    {
        if (Object.FindAnyObjectByType<ShipyardSiteBuilder>() == null)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
        }
        Bake();
    }

    /// <summary>지금 열린 장면의 ShipyardSiteBuilder로 짓고, 메시·머티리얼을 에셋으로 저장한 뒤 장면을 저장한다</summary>
    public static string Bake()
    {
        if (EditorApplication.isPlaying) return "Play 중에는 구울 수 없음";
        var builder = Object.FindAnyObjectByType<ShipyardSiteBuilder>();
        if (builder == null) return "ShipyardSiteBuilder가 없는 장면";
        var sim = builder.GetComponent<ShipyardSim>();

        builder.Build();                                   // 예전 Built·Dynamic을 지우고 새로 지음
        if (sim != null) sim.SpawnInitialYard(builder.Rig); // 처음 적치장 블록

        int meshes = SaveMeshes(builder.transform);
        int mats = SaveMaterials(builder);

        // 움직이지 않는 것만 Batching Static (Dynamic 아래는 움직이므로 빼야 함)
        var built = builder.transform.Find("Built");
        foreach (var t in built.GetComponentsInChildren<Transform>(true))
            GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic);

        EditorUtility.SetDirty(builder);
        var scene = builder.gameObject.scene;
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        int count = builder.GetComponentsInChildren<Transform>(true).Length;
        string msg = $"구움: 오브젝트 {count}개, 메시 {meshes}개, 머티리얼 {mats}개 → {scene.path}";
        Debug.Log("[ShipyardSite] " + msg);
        return msg;
    }

    /// <summary>에셋이 아닌(코드로 만든) 메시를 SiteMeshes.asset 하나에 모은다. 다시 구우면 파일을 새로 만든다</summary>
    static int SaveMeshes(Transform root)
    {
        EnsureFolder(ArtFolder);
        AssetDatabase.DeleteAsset(MeshAsset);
        var list = new List<Mesh>();
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            var m = mf.sharedMesh;
            if (m == null || EditorUtility.IsPersistent(m) || list.Contains(m)) continue;
            m.name = mf.gameObject.name;
            list.Add(m);
        }
        if (list.Count == 0) return 0;
        AssetDatabase.CreateAsset(list[0], MeshAsset);
        for (int i = 1; i < list.Count; i++) AssetDatabase.AddObjectToAsset(list[i], MeshAsset);
        AssetDatabase.SaveAssets();
        return list.Count;
    }

    /// <summary>
    /// 코드로 만든 머티리얼을 Materials/Site_RRGGBB.mat로 저장한다. 같은 이름의 에셋이 이미 있으면 값만 옮기고 그 에셋을 쓴다
    /// (다시 구워도 머티리얼 파일이 늘지 않고, 손으로 바꾼 셰이더 설정 외의 색은 코드 값으로 돌아감)
    /// </summary>
    static int SaveMaterials(ShipyardSiteBuilder builder)
    {
        EnsureFolder(MaterialFolder);
        var map = new Dictionary<Material, Material>();
        Material Saved(Material m)
        {
            if (m == null || EditorUtility.IsPersistent(m)) return m;
            if (map.TryGetValue(m, out var done)) return done;
            m.hideFlags = HideFlags.None;
            string path = $"{MaterialFolder}/{m.name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) { existing.CopyPropertiesFromMaterial(m); EditorUtility.SetDirty(existing); map[m] = existing; return existing; }
            AssetDatabase.CreateAsset(m, path);
            map[m] = m;
            return m;
        }
        foreach (var r in builder.GetComponentsInChildren<Renderer>(true))
        {
            var arr = r.sharedMaterials;
            for (int i = 0; i < arr.Length; i++) arr[i] = Saved(arr[i]);
            r.sharedMaterials = arr;
        }
        builder.Rig.BlockPrimer = Saved(builder.Rig.BlockPrimer);
        builder.Rig.BlockPainted = Saved(builder.Rig.BlockPainted);
        AssetDatabase.SaveAssets();
        return map.Count;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int cut = path.LastIndexOf('/');
        EnsureFolder(path.Substring(0, cut));
        AssetDatabase.CreateFolder(path.Substring(0, cut), path.Substring(cut + 1));
    }

    static void Set(Object target, System.Action<SerializedObject> edit)
    {
        var so = new SerializedObject(target);
        edit(so);
        so.ApplyModifiedPropertiesWithoutUndo();
    }
}
