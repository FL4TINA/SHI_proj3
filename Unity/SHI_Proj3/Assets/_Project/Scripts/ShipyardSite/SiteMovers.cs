using UnityEngine;

/// <summary>
/// 움직이는 블록 하나 (2026-12-14부터 팀 RB 블록 30종 Art/ShipyardBlocks/ModelsRB + 옛 블록 14종 Models/Blk_* = 모양).
/// 크기는 팀 크기 카탈로그(BlockCatalog, 16종)에서 뽑아 모델을 늘인다 (Create 참고).
/// 오브젝트 구조: 블록 이름(B-001)에 SiteBlockInfo → Size → FBX 모델 (길이 방향이 트랜스포터 진행 방향 = 로컬 z).
/// 색: 도장 재질 슬롯(BK_Paint_*)은 조립 때 강재(철판) 색으로 시작해, 도장이 끝나면 Blender 모델의 원래 색이 된다 (MaterialPropertyBlock).
/// 용접·마킹 재질은 처음부터 원래 색
/// </summary>
public class SiteBlock
{
    public string Id;
    public GameObject Go;
    public Transform T => Go.transform;
    public float Height;          // 높이 m (받침 바닥 → 맨 위)
    public float WeightT;         // 블록 중량 t
    public float SupportT;        // 받침(반목 · 잭 · 지그) 무게 t (2026-12-15 팀 답)
    public float CarryT => WeightT + SupportT;   // 트랜스포터 허용 하중과 비교하는 무게
    public float BornTime;        // 조립 시작 시각 (시뮬레이션 초)
    public float YardTime;        // 적치장에 놓인 시각
    public string State = "";     // 화면 표시용: 조립 중, 도장 중, 적치 ...
    public float Due = float.PositiveInfinity;   // 계획의 반출 시각 (시뮬레이션 초). 계획 없으면 무한대
    public string PlanSlot;                      // 계획이 정한 적치장 칸 이름 (없으면 null)
    public float WaitSince;                      // 반출대에 놓인 / 도장이 끝난 시각 (대기 시간 계산용)
    public float TempSince = -1f;                // 임시 야적장에 놓인 시각 (벌점, 2026-12-16). 없으면 −1
    public float CarryM;                         // 짐으로 실려 달린 거리 m (블록당 운반 거리)
    public float PaintHours;                     // 생산 일정의 도장 시간 (0이면 크기 등급 규칙)
    public string AllowedYards;                  // 생산 일정의 들어갈 수 있는 야적장 "W|E1|E2|T" (비면 통로 폭으로만 판단)
    public string Phase;                         // 생산 일정 시기 normal · peak
    (Renderer r, int slot, Color from)[] paintSlots;
    MaterialPropertyBlock mpb;

    public static readonly Color Steel = new(0.33f, 0.35f, 0.37f);   // 도장 전 강재 색: 흑피(밀스케일) 철판의 어두운 회청색

    /// <summary>
    /// 블록 하나 만들기: 모델(FBX 프리팹)을 크기 카탈로그 값(pick)에 맞춰 늘인다. 편집 모드(굽기)에서는 프리팹 연결을 유지한다.
    /// 구조: 블록(B-001, SiteBlockInfo) → Size (크기 맞춤 배율, 회전 없음) → 모델 (길이 방향이 로컬 z가 되게 90° + 눕히기).
    /// 길이(긴 변) L → 로컬 z (트랜스포터 진행 방향), 폭 B → 로컬 x, 높이 → y. 바닥 가운데가 블록 원점
    /// </summary>
    /// <summary>
    /// 눕힌 자세 (크기를 맞출 때의 기준 자세): 옛 블록 선수(111)·선미(112)는 모델 길이 축 x를 중심으로 90° 눕힌다.
    /// RB 블록은 이미 눕힌 자세라 그대로. 실제 놓는 자세는 크기를 맞춘 뒤 Shape.StandDeg로 세운다 (선수·선미는 세움, 2026-12-14)
    /// </summary>
    public static Quaternion Lie(int shapeId) => shapeId switch
    {
        111 => Quaternion.Euler(-90f, 0f, 0f),
        112 => Quaternion.Euler(90f, 0f, 0f),
        _ => Quaternion.identity,
    };

