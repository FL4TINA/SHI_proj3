using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 택배 검사 게임 장면 만들기: P10_Demo를 복사하고 앞쪽 가운데 빈 바닥(x -9 ~ 9, z 3 ~ 9)에 작업장을 짓는다.
/// 왼쪽 하역 자리 → 가운데 검사대(저울) → 오른쪽 롤테이너 3대 · 거부함 · 출발 버튼. 다시 실행하면 새로 만든다
/// </summary>
public static class ParcelGameSetup
{
    public const string ScenePath = "Assets/_Project/Scenes/ParcelGame.unity";

    [MenuItem("SHI/Parcel Game/1 Build Scene")]
    public static void Build()
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("[Parcel] Play를 멈추고 실행"); return; }
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = WarehouseGameSetup.CopyDemo(ScenePath, out _, out var player, out var cam);
        cam.nearClipPlane = 0.05f;
        cam.transform.SetParent(player.transform.Find("CameraPivot"), false);
        cam.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        player.transform.position = new Vector3(0f, 0.05f, 3.2f);

        var area = new GameObject("ParcelArea").transform;

        // 하역 자리: 바닥 노란 테두리
        Vector3 u0 = new(-7.6f, 0f, 3.8f), u1 = new(-3.2f, 0f, 6.7f);
        foreach (float x in new[] { u0.x, u1.x }) Mark(area, new(x, 0.006f, (u0.z + u1.z) / 2f), new(0.08f, 0.006f, u1.z - u0.z + 0.08f));
        foreach (float z in new[] { u0.z, u1.z }) Mark(area, new((u0.x + u1.x) / 2f, 0.006f, z), new(u1.x - u0.x, 0.006f, 0.08f));

        // 검사대 2.2 × 0.9 m, 윗면 0.83. 저울은 왼쪽
        Vector3 desk = new(0f, 0f, 6.2f);
        Cube(area, "DeskTop", desk + new Vector3(0f, 0.8f, 0f), new(2.2f, 0.06f, 0.9f), "M_RackBoard");
        foreach (float x in new[] { -1.02f, 1.02f }) foreach (float z in new[] { -0.38f, 0.38f })
            Cube(area, "DeskLeg", desk + new Vector3(x, 0.385f, z), new(0.07f, 0.77f, 0.07f), "M_Ink");
        var pad = Cube(area, "Scale", desk + new Vector3(-0.6f, 0.855f, 0f), new(0.62f, 0.05f, 0.62f), "M_AGVBlack");
        Cube(area, "ScaleFront", desk + new Vector3(-0.6f, 0.855f, -0.325f), new(0.62f, 0.05f, 0.03f), "M_SafetyYellow");

        // 분류함
        var rc = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Props/RollContainer.prefab");
        var bins = new SortBin[4];
        for (int k = 0; k < 3; k++)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(rc, area);
            go.name = $"Bin_{(ShipMode)k}";
            go.transform.position = new Vector3(3.4f + k * 1.5f, 0f, 6.6f);
            var inner = Units.CmToM(new ContainerSpec().InnerCm);
            Vector3 min = go.transform.Find("Container").localPosition;
            bins[k] = Bin(go, false, (ShipMode)k, min + inner / 2f, inner, 0.06f, true);
        }
        var box = new GameObject("Bin_Reject");
        box.transform.SetParent(area, false);
        box.transform.position = new Vector3(8.1f, 0f, 6.6f);
        Vector3 size = new(1.2f, 0.7f, 0.9f);
        bins[3] = Bin(box, true, default, new Vector3(0f, 0.06f + size.y / 2f, 0f), size, 0.45f, false);

        // 출발 버튼
        Cube(area, "ButtonPost", new(2.1f, 0.5f, 6.4f), new(0.12f, 1f, 0.12f), "M_Ink");
        var bell = Cube(area, "DepartButton", new(2.1f, 1.05f, 6.36f), new(0.24f, 0.18f, 0.2f), "M_ItemRed");

        var game = new GameObject("ParcelGame").AddComponent<ParcelGame>();
        var so = new SerializedObject(game);
        void Set(string f, Object v) { if (v == null) throw new System.Exception($"{f} 없음"); so.FindProperty(f).objectReferenceValue = v; }
        Set("cam", cam); Set("player", player);
        Set("scalePad", pad.GetComponent<BoxCollider>()); Set("departButton", bell.GetComponent<Collider>());
        Set("parcelPrefab", AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Parcels/Parcel.prefab"));
        Set("approveMaterial", WarehouseGameSetup.Mat("M_ItemGreen")); Set("rejectMaterial", WarehouseGameSetup.Mat("M_ItemRed")); Set("tapeMaterial", WarehouseGameSetup.Mat("M_SafetyYellow"));
        var list = so.FindProperty("bins");
        list.arraySize = bins.Length;
        for (int k = 0; k < bins.Length; k++) list.GetArrayElementAtIndex(k).objectReferenceValue = bins[k];
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"[Parcel] 장면 저장 {ScenePath}");
    }

    /// <summary>안쪽 공간 둘레에 바닥 · 벽 충돌을 세운다. 앞(-z)은 낮은 턱만. open = 겉모습은 이미 있음(롤테이너)</summary>
    static SortBin Bin(GameObject go, bool reject, ShipMode ship, Vector3 c, Vector3 s, float lip, bool open)
    {
        const float T = 0.05f;
        void Wall(string n, Vector3 at, Vector3 size)
        {
            if (!open) { Cube(go.transform, n, go.transform.TransformPoint(at), size, "M_ItemRed"); return; }
            var w = new GameObject("Col_" + n);
            w.transform.SetParent(go.transform, false);
            w.transform.localPosition = at;
            w.AddComponent<BoxCollider>().size = size;
        }
        float y0 = c.y - s.y / 2f;
        Wall("Floor", new(c.x, y0 - T / 2f, c.z), new(s.x + 2f * T, T, s.z + 2f * T));
        Wall("Left", new(c.x - s.x / 2f - T / 2f, c.y, c.z), new(T, s.y, s.z));
        Wall("Right", new(c.x + s.x / 2f + T / 2f, c.y, c.z), new(T, s.y, s.z));
        Wall("Back", new(c.x, c.y, c.z + s.z / 2f + T / 2f), new(s.x + 2f * T, s.y, T));
        Wall("Lip", new(c.x, y0 + lip / 2f, c.z - s.z / 2f - T / 2f), new(s.x + 2f * T, lip, T));
        var b = go.AddComponent<SortBin>();
        b.reject = reject; b.ship = ship; b.innerCenter = c; b.innerSize = s;
        return b;
    }

    static GameObject Cube(Transform parent, string name, Vector3 at, Vector3 size, string mat)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = name;
        g.transform.SetParent(parent, false);
        g.transform.position = at; g.transform.localScale = size;
        g.GetComponent<Renderer>().sharedMaterial = WarehouseGameSetup.Mat(mat);
        return g;
    }

    static void Mark(Transform parent, Vector3 at, Vector3 size) => Object.DestroyImmediate(Cube(parent, "FloorMark", at, size, "M_SafetyYellow").GetComponent<Collider>());
}
