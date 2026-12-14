using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 점검 드론 프리팹·시험 장면 만들기 (2026-12-14). 다시 실행해도 같은 결과가 나오게 코드로만 만든다.
///  SHI/Drone/1 Build Prefabs  : FBX → Prefabs/Drone/InspectionDrone.prefab, DroneDock.prefab
///     드론 계층: InspectionDrone (Rigidbody·BoxCollider·조종·라이다·HUD)
///                 ├ Frame (기울어지는 몸체, 피벗 = 동체 가운데): Body, Arms, LandingGear_L/R, Propeller_FL/FR/RL/RR
///                 └ Gimbal_Yaw (관절 y 0.20) └ Gimbal_Pitch (관절 y 0.125) ├ Sensor_Pod └ Drone_Gimbal_Cam (Camera)
///     FBX는 계층을 한 단계로 평평하게 내보낸다 (bake_space_transform이 2단계 이상 자식 축을 틀어서). 짐벌 계층은 여기서 묶는다
///  SHI/Drone/2 Build Test Scene : Assets/_Practice/Scenes/DroneTest.unity (바닥 100 m, 적치 블록 5개, 외벽 15 m, 스테이션, 드론)
/// </summary>
public static class DroneSetup
{
    public const string PrefabFolder = "Assets/_Project/Prefabs/Drone";
    public const string DronePrefab = PrefabFolder + "/InspectionDrone.prefab";
    public const string DockPrefab = PrefabFolder + "/DroneDock.prefab";
    public const string TestScene = "Assets/_Practice/Scenes/DroneTest.unity";
    public const string Tag = "Inspectable";
    const string MatFolder = "Assets/_Project/Art/Materials/";

