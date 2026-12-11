using UnityEngine;

/// <summary>블록 오브젝트에 붙는 표: 번호·높이·놓인 적치장 칸. 구운 장면의 블록을 시뮬레이션이 다시 알아보는 데 쓴다</summary>
public class SiteBlockInfo : MonoBehaviour
{
    public string Id;
    public float Height;
    public int Slot = -1;   // 적치장 칸 번호 (SiteRoutes.YardSlots), 칸에 없으면 −1
}
