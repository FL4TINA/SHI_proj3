using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// ShipyardSite 장면의 공정 장비를 삼성중공업 장비 모델(yard_fleet, Art/ShipyardFleet/Models/shi_*)로 바꾼다 (2026-12-13).
///  - 트랜스포터: shi_tp_400 (400톤급, 데크 19 × 6.5 m, 데크 높이 1.8 m). 데크가 오르내려야 해서 메시를 차대 / 데크 둘로 나눈다
///  - 받침대: shi_support_set(서포트 격자)에서 기둥 하나(밑판·기둥·반목)를 잘라 쓴다
///  - 지게차 2대 (강재 = shi_forklift_42, 부재·패널 = shi_forklift_25): SiteForkliftRunner가 움직인다
/// 나눈 메시는 Art/ShipyardFleet/SiteParts/*.asset으로 저장하고, 빌더(ShipyardSiteBuilder)에 넣은 뒤 구운 장면의 장비만 바꿔 저장한다.
/// 천장 크레인·강재 갠트리·절단/용접 갠트리는 삼성·현대 장비 목록에 맞는 모델이 없어 그대로 둔다 (docs/shipyard-equipment-swap.md)
/// </summary>
public static class ShipyardSiteEquipment
{
    const string ModelDir = "Assets/_Project/Art/ShipyardFleet/Models/";
    const string PartDir = "Assets/_Project/Art/ShipyardFleet/SiteParts";
    const string SiteScenePath = "Assets/_Project/Scenes/ShipyardSite.unity";

    const string Transporter = "shi_tp_400";
    const float TpDeckHeight = 1.8f;     // yard_fleet: shi_tp_400 deck_h
    const float TpDeckHalfLen = 9.5f;    // 데크 길이 19 m의 절반. 이보다 바깥 = 앞뒤 운전실 (데크와 같이 움직임)
    const float TpDeckSplitY = 1.0f;     // 조각(섬) 중심이 이보다 높으면 데크 쪽 (데크 밑면 1.25 m, 바퀴·서스펜션은 아래)
    const string Support = "shi_support_set";
    const string ForkSteel = "shi_forklift_42", ForkParts = "shi_forklift_25";

