using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 메뉴 Tools ▸ Shipyard Site ▸ Create Scene: 가상 조선소 장면(Scenes/ShipyardSite.unity)을 새로 만든다.
/// 장면에는 카메라·해·플레이어·ShipyardSite(빌더 + 화면)만 저장되고, 공장·블록은 Play 때 ShipyardSiteBuilder가 짓는다.
/// 기존 연습 스크립트(OrbitCamera, FirstPersonController, CameraModeSwitcher)를 그대로 쓰고, 조선소 크기에 맞게 값만 바꾼다.
/// </summary>
public static class ShipyardSiteSceneSetup
{
    public const string ScenePath = "Assets/_Project/Scenes/ShipyardSite.unity";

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
        camGo.transform.SetPositionAndRotation(new Vector3(15f, 350f, -165f), Quaternion.Euler(50f, 0f, 0f));
        var orbit = camGo.AddComponent<OrbitCamera>();
        Set(orbit, so =>
        {
            so.FindProperty("target").vector3Value = new Vector3(15f, 0f, 130f);
            so.FindProperty("minDistance").floatValue = 3f;
            so.FindProperty("maxDistance").floatValue = 900f;
        });

        // 플레이어: 블록 생산 공장 남문 앞. 눈높이 1.65 m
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
        return ScenePath;
    }

    static void Set(Object target, System.Action<SerializedObject> edit)
    {
        var so = new SerializedObject(target);
        edit(so);
        so.ApplyModifiedPropertiesWithoutUndo();
    }
}
