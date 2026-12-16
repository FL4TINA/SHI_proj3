using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 블록 밑 받침 (2026-12-14 팀 요청: 핀 지그 · 반목 · 서포트/스크류 잭).
///
///   반목 (keel block)      콘크리트 받침 + 나무 덧판. 적치장에서 블록 밑면이 낮은(평평한) 곳을 받친다. 윗면 = 블록 바닥 KeelTop
///   스크류 잭 (screw jack)  높이 조절 받침. 곡블록처럼 밑면이 휘어 반목이 안 닿는 곳을 밑면 높이까지 올려 받친다
///   서포트 (shore)          세운 선수·선미 블록이 넘어지지 않게 양옆에서 비스듬히 버티는 지주
///   핀 지그 (pin jig)       조립 공장의 곡블록 조립 칸: 핀이 격자로 서 있고, 핀마다 높이를 블록 밑면(외판 곡면)에 맞춘다
///
/// 적치장 받침은 블록이 칸에 놓일 때 블록마다 한 덩어리 메시로 만들고(그리기 호출 1번), 블록이 실려 나가면 지운다.
/// 받침 높이는 BlockBottomProfiles(편집기에서 미리 계산한 밑면 지도)에서 읽는다.
/// TODO(팀 확정): 받침 간격 · 반목 크기 · 잭 최대 높이 · 서포트 각도는 가정
/// </summary>
public static class SiteSupports
{
    public const float KeelTop = 1.0f;        // 반목 윗면 = 적치장 블록 바닥 높이 m
    const float KeelBase = 0.7f;               // 반목 콘크리트 높이 (그 위는 나무 덧판)
    const float RowStep = 3.0f;                // 받침 간격 (길이 방향) m
    const float Margin = 0.7f;                 // 블록 가장자리에서 받침까지
    const float LaneHalf = 3.4f;               // 트랜스포터가 밑으로 들어가는 자리 (차 가운데 ± 3.4 m): 넓은 블록은 여기를 비움
    const float JackMax = 5.5f;                // 잭이 닿을 수 있는 가장 높은 밑면 m
    const float KeelGap = 0.3f;                // 밑면이 바닥에서 이만큼 안이면 반목, 더 높으면 잭

    // 받침 무게 t (2026-12-15 팀 답: 반목 55 kg · 잭 95 kg · 지그 325 kg).
    // 지그 (팀 답): 곡블록 · 대형 메가 블록을 받치는 H빔 · 두꺼운 강관 고정식 · 조절식 지그 (핀 지그 등).
    //   곡블록은 밑면이 뜬 자리를, 큰 블록(바닥 LargeAreaMin 300 m² 이상)은 모든 받침 자리를 지그로. 세운 블록 서포트도 지그 무게로 셈
    //   평블록(작은 · 중간)은 예전처럼 반목 + 잭. TODO(팀 확정): 지그 높이 한계 · 간격
    public const float KeelT = 0.055f, JackT = 0.095f, JigT = 0.325f;
    /// <summary>
    /// 받침 산식 이름 (2026-12-16 Round2 4번: 팀과 합의 전이라 실행 기록에 남김). 폭 방향 줄 = clamp(round(W / 3.5) + 1, 2, 6),
    /// 길이 방향 = floor((L − 2 × 0.7) / 3) + 1, 가장자리 0.7 m, 폭 9 m 이상이면 가운데 ± 3.4 m(차 들어가는 자리) 비움, 곡면 높이로 반목 · 잭 · 지그 판정
    /// </summary>
    public const string RuleName = "unity_v1 grid W/3.5 x L/3.0 edge0.7 lane3.4";
    const float JigMax = 6f;   // 지그가 받칠 수 있는 가장 높은 밑면 m

    /// <summary>받침 종류: 0 반목 · 1 잭 · 2 지그 · −1 없음 (밑면이 너무 높음)</summary>
    static int Kind(SiteBlockInfo info, float lift, float bottom)
    {
        bool large = info.LengthM * info.WidthM >= BlockCatalog.LargeAreaMin;
        if (large || (info.Curved && lift > KeelGap)) return bottom <= JigMax ? 2 : -1;
        if (lift <= KeelGap) return 0;
        return bottom <= JackMax ? 1 : -1;
    }

