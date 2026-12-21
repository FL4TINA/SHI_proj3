using UnityEngine;

/// <summary>
/// 블록 오브젝트에 붙는 표: 번호·높이·놓인 적치장 칸 + 크기 카탈로그 값 (BlockCatalog, 2026-12-13).
/// 구운 장면의 블록을 시뮬레이션이 다시 알아보는 데 쓰고, 영상 데이터 정답(크기 코드·모양·실제 치수)으로도 쓴다
/// </summary>
public class SiteBlockInfo : MonoBehaviour, IInspectable
{
    // ---- 드론 점검 (2026-12-14): 라이다 스캔 로그에 보일 이름·설명 ----
    public string InspectName => Id;
    public string InspectDetail
    {
        get
        {
            string slot = NearestYardSlot();
            return (slot != null ? slot + " · " : "") + $"{LengthM:0.0}×{WidthM:0.0}×{HeightM:F1} m · {WeightT:F0} t";
        }
    }

    /// <summary>지금 놓인 적치장 칸 이름 (Slot은 굽기 때만 적히므로 위치로 찾는다). 칸 위가 아니면 null</summary>
    public string NearestYardSlot()
    {
        var p = transform.position;
        foreach (var s in SiteRoutes.YardSlots)
            if (Mathf.Abs(s.Pos.x - p.x) < 2f && Mathf.Abs(s.Pos.z - p.z) < 2f) return s.Name;
        return null;
    }

    /// <summary>
    /// 드론이 찾고(태그) 라이다가 맞힐 수 있게(콜라이더) 한다. 콜라이더는 트리거라 1인칭·트랜스포터에는 영향 없음.
    /// 블록 바닥 가운데가 원점이고 크기는 카탈로그 치수 (폭 = 로컬 x, 높이, 길이 = 로컬 z)
    /// </summary>
    public void EnsureInspectable(string tagName)
    {
        if (!CompareTag(tagName)) gameObject.tag = tagName;
        if (GetComponent<BoxCollider>() != null || HeightM <= 0f) return;
        var c = gameObject.AddComponent<BoxCollider>();
        c.isTrigger = true;
        c.center = new Vector3(0f, HeightM / 2f, 0f);
        c.size = new Vector3(WidthM, HeightM, LengthM);
    }

    public string Id;
    public float Height;
    public int Slot = -1;   // 적치장 칸 번호 (SiteRoutes.YardSlots), 칸에 없으면 −1

    [Header("크기 카탈로그 (BlockCatalog)")]
    public string SizeCode;     // 바닥 크기 표기 (예: 16.8x15.6, 명세 v3에서 크기 코드 없음). 그랜드 블록은 GRAND
    public int ShapeId;         // 1 ~ 14 = Blender 모델 번호
    public string ShapeName;
    public bool Curved;
    public float LengthM, WidthM, HeightM, WeightT;   // 길이(긴 변, 블록 로컬 z) · 폭(로컬 x) · 높이 · 중량
}
