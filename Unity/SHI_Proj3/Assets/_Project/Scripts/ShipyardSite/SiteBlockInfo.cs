using UnityEngine;

/// <summary>
/// 블록 오브젝트에 붙는 표: 번호·높이·놓인 적치장 칸 + 크기 카탈로그 값 (BlockCatalog, 2026-12-13).
/// 구운 장면의 블록을 시뮬레이션이 다시 알아보는 데 쓰고, 영상 데이터 정답(크기 코드·모양·실제 치수)으로도 쓴다
/// </summary>
public class SiteBlockInfo : MonoBehaviour
{
    public string Id;
    public float Height;
    public int Slot = -1;   // 적치장 칸 번호 (SiteRoutes.YardSlots), 칸에 없으면 −1

    [Header("크기 카탈로그 (BlockCatalog)")]
    public string SizeCode;     // 예: B16x12
    public int ShapeId;         // 1 ~ 14 = Blender 모델 번호
    public string ShapeName;
    public bool Curved;
    public float LengthM, WidthM, HeightM, WeightT;   // 길이(긴 변, 블록 로컬 z) · 폭(로컬 x) · 높이 · 중량
}