    /// <summary>지그: H빔 기둥(밑판 · 기둥 · 윗판, 회색 강재), 윗면 = top</summary>
    public static void JigStand(BoxMesh mb, Vector3 at, float top)
    {
        mb.Box(at + Vector3.up * 0.06f, new Vector3(1.2f, 0.12f, 1.2f), Quaternion.identity, MSteel);
        float h = Mathf.Max(0.05f, top - 0.24f);
        mb.Box(at + Vector3.up * (0.12f + h / 2f), new Vector3(0.12f, h, 0.5f), Quaternion.identity, MSteel);              // 웨브
        foreach (float sx in new[] { -0.25f, 0.25f })
            mb.Box(at + new Vector3(sx, 0.12f + h / 2f, 0f), new Vector3(0.06f, h, 0.5f), Quaternion.identity, MSteel);   // 플랜지
        mb.Box(at + Vector3.up * (top - 0.06f), new Vector3(0.8f, 0.12f, 0.8f), Quaternion.identity, MYellow);
    }

    // 재질 번호 (ShipyardSiteBuilder.SiteRig.SupportMats 순서)
    public const int MConcrete = 0, MTimber = 1, MYellow = 2, MSteel = 3;

    /// <summary>
    /// 적치장 칸의 블록 받침을 만든다. 블록은 이미 칸 자리(pos, yaw)에 있다고 보고, 바닥 높이 KeelTop 기준으로 놓는다.
    /// 반환: 받침 오브젝트 (이름 Supports_블록번호). 받침 수는 out으로
    /// </summary>
    /// <summary>적치장에 놓일 때 깔 받침 수 (BuildYard와 같은 규칙, 메시는 안 만듦)</summary>
    public static void CountYard(SiteBlockInfo info, BlockBottomProfiles prof, out int keels, out int jacks, out int shores)
    {
        keels = jacks = shores = 0;
        float W = info.WidthM, L = info.LengthM, H = info.HeightM;
        bool standing = BlockCatalog.ShapeOf(info.ShapeId).Standing;
        int nx = standing ? 1 : Mathf.Clamp(Mathf.RoundToInt(W / 3.5f) + 1, 2, 6);
        int nz = Mathf.Max(2, Mathf.FloorToInt((L - 2f * Margin) / RowStep) + 1);
        float hx = W / 2f - Margin, hz = L / 2f - Margin;
        for (int i = 0; i < nx; i++)
        {
            float x = Mathf.Lerp(-hx, hx, nx == 1 ? 0.5f : i / (float)(nx - 1));
            if (W >= 9f && Mathf.Abs(x) < LaneHalf) continue;
            for (int k = 0; k < nz; k++)
            {
                float z = Mathf.Lerp(-hz, hz, nz == 1 ? 0.5f : k / (float)(nz - 1));
                float v = standing || prof == null || prof.Of(info.ShapeId) == null ? 0f : prof.Sample(info.ShapeId, x, z, W, L);
                if (v < 0f) continue;
                float bottom = KeelTop + v * H;
                switch (Kind(info, v * H, bottom)) { case 0: keels++; break; case 1: jacks++; break; case 2: shores++; break; }
            }
        }
        if (standing) shores = 6;
    }

    /// <summary>받침 무게 t (반목 · 잭 · 지그 수 × 무게)</summary>
    public static float WeightT(int keels, int jacks, int shores) => keels * KeelT + jacks * JackT + shores * JigT;

    /// <summary>받침 무게 상한 t (모두 지그라고 보고, 세운 블록 서포트 6개 더함). 블록을 뽑을 때 하중 상한 검사에 씀</summary>
    public static float UpperWeightT(float L, float B)
    {
        float worst = 0f;
        foreach (var (w, l) in new[] { (B, L), (L, B) })
        {
            int nx = Mathf.Clamp(Mathf.RoundToInt(w / 3.5f) + 1, 2, 6);
            int nz = Mathf.Max(2, Mathf.FloorToInt((l - 2f * Margin) / RowStep) + 1);
            worst = Mathf.Max(worst, nx * nz * JigT);
        }
        return worst + 6 * JigT;
    }

