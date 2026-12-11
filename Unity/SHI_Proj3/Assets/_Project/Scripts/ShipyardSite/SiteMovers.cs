using UnityEngine;

/// <summary>움직이는 블록 하나. 모양은 YardBlockShape (데이터 생성기와 같은 생성기), 색은 MaterialPropertyBlock으로 바꾼다 (프라이머 → 도장색)</summary>
public class SiteBlock
{
    public string Id;
    public GameObject Go;
    public Transform T => Go.transform;
    public float Height;          // 배율을 반영한 높이 m
    public float BornTime;        // 조립 시작 시각 (시뮬레이션 초)
    public float YardTime;        // 적치장에 놓인 시각
    public string State = "";     // 화면 표시용: 조립 중, 도장 중, 적치 ...
    public float Due = float.PositiveInfinity;   // 계획의 반출 시각 (시뮬레이션 초). 계획 없으면 무한대
    public string PlanSlot;                      // 계획이 정한 적치장 칸 이름 (없으면 null)
    public float WaitSince;                      // 반출대에 놓인 / 도장이 끝난 시각 (대기 시간 계산용)
    Renderer rend;
    MaterialPropertyBlock mpb;

    public static readonly Color Primer = new(0.62f, 0.32f, 0.22f), Painted = new(0.42f, 0.58f, 0.68f);   // 도장색: 회청색 (적치장 바닥과 구별되게)

    public static SiteBlock Create(Transform parent, string id, System.Random rng, Material mat)
    {
        string type = rng.NextDouble() < 0.35 ? "curved" : "flat";
        string outline = rng.Pick(new[] { "rect", "rect", "chamfered", "l_shape", "arc" });
        var shape = YardBlockShape.Make(type, outline, rng, (float)rng.NextDouble());
        var go = new GameObject(id);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = YardMeshes.Block(shape.Layers, shape.LayerHeights);
        go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        go.transform.localScale = Vector3.one * SiteRoutes.BlockScale;
        var info = go.AddComponent<SiteBlockInfo>();
        info.Id = id;
        info.Height = shape.Height * SiteRoutes.BlockScale;
        return From(info);
    }

    /// <summary>장면에 있는 블록 오브젝트(구운 것 포함)를 감싼다. 색은 머티리얼 기본색에서 시작</summary>
    public static SiteBlock From(SiteBlockInfo info)
    {
        var b = new SiteBlock { Id = info.Id, Go = info.gameObject, Height = info.Height };
        b.rend = info.GetComponent<MeshRenderer>();
        b.mpb = new MaterialPropertyBlock();
        return b;
    }

    public void SetColor(Color c)
    {
        mpb.SetColor("_BaseColor", c);
        rend.SetPropertyBlock(mpb);
    }

    /// <summary>조립 진행 0 ~ 1: 높이가 납작한 판에서 제 높이로 자란다</summary>
    public void SetGrowth(float t)
    {
        float s = SiteRoutes.BlockScale;
        T.localScale = new Vector3(s, s * Mathf.Lerp(0.12f, 1f, t), s);
    }
}

/// <summary>
/// 천장 크레인 한 대: 다리(Bridge)가 레일 따라 x로, 트롤리가 다리 위에서 z로, 훅이 위아래로 움직인다.
/// 훅에 걸린 블록은 블록 윗면이 훅 밑에 오도록 따라간다
/// </summary>
[System.Serializable]
public class BridgeCrane
{
    public Transform Bridge, Trolley, Rope, Hook;
    public float TrolleyY;              // 트롤리 밑면 높이 (로프 위쪽 끝)
    public float XMin, XMax, ZMin, ZMax;
    [System.NonSerialized] public SiteBlock Load;
    [System.NonSerialized] public string State = "대기";

    public float X => Bridge.position.x;
    public float Z => Trolley.position.z;
    public float HookY => Hook.position.y;

    public void Set(float x, float z, float hookY)
    {
        x = Mathf.Clamp(x, XMin, XMax);
        z = Mathf.Clamp(z, ZMin, ZMax);
        Bridge.position = new Vector3(x, Bridge.position.y, Bridge.position.z);
        Trolley.position = new Vector3(x, Trolley.position.y, z);
        Hook.position = new Vector3(x, hookY, z);
        float len = Mathf.Max(0.1f, TrolleyY - hookY);
        Rope.position = new Vector3(x, hookY + len / 2, z);
        Rope.localScale = new Vector3(0.15f, len, 0.15f);
        if (Load != null)
        {
            Load.T.position = new Vector3(x, hookY - 0.6f - Load.Height, z);
        }
    }
}

/// <summary>블록 운반차 (SPMT 같은 다축 차). 제자리에서 돌 수 있고 뒤로도 간다. Deck은 짐칸 (위아래로 0.6 m 움직임)</summary>
[System.Serializable]
public class SiteTransporter
{
    public string Name;
    public Transform Root, Deck;
    public string Home;          // 대기 자리 (그래프 노드)
    // 아래는 실행 중 상태 (저장 안 함). ShipyardSim.Start에서 Reset
    [System.NonSerialized] public string Node;   // 지금 서 있는(마지막으로 지난) 그래프 노드
    [System.NonSerialized] public bool Busy;
    [System.NonSerialized] public SiteBlock Load;
    [System.NonSerialized] public string State = "대기";
    [System.NonSerialized] public float Lift;    // 짐칸 올림 0 ~ (DeckHigh − DeckLow)

    public void Reset()
    {
        Node = Home; Busy = false; Load = null; State = "대기";
        SetLift(0f);
    }

    public float Yaw
    {
        get => Root.eulerAngles.y;
        set => Root.rotation = Quaternion.Euler(0f, value, 0f);
    }

    public float DeckTop => SiteRoutes.DeckLow + Lift;

    public void SetLift(float lift)
    {
        Lift = lift;
        Deck.localPosition = new Vector3(0f, lift, 0f);
    }
}
