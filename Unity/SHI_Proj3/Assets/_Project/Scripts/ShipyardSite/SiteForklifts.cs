using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 지게차 길과 자리 (단위 m, 바닥 x, z). 블록 생산 공장 쪽만 다니고 트랜스포터 길(대조립 동쪽·도로)과 겹치지 않는다.
///  F1 (대형 42톤급): 강재 야적 → 서문 → 절단 베이. F1은 x −206 ~ −128, F2는 x −114 ~ −50만 다녀서 서로 부딪히지 않는다
///  F2 (25톤급): 절단 베이 부재 → 소조립 패널 라인, 소조립 패널 → 대조립 베이
/// 통로는 공장 가운데 흐름선 z 62 (생산 공장 서문·동문 높이). 포크로 짐을 집을 때는 통로에서 남/북으로 들어갔다가 후진으로 나온다
/// </summary>
public static class SiteForkRoutes
{
    public const float AisleZ = 62f;

    // F1: shi_forklift_42 (포크 끝 6.85 m, 포크 윗면 0.76 m)
    public static readonly Vector2 SteelHome = new(-174f, AisleZ);
    public const float SteelReach = 5.6f, SteelForkY = 0.8f;
    public static readonly float[] SteelPileX = { -174f, -190f, -206f };   // 강판 더미 열 (ShipyardSiteBuilder.SteelStock)
    public const float SteelPickZ = 57.5f;                                  // 남쪽 더미(z 49, 북쪽 끝 50.5) 앞에 선 지게차 원점
    public static readonly float[] CutDropX = { -140f, -128f };             // 절단 정반(z 38) 북쪽 바닥
    public const float CutDropZ = 52f;

    // F2: shi_forklift_25 (포크 끝 6.54 m, 포크 윗면 0.43 m)
    public static readonly Vector2 PartsHome = new(-100f, AisleZ);
    public const float PartsReach = 5.1f, PartsForkY = 0.45f;
    public static readonly Vector2 PartsPick = new(-114f, 46.5f);   // 절단 베이 동쪽 잘린 부재(z 38) 앞
    public static readonly Vector2 SubDrop = new(-98f, 47f);        // 소조립 패널 라인 첫 칸(x −98) 북쪽
    public static readonly Vector2 SubPick = new(-70f, 47f);        // 소조립 패널 라인 끝 칸(x −70): 다 붙인 패널
    public static readonly Vector2 AsmDrop = new(-50f, 77f);        // 대조립 베이 서쪽, 조립 2 칸 옆 (북쪽으로 들어감)
}

/// <summary>
/// 지게차 2대의 일 (ShipyardSim이 코루틴으로 돌린다. 시간은 시뮬레이션 dt). 짐은 상자로 나타내고, 내린 자리에 3개까지 쌓였다가 쓰이면 치운다.
/// 순수 운반 연출이라 블록 생산 속도·지표에는 영향이 없다
/// </summary>
public class SiteForkliftRunner
{
    readonly List<SiteForklift> forks;
    readonly System.Func<float> dt;
    readonly Transform loadRoot;
    readonly Material plateMat, primerMat;
    readonly Dictionary<string, List<Transform>> piles = new();

    public int SteelDelivered, PartsDelivered, PanelsDelivered;

    const float EmptySpeed = 3f, LoadedSpeed = 2f, TurnSpeed = 40f, HandleTime = 12f, LiftH = 0.3f;
    static readonly Color Plate = new(0.3f, 0.28f, 0.27f), Primer = new(0.62f, 0.32f, 0.22f);
    static readonly Vector3 SteelSize = new(6f, 0.5f, 2.4f), PartsSize = new(3f, 0.8f, 2.4f), PanelSize = new(4f, 0.6f, 4f);

    public SiteForkliftRunner(List<SiteForklift> forks, System.Func<float> dt)
    {
        this.forks = forks ?? new List<SiteForklift>();
        this.dt = dt;
        loadRoot = new GameObject("ForkliftLoads").transform;
        plateMat = Mat(Plate); primerMat = Mat(Primer);
    }

    public IEnumerable<IEnumerator> Routines()
    {
        foreach (var f in forks)
        {
            if (f.Root == null) continue;
            f.State = "대기"; f.Load = null;
            if (f.Name == "F1") yield return SteelLoop(f);
            else yield return PartsLoop(f);
        }
    }

    IEnumerator SteelLoop(SiteForklift f)
    {
        for (int k = 0; ; k++)
        {
            float px = SiteForkRoutes.SteelPileX[k % SiteForkRoutes.SteelPileX.Length];
            float dx = SiteForkRoutes.CutDropX[k % SiteForkRoutes.CutDropX.Length];
            f.State = "강재 더미로";
            yield return Go(f, px, SiteForkRoutes.AisleZ, false);
            yield return Go(f, px, SiteForkRoutes.SteelPickZ, false);
            f.State = "강판 싣는 중";
            yield return Pick(f, SteelSize, plateMat, "SteelBundle");
            yield return Go(f, px, SiteForkRoutes.AisleZ, true);
            f.State = "강판 → 절단 베이";
            yield return Go(f, dx, SiteForkRoutes.AisleZ, false);
            yield return Go(f, dx, SiteForkRoutes.CutDropZ, false);
            f.State = "강판 내리는 중";
            yield return Drop(f, $"cut{dx}");
            SteelDelivered++;
            f.State = "빈 차로 후진";
            yield return Go(f, dx, SiteForkRoutes.AisleZ, true);
        }
    }

