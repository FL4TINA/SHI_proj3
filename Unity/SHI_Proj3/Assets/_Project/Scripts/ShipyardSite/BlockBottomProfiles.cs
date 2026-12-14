using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 블록 모양마다 "밑면 높이 지도" (눕힌 자세, 블록 로컬 좌표).
/// 칸 (i, k) = 폭 방향 x를 Nx등분, 길이 방향 z를 Nz등분한 칸 가운데에서 위로 쏜 선이 처음 닿는 메시 높이 ÷ 블록 높이 (0 ~ 1).
/// 그 자리에 메시가 없으면 −1. 모델은 크기 코드에 맞춰 축마다 늘이고 줄이기만 하므로 이 비율은 블록 크기와 상관없다.
///
/// 핀 지그(조립 칸)의 핀 높이와 적치장 스크류 잭 높이에 쓴다.
/// WebGL에서는 메시 꼭짓점을 읽을 수 없어서(isReadable 끔) 편집기에서 미리 계산해 둔다:
/// 메뉴 SHI ▸ Shipyard Blocks ▸ Bake Bottom Profiles (ShipyardBlockImport.BakeBottomProfiles)
/// </summary>
public class BlockBottomProfiles : ScriptableObject
{
    [System.Serializable]
    public class Entry
    {
        public int ShapeId;
        public int Nx, Nz;
        public float[] H;   // i + Nx * k
    }

    public List<Entry> Entries = new();
    Dictionary<int, Entry> map;

    public Entry Of(int shapeId)
    {
        if (map == null || map.Count != Entries.Count)
        {
            map = new Dictionary<int, Entry>();
            foreach (var e in Entries) map[e.ShapeId] = e;
        }
        return map.TryGetValue(shapeId, out var r) ? r : null;
    }

    /// <summary>
    /// 블록 로컬 (x, z)에서 밑면 높이 비율 (0 ~ 1), 메시가 없거나 표가 없으면 −1.
    /// x ∈ [−B/2, B/2], z ∈ [−L/2, L/2]
    /// </summary>
    public float Sample(int shapeId, float x, float z, float B, float L)
    {
        var e = Of(shapeId);
        if (e == null) return -1f;
        float u = x / B + 0.5f, v = z / L + 0.5f;
        if (u < 0f || u >= 1f || v < 0f || v >= 1f) return -1f;
        int i = Mathf.Clamp((int)(u * e.Nx), 0, e.Nx - 1), k = Mathf.Clamp((int)(v * e.Nz), 0, e.Nz - 1);
        return e.H[i + e.Nx * k];
    }
}