    public static GameObject BuildYard(Transform parent, SiteBlockInfo info, Vector3 pos, float yaw, BlockBottomProfiles prof, Material[] mats,
        out int keels, out int jacks, out int shores)
    {
        keels = jacks = shores = 0;
        var mb = new BoxMesh(4);
        float W = info.WidthM, L = info.LengthM, H = info.HeightM;
        bool standing = BlockCatalog.ShapeOf(info.ShapeId).Standing;

        // 받침 자리: 폭 방향 몇 줄 × 길이 방향 RowStep 간격
        int nx = standing ? 1 : Mathf.Clamp(Mathf.RoundToInt(W / 3.5f) + 1, 2, 6);   // 세운 블록은 밑 모서리 한 줄
        int nz = Mathf.Max(2, Mathf.FloorToInt((L - 2f * Margin) / RowStep) + 1);
        float hx = W / 2f - Margin, hz = L / 2f - Margin;
        for (int i = 0; i < nx; i++)
        {
            float x = Mathf.Lerp(-hx, hx, nx == 1 ? 0.5f : i / (float)(nx - 1));
            if (W >= 9f && Mathf.Abs(x) < LaneHalf) continue;
            for (int k = 0; k < nz; k++)
            {
                float z = Mathf.Lerp(-hz, hz, nz == 1 ? 0.5f : k / (float)(nz - 1));
                // 밑면 높이: 세운 블록·표 없는 모양은 평평한 바닥으로 본다
                float v = standing || prof == null || prof.Of(info.ShapeId) == null ? 0f : prof.Sample(info.ShapeId, x, z, W, L);
                if (v < 0f) continue;   // 이 자리 위에는 블록이 없음
                float bottom = KeelTop + v * H;
                var at = new Vector3(x, 0f, z);
                switch (Kind(info, v * H, bottom))
                {
                    case 0: Keel(mb, at, bottom); keels++; break;
                    case 1: Jack(mb, at, bottom); jacks++; break;
                    case 2: JigStand(mb, at, bottom); shores++; break;
                }
            }
        }
        if (standing)
        {
            // 세운 블록: 양옆에서 비스듬히 버티는 서포트 3개씩 (블록 높이의 절반쯤을 받침)
            foreach (float s in new[] { -1f, 1f })
                foreach (float z in new[] { -L / 3f, 0f, L / 3f })
                {
                    var foot = new Vector3(s * (W / 2f + Mathf.Max(2.5f, H * 0.3f)), 0.25f, z);
                    var head = new Vector3(s * (W / 2f + 0.1f), KeelTop + H * 0.5f, z);
                    Strut(mb, foot, head, 0.28f, MYellow);
                    mb.Box(new Vector3(foot.x, 0.1f, z), new Vector3(1f, 0.2f, 1f), Quaternion.identity, MConcrete);
                    mb.Box(head, new Vector3(0.5f, 0.5f, 0.5f), Quaternion.identity, MSteel);
                    shores++;
                }
        }

        var go = new GameObject("Supports_" + info.Id);
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(new Vector3(pos.x, 0f, pos.z), Quaternion.Euler(0f, yaw, 0f));
        go.AddComponent<MeshFilter>().sharedMesh = mb.ToMesh("Supports_" + info.Id);
        go.AddComponent<MeshRenderer>().sharedMaterials = mats;
        return go;
    }

    /// <summary>반목: 콘크리트 받침 + 나무 덧판, 윗면 = top</summary>
    public static void Keel(BoxMesh mb, Vector3 at, float top)
    {
        float baseH = Mathf.Min(KeelBase, top - 0.15f);
        mb.Box(at + Vector3.up * baseH / 2f, new Vector3(1.0f, baseH, 1.2f), Quaternion.identity, MConcrete);
        mb.Box(at + Vector3.up * (baseH + top) / 2f, new Vector3(0.9f, top - baseH, 1.3f), Quaternion.identity, MTimber);
    }

    /// <summary>스크류 잭: 바닥판 + 노란 몸통 + 나사 기둥 + 윗판, 윗면 = top</summary>
    public static void Jack(BoxMesh mb, Vector3 at, float top)
    {
        mb.Box(at + Vector3.up * 0.04f, new Vector3(0.8f, 0.08f, 0.8f), Quaternion.identity, MSteel);
        float body = Mathf.Min(1.0f, (top - 0.08f) * 0.6f);
        mb.Box(at + Vector3.up * (0.08f + body / 2f), new Vector3(0.42f, body, 0.42f), Quaternion.identity, MYellow);
        float s0 = 0.08f + body, s1 = top - 0.08f;
        if (s1 > s0) mb.Box(at + Vector3.up * (s0 + s1) / 2f, new Vector3(0.16f, s1 - s0, 0.16f), Quaternion.identity, MSteel);
        mb.Box(at + Vector3.up * (top - 0.04f), new Vector3(0.55f, 0.08f, 0.55f), Quaternion.identity, MSteel);
    }

    static void Strut(BoxMesh mb, Vector3 a, Vector3 b, float t, int mat)
    {
        var d = b - a;
        mb.Box((a + b) / 2f, new Vector3(t, t, d.magnitude), Quaternion.LookRotation(d), mat);
    }

