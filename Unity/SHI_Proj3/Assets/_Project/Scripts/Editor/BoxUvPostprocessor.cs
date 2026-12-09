using UnityEditor;
using UnityEngine;

/// <summary>
/// 실사 머티리얼 (2026-12-10): Blender에서 UV 없이 내보낸 메시(선반 SM_GtpRack, AGV, 로봇팔 마디 등)에
/// 임포트할 때 상자 투영 UV를 만들어 준다. 그래야 칠한 금속·고무 같은 텍스처가 붙는다.
///
/// 규칙은 TiledBoxUv와 같다: 1 UV = 1 m, 면 법선이 가장 큰 축으로 투영 (윗면 x·z, 옆면 z·y, 앞뒷면 x·y).
/// 메시 로컬 좌표(m) 기준이라 같은 메시는 어디에 놓여도 같은 무늬다.
/// 이미 UV가 있는 메시(컨베이어·펜스·상자 등)는 건드리지 않는다. 대상은 _Project/Art/Models 아래 FBX만.
/// 모델을 다시 임포트하면 적용된다 (Reimport).
/// </summary>
public class BoxUvPostprocessor : AssetPostprocessor
{
    const string Folder = "Assets/_Project/Art/Models/";

    void OnPostprocessModel(GameObject root)
    {
        if (!assetPath.StartsWith(Folder)) return;
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true)) AddUv(mf.sharedMesh);
        foreach (var sm in root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) AddUv(sm.sharedMesh);
    }

    static void AddUv(Mesh mesh)
    {
        if (mesh == null || mesh.uv.Length == mesh.vertexCount) return;
        var v = mesh.vertices;
        var n = mesh.normals;
        if (n.Length != v.Length) { mesh.RecalculateNormals(); n = mesh.normals; }
        var uv = new Vector2[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            float ax = Mathf.Abs(n[i].x), ay = Mathf.Abs(n[i].y), az = Mathf.Abs(n[i].z);
            if (ay >= ax && ay >= az) uv[i] = new Vector2(v[i].x, v[i].z);
            else if (ax >= az) uv[i] = new Vector2(v[i].z * Mathf.Sign(n[i].x), v[i].y);
            else uv[i] = new Vector2(-v[i].x * Mathf.Sign(n[i].z), v[i].y);
        }
        mesh.uv = uv;
        mesh.RecalculateTangents();   // 노멀맵용
    }
}