    [MenuItem("SHI/Drone/1 Build Prefabs")]
    public static void BuildPrefabs()
    {
        EnsureTag(Tag);
        if (!AssetDatabase.IsValidFolder(PrefabFolder)) AssetDatabase.CreateFolder("Assets/_Project/Prefabs", "Drone");
        var (hit, miss) = LidarMaterials();

        // ---- 스테이션 ----
        var dockModel = AssetDatabase.LoadAssetAtPath<GameObject>(ShipyardDroneImport.DockFbx);
        var dock = (GameObject)PrefabUtility.InstantiatePrefab(dockModel);
        PrefabUtility.UnpackPrefabInstance(dock, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
        dock.name = "DroneDock";
        var body = dock.transform.Find("Dock_Body").gameObject;
        var col = body.AddComponent<BoxCollider>();            // 몸통만 (패드 위에는 콜라이더 없음 → 착륙 판정은 높이로)
        col.center = new Vector3(0f, 0.36f, 0f);
        col.size = new Vector3(1.4f, 0.72f, 1.4f);
        dock.AddComponent<DroneDock>();
        PrefabUtility.SaveAsPrefabAsset(dock, DockPrefab);
        Object.DestroyImmediate(dock);

        // ---- 드론 ----
        var droneModel = AssetDatabase.LoadAssetAtPath<GameObject>(ShipyardDroneImport.DroneFbx);
        var src = (GameObject)PrefabUtility.InstantiatePrefab(droneModel);
        PrefabUtility.UnpackPrefabInstance(src, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
        var root = new GameObject("InspectionDrone");
        var frame = new GameObject("Frame").transform;
        frame.SetParent(root.transform, false);
        frame.localPosition = new Vector3(0f, 0.275f, 0f);
        foreach (var n in new[] { "Body", "Arms", "LandingGear_L", "LandingGear_R", "Propeller_FL", "Propeller_FR", "Propeller_RL", "Propeller_RR" })
            src.transform.Find(n).SetParent(frame, true);
        var yaw = src.transform.Find("Gimbal_Yaw"); yaw.SetParent(root.transform, true);
        var pitch = src.transform.Find("Gimbal_Pitch"); pitch.SetParent(yaw, true);
        var pod = src.transform.Find("Sensor_Pod"); pod.SetParent(pitch, true);
        Object.DestroyImmediate(src);

        var camGo = new GameObject("Drone_Gimbal_Cam");
        camGo.transform.SetParent(pitch, false);
        camGo.transform.localPosition = new Vector3(0f, 0.005f, 0.05f);   // 렌즈 앞
        var cam = camGo.AddComponent<Camera>();
        cam.fieldOfView = 50f;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 600f;
        cam.depth = -2f;
        cam.enabled = false;   // DroneHud가 켤 때만 RenderTexture에 그림

        var rb = root.AddComponent<Rigidbody>();
        rb.useGravity = false;
        rb.linearDamping = 1.5f;
        rb.angularDamping = 3f;
        rb.mass = 9f;   // 산업용 쿼드콥터 배터리 포함 (가정)
        var box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, 0.19f, 0f);
        box.size = new Vector3(0.85f, 0.38f, 0.85f);

        var ctrl = root.AddComponent<DroneInspectorController>();
        var so = new SerializedObject(ctrl);
        so.FindProperty("frame").objectReferenceValue = frame;
        so.FindProperty("gimbalYaw").objectReferenceValue = yaw;
        so.FindProperty("gimbalPitch").objectReferenceValue = pitch;
        so.FindProperty("gimbalCamera").objectReferenceValue = cam;
        var props = so.FindProperty("propellers");
        props.arraySize = 4;
        string[] pn = { "Propeller_FL", "Propeller_FR", "Propeller_RL", "Propeller_RR" };
        for (int i = 0; i < 4; i++) props.GetArrayElementAtIndex(i).objectReferenceValue = frame.Find(pn[i]);
        so.ApplyModifiedPropertiesWithoutUndo();

        var scan = root.AddComponent<YardLidarScanner>();
        so = new SerializedObject(scan);
        so.FindProperty("drone").objectReferenceValue = ctrl;
        so.FindProperty("origin").objectReferenceValue = pitch;
        so.FindProperty("hitMaterial").objectReferenceValue = hit;
        so.FindProperty("missMaterial").objectReferenceValue = miss;
        so.ApplyModifiedPropertiesWithoutUndo();

        var survey = root.AddComponent<DroneSurvey>();
        so = new SerializedObject(survey);
        so.FindProperty("drone").objectReferenceValue = ctrl;
        so.FindProperty("blitMaterial").objectReferenceValue = OrthoBlitMaterial();
        so.ApplyModifiedPropertiesWithoutUndo();

        var hud = root.AddComponent<DroneHud>();
        so = new SerializedObject(hud);
        so.FindProperty("drone").objectReferenceValue = ctrl;
        so.FindProperty("scanner").objectReferenceValue = scan;
        so.FindProperty("survey").objectReferenceValue = survey;
        so.ApplyModifiedPropertiesWithoutUndo();

        PrefabUtility.SaveAsPrefabAsset(root, DronePrefab);
        Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        Debug.Log($"Drone: 프리팹 저장 {DronePrefab}, {DockPrefab}");
    }

    /// <summary>스테이션과 드론을 parent 아래 position에 놓고 서로 연결한다. 드론은 패드 위 (Start에서 패드에 붙음)</summary>
    public static (DroneDock dock, DroneInspectorController drone) Place(Transform parent, Vector3 position, float yawDeg)
    {
        var dockGo = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(DockPrefab), parent);
        dockGo.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yawDeg, 0f));
        var droneGo = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(DronePrefab), parent);
        droneGo.transform.SetPositionAndRotation(position + Vector3.up * Units.CmToM(DroneSpec.PadRaisedCm), Quaternion.Euler(0f, yawDeg, 0f));
        var dock = dockGo.GetComponent<DroneDock>();
        var drone = droneGo.GetComponent<DroneInspectorController>();
        var so = new SerializedObject(drone);
        so.FindProperty("dock").objectReferenceValue = dock;
        so.ApplyModifiedPropertiesWithoutUndo();
        return (dock, drone);
    }

    [MenuItem("SHI/Drone/2 Build Test Scene")]
    public static void BuildTestScene()
    {
        if (!System.IO.File.Exists(DronePrefab)) BuildPrefabs();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 1.5f;
        sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.62f, 0.68f, 0.78f);
        RenderSettings.ambientEquatorColor = new Color(0.45f, 0.45f, 0.45f);
        RenderSettings.ambientGroundColor = new Color(0.2f, 0.2f, 0.2f);

        var env = new GameObject("Environment").transform;
        Cube(env, "Yard_Ground", new Vector3(0f, -0.1f, 30f), new Vector3(100f, 0.2f, 100f), "M_FloorDark", false);
        // 적치 블록 5개: 조선 블록 크기 코드 범위 (12 ~ 20 m × 10 ~ 16 m, 높이 2 ~ 5 m), 격자 3 + 2
        var blocks = new[] { (new Vector3(-22f, 0f, 22f), new Vector3(16f, 3.2f, 12f)), (new Vector3(0f, 0f, 22f), new Vector3(20f, 4.6f, 14f)),
                             (new Vector3(22f, 0f, 22f), new Vector3(14f, 2.4f, 10f)), (new Vector3(-11f, 0f, 42f), new Vector3(18f, 3.8f, 16f)),
                             (new Vector3(11f, 0f, 42f), new Vector3(12f, 5.0f, 10f)) };
        for (int i = 0; i < blocks.Length; i++)
        {
            var (p, s) = blocks[i];
            var b = Cube(env, $"Stockpile_Block_{i + 1:00}", p + Vector3.up * s.y / 2f, s, "M_ShipBlock", true);
            b.tag = Tag;
        }
        var wall = Cube(env, "Factory_Wall", new Vector3(0f, 7.5f, 66f), new Vector3(60f, 15f, 0.6f), "M_Wall", true);
        wall.tag = Tag;

        var ops = new GameObject("DroneOps").transform;
        var (dock, drone) = Place(ops, Vector3.zero, 0f);

        var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
        var cam = camGo.AddComponent<Camera>();
        cam.farClipPlane = 800f;
        camGo.AddComponent<AudioListener>();
        var chase = camGo.AddComponent<DroneChaseCamera>();
        camGo.AddComponent<HudPanelMenu>();   // 「화면」 메뉴 (U)
        chase.Target = drone.transform;
        chase.SnapToTarget();

        EditorSceneManager.SaveScene(scene, TestScene);
        Debug.Log("Drone: 시험 장면 저장 " + TestScene);
    }

    /// <summary>적치장 남쪽 울타리(z 145)와 큰길(z 137) 사이 빈 땅, 적치장 걸어 들어가는 곳(70, 141) 옆</summary>
    public static readonly Vector3 ShipyardDockPos = new(90f, 0f, 141f);   // 2026-12-14: x 58 → 90 (임시 야적장 동쪽 통로 x 60을 비킴)

    [MenuItem("SHI/Drone/3 Place In Shipyard Site")]
    public static void PlaceInShipyardSite()
    {
        const string scenePath = "Assets/_Project/Scenes/ShipyardSite.unity";
        if (EditorSceneManager.GetActiveScene().path != scenePath) EditorSceneManager.OpenScene(scenePath);
        if (!System.IO.File.Exists(DronePrefab)) BuildPrefabs();
        EnsureTag(Tag);
        var scene = EditorSceneManager.GetActiveScene();
        foreach (var g in scene.GetRootGameObjects()) if (g.name == "DroneOps") Object.DestroyImmediate(g);
        var ops = new GameObject("DroneOps").transform;
        var (_, drone) = Place(ops, ShipyardDockPos, 0f);

        var site = GameObject.Find("ShipyardSite");
        var mode = site.GetComponent<SiteDroneMode>();
        if (mode == null) mode = site.AddComponent<SiteDroneMode>();
        var so = new SerializedObject(mode);
        so.FindProperty("drone").objectReferenceValue = drone;
        so.FindProperty("droneHud").objectReferenceValue = drone.GetComponent<DroneHud>();
        so.FindProperty("siteHud").objectReferenceValue = site.GetComponent<ShipyardSiteHud>();
        so.FindProperty("switcher").objectReferenceValue = Object.FindAnyObjectByType<CameraModeSwitcher>();
        so.FindProperty("orbit").objectReferenceValue = Object.FindAnyObjectByType<OrbitCamera>();
        so.ApplyModifiedPropertiesWithoutUndo();
        if (site.GetComponent<HudPanelMenu>() == null) site.AddComponent<HudPanelMenu>();   // 「화면」 메뉴 (U)
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"Drone: 조선소 장면에 배치 {ShipyardDockPos}");
    }

    static GameObject Cube(Transform parent, string name, Vector3 center, Vector3 size, string mat, bool collider)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.position = center;
        go.transform.localScale = size;
        var m = AssetDatabase.LoadAssetAtPath<Material>(MatFolder + mat + ".mat");
        if (m != null) go.GetComponent<Renderer>().sharedMaterial = m;
        if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
        go.isStatic = true;
        return go;
    }

    /// <summary>바닥 콜라이더가 있어야 수동 하강 때 땅을 뚫지 않는다 → Yard_Ground는 콜라이더를 남긴다</summary>
    static (Material hit, Material miss) LidarMaterials()
    {
        return (Unlit("M_LidarHit", new Color(1f, 0.45f, 0.1f)), Unlit("M_LidarMiss", new Color(0.35f, 0.85f, 1f)));
    }

    /// <summary>정사영상 모자이크에 사진을 붙일 때 쓰는 머티리얼 (URP Unlit, 양면: GL로 그리는 사각형 감김 방향과 상관없게)</summary>
    public static Material OrthoBlitMaterial()
    {
        var m = Unlit("M_OrthoBlit", Color.white);
        if (m.HasProperty("_Cull") && m.GetFloat("_Cull") != 0f) { m.SetFloat("_Cull", 0f); EditorUtility.SetDirty(m); AssetDatabase.SaveAssetIfDirty(m); }
        return m;
    }

    static Material Unlit(string name, Color c)
    {
        var path = MatFolder + name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = name };
        m.SetColor("_BaseColor", c);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    public static void EnsureTag(string tag)
    {
        var tm = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var tags = tm.FindProperty("tags");
        for (int i = 0; i < tags.arraySize; i++) if (tags.GetArrayElementAtIndex(i).stringValue == tag) return;
        tags.InsertArrayElementAtIndex(tags.arraySize);
        tags.GetArrayElementAtIndex(tags.arraySize - 1).stringValue = tag;
        tm.ApplyModifiedPropertiesWithoutUndo();
    }
}