    [MenuItem("SHI/Shipyard Fleet/Use SHI Equipment In Site")]
    public static void UseShiEquipment()
    {
        if (EditorApplication.isPlaying) { Debug.LogWarning("Play 모드를 끄고 실행하세요"); return; }
        var tp = AssetDatabase.LoadAssetAtPath<GameObject>(ModelDir + Transporter + ".fbx");
        var sp = AssetDatabase.LoadAssetAtPath<GameObject>(ModelDir + Support + ".fbx");
        if (tp == null || sp == null) { Debug.LogError("장비 FBX가 없습니다: " + Transporter + ", " + Support); return; }
        if (!AssetDatabase.IsValidFolder(PartDir)) AssetDatabase.CreateFolder("Assets/_Project/Art/ShipyardFleet", "SiteParts");

        // 1) 트랜스포터: 차대 / 데크
        var tpMesh = tp.GetComponent<MeshFilter>().sharedMesh;
        var islands = Islands(tpMesh);
        var deckIsl = new HashSet<int>(Enumerable.Range(0, islands.Count)
            .Where(i => islands[i].center.y > TpDeckSplitY || Mathf.Abs(islands[i].center.x) > TpDeckHalfLen));
        var chassis = Cut(tpMesh, islands, i => !deckIsl.Contains(i), Vector3.zero, Transporter + "_Chassis");
        var deck = Cut(tpMesh, islands, i => deckIsl.Contains(i), Vector3.zero, Transporter + "_Deck");

        // 2) 받침대: 격자 가운데 줄의 기둥 하나 (기둥 간격 약 3 m, 밑판 0.8 m → 중심에서 0.6 m 안의 조각)
        var spMesh = sp.GetComponent<MeshFilter>().sharedMesh;
        var spIsl = Islands(spMesh);
        var target = new Vector2(0f, 1.83f);
        int seedIsl = Enumerable.Range(0, spIsl.Count).OrderBy(i => (XZ(spIsl[i].center) - target).sqrMagnitude).First();
        Vector2 postC = XZ(spIsl[seedIsl].center);
        var postIsl = new HashSet<int>(Enumerable.Range(0, spIsl.Count).Where(i => (XZ(spIsl[i].center) - postC).magnitude < 0.6f));
        var post = Cut(spMesh, spIsl, postIsl.Contains, new Vector3(postC.x, 0f, postC.y), Support + "_Post");

        chassis = SaveMesh(chassis); deck = SaveMesh(deck); post = SaveMesh(post);

        // 3) 빌더에 넣고 장면의 장비 교체
        var scene = EditorSceneManager.OpenScene(SiteScenePath, OpenSceneMode.Single);
        var builder = Object.FindAnyObjectByType<ShipyardSiteBuilder>();
        var so = new SerializedObject(builder);
        so.FindProperty("tpChassisMesh").objectReferenceValue = chassis;
        so.FindProperty("tpDeckMesh").objectReferenceValue = deck;
        so.FindProperty("tpDeckHeight").floatValue = TpDeckHeight;
        so.FindProperty("supportMesh").objectReferenceValue = post;
        SetMats(so.FindProperty("tpMaterials"), tp.GetComponent<MeshRenderer>().sharedMaterials);
        SetMats(so.FindProperty("supportMaterials"), sp.GetComponent<MeshRenderer>().sharedMaterials);
        so.FindProperty("forkliftSteelModel").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(ModelDir + ForkSteel + ".fbx");
        so.FindProperty("forkliftPartsModel").objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>(ModelDir + ForkParts + ".fbx");
        so.ApplyModifiedPropertiesWithoutUndo();
        var (nt, ns) = builder.ApplyEquipmentModels();
        int nf = builder.ApplyForklifts();

        EditorUtility.SetDirty(builder);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"SHI 장비: 트랜스포터 {nt}대 → {Transporter} (차대 {chassis.triangles.Length / 3} / 데크 {deck.triangles.Length / 3} 삼각형, 데크 조각 {deckIsl.Count}/{islands.Count}), " +
                  $"받침대 {ns}줄 → {Support} 기둥 (조각 {postIsl.Count}개, 높이 {post.bounds.max.y:F2} m), 지게차 {nf}대 ({ForkSteel}, {ForkParts}), {SiteScenePath} 저장");
    }

    static Vector2 XZ(Vector3 v) => new(v.x, v.z);

    static void SetMats(SerializedProperty p, Material[] mats)
    {
        p.arraySize = mats.Length;
        for (int i = 0; i < mats.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = mats[i];
    }

    static Mesh SaveMesh(Mesh m)
    {
        string path = $"{PartDir}/{m.name}.asset";
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (old != null) { EditorUtility.CopySerialized(m, old); old.name = m.name; EditorUtility.SetDirty(old); AssetDatabase.SaveAssets(); return old; }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    /// <summary>연결된 조각(섬): 같은 위치의 정점(면마다 나뉜 정점 포함)을 합쳐 삼각형으로 이어진 묶음. 각 섬의 삼각형 목록 (서브메시, 시작 인덱스)과 중심</summary>
    struct Island { public List<(int sub, int tri)> tris; public Vector3 center; }

    static List<Island> Islands(Mesh m)
    {
        var v = m.vertices;
        var weld = new Dictionary<Vector3Int, int>();
        var key = new int[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            var k = Vector3Int.RoundToInt(v[i] * 1000f);
            if (!weld.TryGetValue(k, out int id)) { id = weld.Count; weld[k] = id; }
            key[i] = id;
        }
        var parent = Enumerable.Range(0, weld.Count).ToArray();
        int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
        for (int s = 0; s < m.subMeshCount; s++)
        {
            var t = m.GetTriangles(s);
            for (int i = 0; i < t.Length; i += 3)
            {
                int a = Find(key[t[i]]), b = Find(key[t[i + 1]]), c = Find(key[t[i + 2]]);
                parent[b] = a; parent[Find(c)] = Find(a);
            }
        }
        var byRoot = new Dictionary<int, int>();
        var list = new List<Island>();
        var sum = new List<Vector3>();
        var cnt = new List<int>();
        for (int s = 0; s < m.subMeshCount; s++)
        {
            var t = m.GetTriangles(s);
            for (int i = 0; i < t.Length; i += 3)
            {
                int r = Find(key[t[i]]);
                if (!byRoot.TryGetValue(r, out int idx))
                {
                    idx = list.Count; byRoot[r] = idx;
                    list.Add(new Island { tris = new List<(int, int)>() }); sum.Add(Vector3.zero); cnt.Add(0);
                }
                list[idx].tris.Add((s, i));
                sum[idx] += v[t[i]] + v[t[i + 1]] + v[t[i + 2]];
                cnt[idx] += 3;
            }
        }
        for (int i = 0; i < list.Count; i++) { var x = list[i]; x.center = sum[i] / cnt[i]; list[i] = x; }
        return list;
    }

    /// <summary>고른 섬들의 삼각형만 남긴 새 메시 (서브메시 수·재질 순서 그대로, 비어도 유지). origin을 원점으로 옮김</summary>
    static Mesh Cut(Mesh src, List<Island> islands, System.Func<int, bool> keep, Vector3 origin, string name)
    {
        var v = src.vertices; var n = src.normals; var uv = src.uv;
        var map = new Dictionary<int, int>();
        var nv = new List<Vector3>(); var nn = new List<Vector3>(); var nuv = new List<Vector2>();
        var subs = new List<int>[src.subMeshCount];
        for (int s = 0; s < subs.Length; s++) subs[s] = new List<int>();
        var srcTris = new int[src.subMeshCount][];
        for (int s = 0; s < srcTris.Length; s++) srcTris[s] = src.GetTriangles(s);
        for (int k = 0; k < islands.Count; k++)
        {
            if (!keep(k)) continue;
            foreach (var (s, i) in islands[k].tris)
                for (int j = 0; j < 3; j++)
                {
                    int vi = srcTris[s][i + j];
                    if (!map.TryGetValue(vi, out int ni))
                    {
                        ni = nv.Count; map[vi] = ni;
                        nv.Add(v[vi] - origin);
                        if (n.Length > 0) nn.Add(n[vi]);
                        if (uv.Length > 0) nuv.Add(uv[vi]);
                    }
                    subs[s].Add(ni);
                }
        }
        var m = new Mesh { name = name, indexFormat = nv.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
        m.SetVertices(nv);
        if (nn.Count > 0) m.SetNormals(nn);
        if (nuv.Count > 0) m.SetUVs(0, nuv);
        m.subMeshCount = subs.Length;
        for (int s = 0; s < subs.Length; s++) m.SetTriangles(subs[s], s);
        m.RecalculateBounds();
        if (nn.Count == 0) m.RecalculateNormals();
        return m;
    }
}
