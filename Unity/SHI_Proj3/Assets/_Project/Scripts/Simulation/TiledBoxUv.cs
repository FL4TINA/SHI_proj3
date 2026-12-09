using UnityEngine;

/// <summary>
/// 크기를 늘린 큐브(바닥·벽)에 텍스처가 늘어나 보이지 않게, UV를 "월드 좌표 1 m = 1 UV"로 다시 만든다.
/// 면마다 그 면에 평행한 두 축을 쓴다 (윗면 x·z, 앞뒷면 x·y, 옆면 z·y). 월드 좌표라 벽 조각끼리 무늬가 이어진다.
/// 머티리얼 Tiling = 1 / (텍스처 한 장이 덮을 m). 예: 콘크리트 4 m → 0.25.
///
/// 만든 메시는 저장하지 않는다 (DontSave). 장면에는 원래 큐브(source)만 남고, 켤 때마다 다시 만든다.
/// 회전 없는 상자를 가정한다 (그레이박스 바닥·벽은 모두 축 정렬).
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
        built.RecalculateTangents();   // 노멀맵용
        built.RecalculateBounds();
        mf.sharedMesh = built;
    }
}
