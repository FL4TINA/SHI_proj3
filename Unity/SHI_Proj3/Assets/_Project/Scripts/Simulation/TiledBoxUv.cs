using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 크기를 늘린 큐브(바닥·벽)에 텍스처가 늘어나 보이지 않게, UV를 "월드 좌표 1 m = 1 UV"로 다시 만든다.
/// 면마다 그 면에 평행한 두 축을 쓴다 (윗면 x·z, 앞뒷면 x·y, 옆면 z·y). 월드 좌표라 벽 조각끼리 무늬가 이어진다.
/// 머티리얼 Tiling = 1 / (텍스처 한 장이 덮을 m). 예: 콘크리트 4 m → 0.25.
///
/// 만든 메시는 저장하지 않는다 (DontSave). 장면에는 원래 큐브(source)만 남고, 켤 때마다 다시 만든다.
/// 회전 없는 상자를 가정한다 (그레이박스 바닥·벽은 모두 축 정렬).
///
/// 라이트맵용 UV2도 만든다 (조명 굽기, 2026-12-10): 면 6개를 겹치지 않게 실제 크기 비율대로 한 장(0~1)에 늘어놓는다.
/// UV0(월드 m)은 면끼리 겹쳐서 라이트맵에 쓸 수 없다. 같은 크기면 같은 배치가 나오므로 다시 만들어도 구운 결과가 맞는다.
/// </summary>
[ExecuteAlways, RequireComponent(typeof(MeshFilter))]
public class TiledBoxUv : MonoBehaviour
{
    [SerializeField] Mesh source;   // 원래 메시 (기본 큐브). 처음 켤 때 MeshFilter에서 가져온다
    Mesh built;

    void OnEnable() => Rebuild();

    void OnDisable()
    {
        var mf = GetComponent<MeshFilter>();
        if (mf != null && source != null) mf.sharedMesh = source;   // 꺼지면 원래 큐브로 (저장될 때도 이 상태)
        if (built != null) { if (Application.isPlaying) Destroy(built); else DestroyImmediate(built); }
    }

    [ContextMenu("Rebuild UV")]
    public void Rebuild()
    {
        var mf = GetComponent<MeshFilter>();
        if (source == null)
        {
            if (mf.sharedMesh == null || mf.sharedMesh == built) return;
            source = mf.sharedMesh;
        }
        if (built == null) built = new Mesh { name = source.name + "_TiledUv", hideFlags = HideFlags.DontSave };

        var verts = source.vertices;
        var normals = source.normals;
        var uvs = new Vector2[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            Vector3 w = transform.TransformPoint(verts[i]);
            Vector3 n = normals[i];
            float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
            if (ay >= ax && ay >= az) uvs[i] = new Vector2(w.x, w.z);        // 윗면·밑면
            else if (ax >= az) uvs[i] = new Vector2(w.z * Mathf.Sign(n.x), w.y); // 옆면 (바깥에서 봐서 오른쪽이 +u)
            else uvs[i] = new Vector2(-w.x * Mathf.Sign(n.z), w.y);             // 앞뒷면
        }

        built.Clear();
        built.vertices = verts;
        built.normals = normals;
        built.triangles = source.triangles;
        built.uv = uvs;
        built.uv2 = LightmapUv(verts, normals, transform.lossyScale);
        built.RecalculateTangents();   // 노멀맵용
        built.RecalculateBounds();
        mf.sharedMesh = built;
    }

    /// <summary>
    /// 면별 UV2: 면(법선 방향 6개)마다 실제 크기(m)의 사각형을 만들어 줄 단위로 늘어놓고(큰 것부터), 전체를 0~1로 줄인다.
    /// 면 사이 여백은 전체 크기의 3 % (라이트맵 번짐 방지)
    /// </summary>
    static Vector2[] LightmapUv(Vector3[] verts, Vector3[] normals, Vector3 scale)
    {
        scale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        // 면 번호: 0 +x, 1 −x, 2 +y, 3 −y, 4 +z, 5 −z. 면 크기 (가로, 세로) m
        var size = new Vector2[6];
        for (int f = 0; f < 6; f++)
        {
            int axis = f / 2;
            size[f] = axis == 0 ? new Vector2(scale.z, scale.y) : axis == 1 ? new Vector2(scale.x, scale.z) : new Vector2(scale.x, scale.y);
        }
        float area = 0f, maxW = 0f;
        foreach (var v in size) { area += v.x * v.y; maxW = Mathf.Max(maxW, v.x); }
        float pad = 0.03f * Mathf.Sqrt(area);
        float rowWidth = Mathf.Max(maxW, Mathf.Sqrt(area) * 1.2f);

        // 줄 채우기 (높이 큰 면부터)
        var order = new List<int> { 0, 1, 2, 3, 4, 5 };
        order.Sort((a, b) => size[b].y.CompareTo(size[a].y));
        var origin = new Vector2[6];
        float x = pad, y = pad, rowH = 0f, usedW = 0f;
        foreach (int f in order)
        {
            if (x + size[f].x + pad > rowWidth + pad && x > pad) { x = pad; y += rowH + pad; rowH = 0f; }
            origin[f] = new Vector2(x, y);
            x += size[f].x + pad;
            usedW = Mathf.Max(usedW, x);
            rowH = Mathf.Max(rowH, size[f].y);
        }
        float total = Mathf.Max(usedW, y + rowH + pad);

        var uv2 = new Vector2[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            Vector3 n = normals[i], v = verts[i] + new Vector3(0.5f, 0.5f, 0.5f);   // 큐브 −0.5~0.5 → 0~1
            float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
            int f; Vector2 t;
            if (ax >= ay && ax >= az) { f = n.x > 0 ? 0 : 1; t = new Vector2(v.z, v.y); }
            else if (ay >= az) { f = n.y > 0 ? 2 : 3; t = new Vector2(v.x, v.z); }
            else { f = n.z > 0 ? 4 : 5; t = new Vector2(v.x, v.y); }
            uv2[i] = (origin[f] + Vector2.Scale(t, size[f])) / total;
        }
        return uv2;
    }
}
