using UnityEngine;

/// <summary>
/// 야적장 골리앗 크레인 (2026-12-15 팀 답: 800 t급 그대로, 실제로 블록을 들어 트랜스포터에 싣고 내림).
/// 트랜스포터는 칸 밑으로 들어가지 않고 칸 앞 통로에 선다. 골리앗이 칸 ↔ 짐칸 사이를 들어 옮긴다 (ShipyardSim.GoliathLoop).
///   Gantry  크레인 본체(모델): 양옆 레일을 따라 z로 움직임 (훅 z = 본체 z − GantryOffsetZ)
///   Trolley 거더 위 트롤리: x로 움직임. Rope · Hook · Spreader는 트롤리 밑에 매달림
/// 장면에는 편집기 메뉴(SHI/Shipyard Fleet/Place In Shipyard Site)가 만들어 둔다
/// </summary>
public class YardGoliath : MonoBehaviour
{
    public string YardCode;
    public Transform Gantry, Trolley, Rope, Hook;
    public float GantryOffsetZ;          // 본체 위치 z − 훅 z
    public float TrolleyY;               // 트롤리 밑면 높이 (로프 위쪽 끝)
    public float XMin, XMax, ZMin, ZMax; // 훅이 갈 수 있는 범위
    public float CapacityT = 800f;       // 허용 하중 t (팀 답: 800 t급)
    public float RiggingT = 8f;          // 인양 장구 t (팀 답: 와이어 3 t + 스프레더 빔 5 t)

    [System.NonSerialized] public SiteBlock Load;
    [System.NonSerialized] public string State = "대기";
    [System.NonSerialized] public int Lifts;

    public const float HookGap = 0.8f;   // 훅(스프레더) 밑면 ~ 블록 윗면

    public float X => Hook.position.x;
    public float Z => Hook.position.z;
    public float HookY => Hook.position.y;

    public void Set(float x, float z, float hookY)
    {
        x = Mathf.Clamp(x, XMin, XMax);
        z = Mathf.Clamp(z, ZMin, ZMax);
        var g = Gantry.position;
        Gantry.position = new Vector3(g.x, g.y, z + GantryOffsetZ);
        Trolley.position = new Vector3(x, Trolley.position.y, z);
        Hook.position = new Vector3(x, hookY, z);
        float len = Mathf.Max(0.1f, TrolleyY - hookY);
        Rope.position = new Vector3(x, hookY + len / 2f, z);
        Rope.localScale = new Vector3(0.25f, len, 0.25f);
        if (Load != null) Load.T.position = new Vector3(x, hookY - HookGap - Load.Height, z);
    }
}