    IEnumerator PartsLoop(SiteForklift f)
    {
        while (true)
        {
            f.State = "부재 가지러 (절단 베이)";
            yield return Fetch(f, SiteForkRoutes.PartsPick, PartsSize, primerMat, "Parts");
            f.State = "부재 → 소조립";
            yield return Deliver(f, SiteForkRoutes.SubDrop, "sub");
            PartsDelivered++;
            f.State = "패널 가지러 (소조립)";
            yield return Fetch(f, SiteForkRoutes.SubPick, PanelSize, plateMat, "Panel");
            f.State = "패널 → 대조립";
            yield return Deliver(f, SiteForkRoutes.AsmDrop, "asm");
            PanelsDelivered++;
        }
    }

    IEnumerator Fetch(SiteForklift f, Vector2 at, Vector3 size, Material mat, string name)
    {
        yield return Go(f, at.x, SiteForkRoutes.AisleZ, false);
        yield return Go(f, at.x, at.y, false);
        string s = f.State;
        f.State = s + " · 싣는 중";
        yield return Pick(f, size, mat, name);
        f.State = s + " · 싣고 후진";
        yield return Go(f, at.x, SiteForkRoutes.AisleZ, true);
        f.State = s;
    }

    IEnumerator Deliver(SiteForklift f, Vector2 at, string pile)
    {
        yield return Go(f, at.x, SiteForkRoutes.AisleZ, false);
        yield return Go(f, at.x, at.y, false);
        string s = f.State;
        f.State = s + " · 내리는 중";
        yield return Drop(f, pile);
        f.State = "빈 차로 후진";
        yield return Go(f, at.x, SiteForkRoutes.AisleZ, true);
    }

    /// <summary>(x, z)로 간다. reverse면 뒤로 (포크가 반대쪽을 본 채). 먼저 제자리에서 돌고 곧게 간다</summary>
    IEnumerator Go(SiteForklift f, float x, float z, bool reverse)
    {
        var target = new Vector3(x, 0f, z);
        Vector3 d = target - f.Root.position;
        d.y = 0f;
        if (d.magnitude < 0.01f) yield break;
        float want = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg + (reverse ? 180f : 0f);
        while (Mathf.Abs(Mathf.DeltaAngle(f.Yaw, want)) > 0.3f)
        {
            f.Yaw = Mathf.MoveTowardsAngle(f.Yaw, want, TurnSpeed * dt());
            yield return null;
        }
        while (true)
        {
            Vector3 rest = target - f.Root.position;
            rest.y = 0f;
            float dist = rest.magnitude;
            if (dist < 0.001f) break;
            float speed = f.Load != null ? LoadedSpeed : EmptySpeed;
            f.Root.position += rest / dist * Mathf.Min(dist, speed * dt());
            yield return null;
        }
    }

    IEnumerator Pick(SiteForklift f, Vector3 size, Material mat, string name)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.Destroy(go.GetComponent<Collider>());
        go.name = name;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        go.transform.SetParent(f.Root, false);
        go.transform.localScale = size;
        f.Load = go.transform;
        f.LoadH = size.y;
        yield return Lift(f, 0f, LiftH);
    }

    IEnumerator Drop(SiteForklift f, string pileKey)
    {
        yield return Lift(f, LiftH, 0f);
        if (!piles.TryGetValue(pileKey, out var pile)) piles[pileKey] = pile = new List<Transform>();
        if (pile.Count >= 3)   // 다 쓰였다고 보고 치움
        {
            foreach (var p in pile) if (p != null) Object.Destroy(p.gameObject);
            pile.Clear();
        }
        float y = 0f;
        foreach (var p in pile) y += p.localScale.y;
        var load = f.Load;
        load.SetParent(loadRoot, true);
        var pos = load.position;
        load.position = new Vector3(pos.x, y + f.LoadH / 2f, pos.z);
        pile.Add(load);
        f.Load = null;
    }

    /// <summary>포크를 올리고/내리며 HandleTime 동안 머문다 (짐 위치만 움직임)</summary>
    IEnumerator Lift(SiteForklift f, float from, float to)
    {
        for (float t = 0f; t < HandleTime; t += dt())
        {
            float h = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t / HandleTime));
            f.Load.localPosition = new Vector3(0f, f.ForkY + h + f.LoadH / 2f, f.Reach);
            yield return null;
        }
        f.Load.localPosition = new Vector3(0f, f.ForkY + to + f.LoadH / 2f, f.Reach);
    }

    static Material Mat(Color c)
    {
        var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "ForkLoad", color = c, hideFlags = HideFlags.DontSave };
        m.SetColor("_BaseColor", c);
        m.SetFloat("_Smoothness", 0.15f);
        return m;
    }
}