    public static SiteBlock Create(Transform parent, string id, GameObject model, BlockCatalog.Pick pick)
    {
        var go = new GameObject(id);
        go.transform.SetParent(parent, false);
        var stand = new GameObject("Stand").transform;   // 세우는 회전 (선수·선미만, 나머지는 회전 없음) + 바닥 가운데 맞춤
        stand.SetParent(go.transform, false);
        var size = new GameObject("Size").transform;
        size.SetParent(stand, false);
#if UNITY_EDITOR
        var m = Application.isPlaying ? Object.Instantiate(model, size)
            : (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(model, size);
#else
        var m = Object.Instantiate(model, size);
#endif
        m.name = model.name;
        m.SetActive(true);   // 직육면체 틀(ShipyardSim.BoxModel)은 꺼 둔 채로 복제됨
        m.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 90f, 0f) * Lie(pick.Shape.Id));   // 모델 길이 x → 90° 돌려 z로

        // 눕힌 자세의 원래 크기 (블록 로컬 축 기준) → 배율: 폭 B → x, 높이 h → y, 길이 L → z
        var nat = LocalBounds(go.transform);
        size.localScale = new Vector3(pick.Type.B / nat.size.x, pick.Height / nat.size.y, pick.Type.L / nat.size.z);
        // 세우기: 길이 축(z)을 중심으로 → 바닥 L × h, 높이 B
        stand.localRotation = Quaternion.Euler(0f, 0f, pick.Shape.StandDeg);
        var fit = LocalBounds(go.transform);
        stand.localPosition = new Vector3(-fit.center.x, -fit.min.y, -fit.center.z);   // 바닥 가운데를 원점으로

        var info = go.AddComponent<SiteBlockInfo>();
        info.Id = id;
        info.Height = fit.size.y;
        info.SizeCode = pick.Type.Code;
        info.ShapeId = pick.Shape.Id;
        info.ShapeName = pick.Shape.Name + (pick.Shape.Standing ? " (세움)" : "");
        info.Curved = pick.Shape.Curved;
        info.LengthM = pick.Type.L;
        info.WidthM = pick.Shape.Standing ? fit.size.x : pick.Type.B;
        info.HeightM = fit.size.y;
        info.WeightT = pick.WeightT;
        return From(info);
    }

    /// <summary>블록 로컬 좌표로 본 렌더러 전체 상자 (블록 회전·배율과 무관하게 정확: 메시 꼭짓점 8개씩 변환)</summary>
    static Bounds LocalBounds(Transform root)
    {
        var toLocal = root.worldToLocalMatrix;
        bool first = true;
        var b = new Bounds();
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;
            var mb = mf.sharedMesh.bounds;
            var m = toLocal * mf.transform.localToWorldMatrix;
            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3((i & 1) == 0 ? mb.min.x : mb.max.x, (i & 2) == 0 ? mb.min.y : mb.max.y, (i & 4) == 0 ? mb.min.z : mb.max.z);
                var w = m.MultiplyPoint3x4(c);
                if (first) { b = new Bounds(w, Vector3.zero); first = false; } else b.Encapsulate(w);
            }
        }
        return b;
    }

    /// <summary>장면에 있는 블록 오브젝트(구운 것 포함)를 감싼다</summary>
    public static SiteBlock From(SiteBlockInfo info)
    {
        var b = new SiteBlock { Id = info.Id, Go = info.gameObject, Height = info.Height, WeightT = info.WeightT, mpb = new MaterialPropertyBlock() };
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
    public float CapacityT;      // 허용 하중 t (v1.2: 150 · 300 · 400 t급). 0이면 BlockCatalog.MaxCarryT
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