    /// <summary>상자 여러 개를 재질별 서브메시로 모아 메시 하나로 (런타임에도 만들 수 있게 꼭짓점을 직접 쓴다)</summary>
    public class BoxMesh
    {
        readonly List<Vector3> v = new(), n = new();
        readonly List<int>[] tris;
        public BoxMesh(int subMeshes)
        {
            tris = new List<int>[subMeshes];
            for (int i = 0; i < subMeshes; i++) tris[i] = new List<int>();
        }

        static readonly Vector3[] Faces = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };

        public void Box(Vector3 center, Vector3 size, Quaternion rot, int sub)
        {
            var h = size / 2f;
            foreach (var f in Faces)
            {
                // 면 f의 네 꼭짓점: (u, r) 평면에서 바깥에서 보아 반시계 → 삼각형은 거꾸로 묶어 시계 방향 (Unity 앞면)
                Vector3 u = Mathf.Abs(f.y) > 0.5f ? Vector3.forward : Vector3.up;
                Vector3 r = Vector3.Cross(u, f);
                int b0 = v.Count;
                foreach (var (su, sr) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
                {
                    var p = f + u * su + r * sr;
                    v.Add(center + rot * Vector3.Scale(p, h));
                    n.Add(rot * f);
                }
                tris[sub].AddRange(new[] { b0, b0 + 2, b0 + 1, b0, b0 + 3, b0 + 2 });
            }
        }

        public Mesh ToMesh(string name)
        {
            var m = new Mesh { name = name };
            if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v);
            m.SetNormals(n);
            m.subMeshCount = tris.Length;
            for (int i = 0; i < tris.Length; i++) m.SetTriangles(tris[i], i);
            m.RecalculateBounds();
            return m;
        }
    }
}

/// <summary>
/// 핀 지그 한 대 (곡블록 조립 칸). 핀(Rods)이 칸 로컬 격자(Local)에 서 있고, 조립 중인 블록 밑면 높이를 따라 오르내린다.
/// 블록이 없거나 블록이 없는 자리의 핀은 내려가 있음 (BaseTop + 0.1). 평블록이 오면 모든 핀이 같은 높이 = 평평한 정반처럼 받침
/// </summary>
[System.Serializable]
public class PinJig
{
    public int Cell;              // SiteRoutes.Assembly 번호
    public Transform[] Rods;      // 단위 상자, y 배율 = 핀 길이
    public Vector3[] Local;       // 칸 로컬 (블록 방향 기준) 핀 자리
    public float BaseTop;         // 핀 몸통(하우징) 윗면 m
    [System.NonSerialized] float[] cur;

    public const float PinSpeed = 0.05f;   // 핀이 오르내리는 속도 m/s (시뮬레이션 시간)

    /// <summary>block = 이 칸에서 조립 중인 블록 (없으면 null). dt = 시뮬레이션 시간</summary>
    public void Step(SiteBlock block, BlockBottomProfiles prof, float dt, bool snap = false)
    {
        if (Rods == null) return;
        if (cur == null || cur.Length != Rods.Length)
        {
            cur = new float[Rods.Length];
            for (int i = 0; i < cur.Length; i++) cur[i] = BaseTop + 0.1f;
        }
        SiteBlockInfo info = block != null && block.Go != null ? block.Go.GetComponent<SiteBlockInfo>() : null;
        for (int i = 0; i < Rods.Length; i++)
        {
            var rod = Rods[i];
            if (rod == null) continue;
            float target = BaseTop + 0.1f;
            if (info != null)
            {
                var lp = block.T.InverseTransformPoint(new Vector3(rod.position.x, block.T.position.y, rod.position.z));
                float W = info.WidthM, L = info.LengthM;
                if (Mathf.Abs(lp.x) < W / 2f && Mathf.Abs(lp.z) < L / 2f)
                {
                    float v = prof != null && prof.Of(info.ShapeId) != null ? prof.Sample(info.ShapeId, lp.x, lp.z, W, L) : 0f;
                    if (v >= 0f) target = Mathf.Min(block.T.position.y + v * info.HeightM * block.T.localScale.y, 6f);
                }
            }
            cur[i] = snap ? target : Mathf.MoveTowards(cur[i], target, PinSpeed * dt);
            float len = Mathf.Max(0.05f, cur[i] - BaseTop + 0.3f);   // 하우징 안으로 0.3 m 묻힘
            var p = rod.position;
            rod.position = new Vector3(p.x, BaseTop - 0.3f + len / 2f, p.z);
            var s = rod.localScale;
            rod.localScale = new Vector3(s.x, len, s.z);
        }
    }
}
