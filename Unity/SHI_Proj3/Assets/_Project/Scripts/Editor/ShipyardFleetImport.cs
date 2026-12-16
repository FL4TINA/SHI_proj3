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

    // ───────── 조선소 장면(ShipyardSite)에 회사별 장비 전시 ─────────
    const string SiteScenePath = "Assets/_Project/Scenes/ShipyardSite.unity";
    const string ParkRootName = "FleetPark";

    // 회사마다: 소형 장비 구역(조선소 남쪽 울타리 밖 땅, x −225 ~ −65), 구역 바닥 색 (2026-12-14 배치를 바꾸며 부지 밖으로 옮김)
    static readonly (string prefix, string label, float zMin, float zMax, Color pad)[] ParkBands =
    {
        ("hd_",  "HD Hyundai Heavy (Ulsan)", -205f, -165f, new Color(0.47f, 0.50f, 0.55f)),   // 2줄
        ("shi_", "Samsung Heavy (Geoje)",    -163f, -113f, new Color(0.45f, 0.53f, 0.50f)),   // 3줄
        ("hw_",  "Hanwha Ocean (Geoje)",     -111f, -75f, new Color(0.55f, 0.51f, 0.46f)),   // 1줄
    };
    const float ParkXMin = -225f, ParkXMax = -65f;

    /// <summary>
    /// ShipyardSite 장면을 열고 장비 39개를 회사별로 둔다 (루트 FleetPark, 다시 누르면 새로 만듦).
    ///  - 트랜스포터·SPMT·지게차·스키드 로더·받침대: 조선소 남쪽 울타리 밖, 회사마다 띠 하나(바닥 색·이름표)
    ///  - 해상 크레인: 안벽 북쪽 바다, 동쪽 FLNG선 너머에서 동쪽으로 회사 순서대로
    ///  - 골리앗 크레인(폭 약 200 m): 부지 동쪽 바깥 땅, 회사 순서대로 (2026-12-14: 서쪽 → 동쪽)
    /// 시뮬레이션(ShipyardSim)과는 상관없는 전시용 정적 오브젝트다.
    /// </summary>
    [MenuItem("SHI/Shipyard Fleet/Place In Shipyard Site")]
    public static void PlaceInShipyardSite()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(SiteScenePath, OpenSceneMode.Single);
        foreach (var r in scene.GetRootGameObjects())
            if (r.name == ParkRootName || r.name == YardGoliathRoot) Object.DestroyImmediate(r);

        var models = AssetDatabase.FindAssets("t:Model", new[] { ModelFolder.TrimEnd('/') })
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToList();
        var park = new GameObject(ParkRootName);
        int placed = 0;
        float seaX = 340f;                                         // 해상 크레인: 동쪽 FLNG선 너머에서 동쪽(+x)으로
        float goliathZ = 380f;                                     // 골리앗: 북쪽에서 남쪽(−z)으로
        const float goliathX = 405f;                               // 골리앗 서쪽 끝 (부지 동쪽 경계 385 바깥)

        foreach (var (prefix, label, zMin, zMax, pad) in ParkBands)
        {
            var root = new GameObject("Fleet_" + prefix.TrimEnd('_')).transform;
            root.SetParent(park.transform, false);
            var mine = models.Where(p => Path.GetFileNameWithoutExtension(p).StartsWith(prefix)).ToList();

            // 바닥 띠 + 이름표
            var padGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            padGo.name = "Pad";
            padGo.transform.SetParent(root, false);
            padGo.transform.localScale = new Vector3(ParkXMax - ParkXMin + 6f, 0.06f, zMax - zMin);
            padGo.transform.position = new Vector3((ParkXMin + ParkXMax) / 2f, 0.03f, (zMin + zMax) / 2f);
            Object.DestroyImmediate(padGo.GetComponent<Collider>());
            padGo.GetComponent<Renderer>().sharedMaterial = PadMaterial(prefix, pad);
            BigLabel(label, new Vector3(ParkXMin + 1f, 0.1f, zMin + 3.5f), 3.2f, root);

            // 소형 장비: 띠 안에서 줄 바꿈 배치 (길이 방향 = x)
            float x = ParkXMin, rowZ = zMin + 7f, rowDepth = 0f;   // 앞 7 m는 회사 이름표 자리
            foreach (var path in mine.Where(p => !IsCrane(Path.GetFileNameWithoutExtension(p))))
            {
                var go = Spawn(path, root);
                var b = Bounds(go);
                if (x + b.size.x > ParkXMax && x > ParkXMin) { x = ParkXMin; rowZ += rowDepth + 5f; rowDepth = 0f; }
                go.transform.position += new Vector3(x - b.min.x, 0f, rowZ - b.min.z);
                SmallLabel(go, root);
                x += b.size.x + 5f;
                rowDepth = Mathf.Max(rowDepth, b.size.z);
                placed++;
                if (rowZ + rowDepth > zMax) Debug.LogWarning($"FleetPark: {Path.GetFileNameWithoutExtension(path)} 이(가) {label} 띠 밖으로 나감");
            }

            // 크레인
            foreach (var path in mine.Where(p => IsCrane(Path.GetFileNameWithoutExtension(p))))
            {
                var id = Path.GetFileNameWithoutExtension(path);
                var go = Spawn(path, root);
                var b = Bounds(go);
                if (id.Contains("floating"))
                {
                    // 바지선 밑면이 수면 아래 4 m (흘수), 안벽에서 25 m 떨어져서
                    float y = ShipyardSiteLayout.SeaY - 4f;
                    go.transform.position += new Vector3(seaX - b.min.x, y - b.min.y, ShipyardSiteLayout.QuayZ + 25f - b.min.z);
                    seaX += b.size.x + 30f;
                }
                else
                {
                    go.transform.position += new Vector3(goliathX - b.min.x, -0.1f - b.min.y, goliathZ - b.max.z);
                    goliathZ -= b.size.z + 25f;
                }
                var nb = Bounds(go);
                BigLabel(label + "  " + id, new Vector3(nb.min.x, nb.min.y + 0.2f, nb.min.z - 9f), 3.2f, root);
                placed++;
            }
        }

        string yg = PlaceYardGoliath(models);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"FleetPark: {placed} 장비 배치, {yg}, {SiteScenePath} 저장");
    }

    const string YardGoliathRoot = "YardGoliath";
    const string YardGoliathModel = "shi_goliath_800";
    /// <summary>골리앗 다리 바깥 x (야적장 가장자리에서): 서쪽 큰길(−288까지)과 도크 서쪽 길(−159부터) 사이에 다리가 서게</summary>
    const float GoliathLegOutset = 4f;
    /// <summary>골리앗 앞뒤(z) 다리 벌림 m: 모델(61 m)을 이만큼 줄여 야적장 끝 줄 칸까지 훅이 닿게. TODO(팀 확정)</summary>
    const float GoliathDepth = 26f;

    static Transform Box(string name, Transform parent, Vector3 pos, Vector3 size, Material m)
    {
        var o = GameObject.CreatePrimitive(PrimitiveType.Cube);
        o.name = name;
        o.transform.SetParent(parent, false);
        o.transform.position = pos;
        o.transform.localScale = size;
        Object.DestroyImmediate(o.GetComponent<Collider>());
        o.GetComponent<Renderer>().sharedMaterial = m;
        return o.transform;
    }

    /// <summary>
    /// 야적장 골리앗 크레인. 2026-12-14 팀 요청 「서쪽 야적장에 삼성중공업 골리앗」 → 2026-12-15 팀 요청 「모든 적치장에 골리앗」 (임시 야적장 포함).
    /// SHI 800 t 골리앗 모델을 야적장 폭(+ 양옆 여유)에 맞춰 같은 비율로 줄여 양옆 레일 위에 세운다. 레일 따라 z로 오가며 블록을 들어 트랜스포터에 싣고 내린다 (YardGoliath, 2026-12-15).
    /// 다리 자리: 바깥이 비어 있으면 야적장 가장자리에서 GoliathLegOutset m 바깥, 공장 · 건물 벽이 붙어 있으면 1 m 안쪽.
    /// TODO(팀 확정): 실제 경간 195 m는 야적장보다 넓어 줄였다
    /// </summary>
    static string PlaceYardGoliath(System.Collections.Generic.List<string> models)
    {
        var path = models.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == YardGoliathModel);
        if (path == null) return "야적장 골리앗 못 놓음 (모델 없음)";
        var root = new GameObject(YardGoliathRoot).transform;
        var railMat = PadMaterial("rail", new Color(0.22f, 0.23f, 0.25f));
        var sb = new System.Text.StringBuilder("야적장 골리앗");
        foreach (var yard in ShipyardSiteLayout.Stations.Where(s => s.Role == SiteRole.Yard))
        {
            var a = yard.Area;
            float x0 = Blocked(a.xMin - GoliathLegOutset, a.center.y, yard) ? a.xMin + 1f : a.xMin - GoliathLegOutset;
            float x1 = Blocked(a.xMax + GoliathLegOutset, a.center.y, yard) ? a.xMax - 1f : a.xMax + GoliathLegOutset;
            float cx = (x0 + x1) / 2f;
            float railZ0 = a.yMin + 1f, railZ1 = a.yMax - 1f;
            var yr = new GameObject("Goliath_" + yard.Code).transform;
            yr.SetParent(root, false);

            // 크레인: 경간(x)을 다리 사이에 맞춰 같은 비율로. 앞뒤(z) 다리 벌림은 GoliathDepth로 줄여 끝 줄 칸까지 훅이 닿게
            var go = Spawn(path, yr);
            go.name = YardGoliathModel;
            var b = Bounds(go);
            float k = (x1 - x0) / b.size.x;
            float kz = Mathf.Min(k, GoliathDepth / b.size.z);
            go.transform.localScale = new Vector3(k, k, kz);
            b = Bounds(go);

            // 훅이 닿아야 하는 범위: 이 야적장 칸 · 줄 통로 노드
            float hzMin = float.MaxValue, hzMax = float.MinValue;
            foreach (var st in SiteRoutes.YardSlots)
                if (ShipyardSiteLayout.YardCodeOfSlot(st.Name) == yard.Code) { hzMin = Mathf.Min(hzMin, st.Pos.z); hzMax = Mathf.Max(hzMax, st.Pos.z); }
            foreach (var kv in SiteRoutes.Graph.Pos)
                if (kv.Key.StartsWith(yard.Code + "_L")) { hzMin = Mathf.Min(hzMin, kv.Value.y); hzMax = Mathf.Max(hzMax, kv.Value.y); }
            // 마스터 명세 (2026-12-16) 9장: 훅 범위 = 야적장 부지 전체 (면적 배치에서 배치 구역 어디든 놓을 수 있게)
            hzMin = Mathf.Min(hzMin, a.yMin); hzMax = Mathf.Max(hzMax, a.yMax);
            railZ0 = Mathf.Min(railZ0, hzMin - b.extents.z - 1f);
            railZ1 = Mathf.Max(railZ1, hzMax + b.extents.z + 1f);
            float z0 = (hzMin + hzMax) / 2f;
            go.transform.position += new Vector3(cx - b.center.x, -0.1f - b.min.y, z0 - b.center.z);
            b = Bounds(go);

            // 트롤리 · 로프 · 훅 · 스프레더 빔 (모델은 한 덩어리라 따로 만들어 움직임)
            float trolleyY = b.max.y - 0.12f * b.size.y;
            var trolley = Box("Trolley", yr, new Vector3(cx, trolleyY + 2.5f, z0), new Vector3(12f, 5f, 14f), PadMaterial("goliath_trolley", new Color(0.95f, 0.75f, 0.1f)));
            var rope = Box("Rope", yr, new Vector3(cx, trolleyY / 2f, z0), new Vector3(0.25f, trolleyY, 0.25f), PadMaterial("goliath_rope", new Color(0.15f, 0.15f, 0.15f)));
            var hook = Box("Hook", yr, new Vector3(cx, 14f, z0), new Vector3(2.4f, 1.6f, 2.4f), PadMaterial("goliath_hook", new Color(0.85f, 0.2f, 0.15f)));
            var spreader = Box("Spreader", hook, hook.position + new Vector3(0f, -0.6f, 0f), new Vector3(1.2f, 0.7f, 16f), PadMaterial("goliath_trolley", new Color(0.95f, 0.75f, 0.1f)));
            var yg = yr.gameObject.AddComponent<YardGoliath>();
            yg.YardCode = yard.Code;
            yg.Gantry = go.transform; yg.Trolley = trolley; yg.Rope = rope; yg.Hook = hook;
            yg.GantryOffsetZ = go.transform.position.z - z0;
            yg.TrolleyY = trolleyY;
            yg.XMin = Mathf.Min(x0 + 6f, a.xMin); yg.XMax = Mathf.Max(x1 - 6f, a.xMax); yg.ZMin = hzMin; yg.ZMax = hzMax;   // 부지 전체 (명세 9장)
            yg.CapacityT = 800f; yg.RiggingT = 8f;   // 2026-12-15 팀 답: 800 t급 그대로, 와이어 3 t + 스프레더 빔 5 t

            // 레일 2줄 (바닥에 붙은 납작한 강재 띠)
            foreach (float x in new[] { x0, x1 })
                Box("Rail", yr, new Vector3(x, 0.125f, (railZ0 + railZ1) / 2f), new Vector3(1.2f, 0.25f, railZ1 - railZ0), railMat);
            BigLabel("Samsung Heavy  shi_goliath_800 (x" + k.ToString("0.00") + ") · 800 t", new Vector3(x0, 0.2f, a.yMin + 2f), 3.2f, yr);
            sb.Append($" · {yard.Code} 경간 {x1 - x0:F0} m 높이 {b.size.y:F0} m");
        }
        return sb.ToString();
    }

    /// <summary>점(x, z)이 다른 공정 · 건물 안이면 true (골리앗 다리를 거기 세울 수 없음)</summary>
    static bool Blocked(float x, float z, SiteStation self)
    {
        var p = new Vector2(x, z);
        foreach (var s in ShipyardSiteLayout.Stations) if (s != self && s.Kind == SiteKind.Building && s.Area.Contains(p)) return true;   // 도크 앞마당 같은 야외 바닥은 괜찮음
        foreach (var f in ShipyardSiteLayout.Facilities) if (f.Area.Contains(p)) return true;
        return false;
    }

    static GameObject Spawn(string path, Transform parent)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
        go.transform.position = Vector3.zero;
        return go;
    }

    static void SmallLabel(GameObject target, Transform parent)
    {
        var b = Bounds(target);
        var t = BigLabel(target.name, new Vector3(b.min.x, 0.1f, b.min.z - 0.6f), 1.1f, parent);
        t.anchor = TextAnchor.UpperLeft;
    }

    /// <summary>바닥에 눕힌 글자. height = 글자 높이 m (위에서 볼 때 −z 쪽이 아래)</summary>
    static TextMesh BigLabel(string text, Vector3 pos, float height, Transform parent)
    {
        var t = new GameObject("Label_" + text).AddComponent<TextMesh>();
        t.transform.SetParent(parent, true);
        t.text = text;
        t.fontSize = 64;
        t.characterSize = height / 6.4f;   // fontSize 64 기준, 글자 높이 ≈ characterSize × 6.4 m
        t.anchor = TextAnchor.LowerLeft;
        t.color = Color.white;
        t.transform.SetPositionAndRotation(pos, Quaternion.Euler(90f, 0f, 0f));
        return t;
    }

    static Material PadMaterial(string prefix, Color c)
    {
        string path = $"Assets/_Project/Art/ShipyardFleet/M_FleetPad_{prefix.TrimEnd('_')}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetColor("_BaseColor", c);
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
