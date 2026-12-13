using UnityEngine;

/// <summary>
/// 움직이는 블록 하나 (2026-12-13부터 Blender 실사 블록만: Art/ShipyardBlocks/Models의 FBX 14종, 실제 크기).
/// 오브젝트 구조: 블록 이름(B-001)에 SiteBlockInfo, 그 밑에 FBX 모델 (길이 방향이 트랜스포터 진행 방향 = 로컬 z가 되도록 90° 돌림).
/// 색: 도장 재질 슬롯(BK_Paint_*)은 조립 때 강재(철판) 색으로 시작해, 도장이 끝나면 Blender 모델의 원래 색이 된다 (MaterialPropertyBlock).
/// 용접·마킹 재질은 처음부터 원래 색
/// </summary>
public class SiteBlock
{
    public string Id;
    public GameObject Go;
    public Transform T => Go.transform;
    public float Height;          // 높이 m (받침 바닥 → 맨 위)
    public float BornTime;        // 조립 시작 시각 (시뮬레이션 초)
    public float YardTime;        // 적치장에 놓인 시각
    public string State = "";     // 화면 표시용: 조립 중, 도장 중, 적치 ...
    public float Due = float.PositiveInfinity;   // 계획의 반출 시각 (시뮬레이션 초). 계획 없으면 무한대
    public string PlanSlot;                      // 계획이 정한 적치장 칸 이름 (없으면 null)
    public float WaitSince;                      // 반출대에 놓인 / 도장이 끝난 시각 (대기 시간 계산용)
    (Renderer r, int slot, Color from)[] paintSlots;
    MaterialPropertyBlock mpb;

    public static readonly Color Steel = new(0.33f, 0.35f, 0.37f);   // 도장 전 강재 색: 흑피(밀스케일) 철판의 어두운 회청색

    /// <summary>모델(FBX 프리팹) 하나로 블록을 만든다. 편집 모드(굽기)에서는 프리팹 연결을 유지한다</summary>
    public static SiteBlock Create(Transform parent, string id, GameObject model)
    {
        var go = new GameObject(id);
        go.transform.SetParent(parent, false);
#if UNITY_EDITOR
        var m = Application.isPlaying ? Object.Instantiate(model, go.transform)
            : (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(model, go.transform);
#else
        var m = Object.Instantiate(model, go.transform);
#endif
        m.name = model.name;
        m.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 90f, 0f));
        float top = 0f;
        foreach (var r in m.GetComponentsInChildren<Renderer>()) top = Mathf.Max(top, r.bounds.max.y);
        var info = go.AddComponent<SiteBlockInfo>();
        info.Id = id;
        info.Height = top - go.transform.position.y;
        return From(info);
    }

    /// <summary>장면에 있는 블록 오브젝트(구운 것 포함)를 감싼다</summary>
    public static SiteBlock From(SiteBlockInfo info)
    {
        var b = new SiteBlock { Id = info.Id, Go = info.gameObject, Height = info.Height, mpb = new MaterialPropertyBlock() };
        var list = new System.Collections.Generic.List<(Renderer, int, Color)>();
        foreach (var r in info.GetComponentsInChildren<Renderer>())
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] != null && mats[i].name.Contains("Paint"))
                    list.Add((r, i, mats[i].HasProperty("_BaseColor") ? mats[i].GetColor("_BaseColor") : mats[i].color));
        }
        b.paintSlots = list.ToArray();
        return b;
    }

    /// <summary>도장 진행 0 ~ 1: 도장 재질 슬롯이 강재 색(0)에서 모델의 원래 도장색(1)으로</summary>
    public void SetPaint(float t)
    {
        foreach (var (r, slot, from) in paintSlots)
        {
            r.GetPropertyBlock(mpb, slot);
            mpb.SetColor("_BaseColor", Color.Lerp(Steel, from, t));
            r.SetPropertyBlock(mpb, slot);
        }
    }

    /// <summary>조립 진행 0 ~ 1: 높이가 납작한 판에서 제 높이로 자란다</summary>
    public void SetGrowth(float t)
    {
        T.localScale = new Vector3(1f, Mathf.Lerp(0.12f, 1f, t), 1f);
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

/// <summary>
/// 지게차 한 대 (2026-12-13, 삼성중공업 장비 모델 shi_forklift_*). 블록보다 가벼운 강재·부재를 공장 쪽에서 나른다 (SiteForkliftRunner).
/// Root 앞(+z) 방향이 포크 쪽. 모델은 Root 밑 자식 (모델 길이 x → z로 90° 돌림)
/// </summary>
[System.Serializable]
public class SiteForklift
{
    public string Name;
    public Transform Root;
    public float Reach;   // 차 원점 → 포크 위 짐 가운데 (앞 +z) m
    public float ForkY;   // 포크 윗면 높이 m
    [System.NonSerialized] public string State = "대기";
    [System.NonSerialized] public Transform Load;
    [System.NonSerialized] public float LoadH;

    public float Yaw
    {
        get => Root.eulerAngles.y;
        set => Root.rotation = Quaternion.Euler(0f, value, 0f);
    }
}
