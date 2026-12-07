using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 임포트한 랙 모델을 실제로 재서 RackSpec과 비교한다 (P9 완료 기준: "Unity에서 칸 치수가 cm 단위로 정확히 일치").
/// 숫자를 눈으로 맞추는 대신, 메시 경계에서 유효 공간을 계산한다:
///   유효 폭  = 기둥 안쪽 면 사이 (Post_*)
///   면 깊이  = 앞 턱(Lip_k_A / _B) 안쪽 면 ~ 칸막이(Divider) 면 (양면 선반)
///   단 높이  = Deck_k 윗면 ~ Deck_(k+1) 밑면 (맨 위는 Deck_Top)
///   턱       = 옆 턱(Lip_k_L / _R) 안쪽 면이 유효 폭을 침범하지 않는지
///   소켓     = Socket_A_Lk / Socket_B_Lk 위치가 RackSpec.LevelOriginCm(k, 면)과 같은지
/// 모든 값은 랙 pivot 기준(로컬)이라 랙을 어디에 놓아도 같다. 랙은 회전 없이 스케일 1이어야 한다.
/// </summary>
public static class RackChecker
{
    public const float ToleranceCm = 0.1f;

    public readonly struct Line
    {
        public readonly string Label;
        public readonly float ExpectedCm, MeasuredCm;
        public Line(string label, float expected, float measured) { Label = label; ExpectedCm = expected; MeasuredCm = measured; }
        public float ErrorCm => Mathf.Abs(MeasuredCm - ExpectedCm);
        public bool Ok => ErrorCm <= ToleranceCm;
    }

    public static List<Line> Check(Transform rack, RackSpec spec)
    {
        var lines = new List<Line>();
        var parts = new Dictionary<string, Bounds>();
        var sockets = new Dictionary<string, Vector3>();
        foreach (Transform t in rack.GetComponentsInChildren<Transform>(true))
        {
            if (t == rack) continue;
            var mf = t.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) parts[t.name] = LocalBounds(rack, t, mf.sharedMesh.bounds);
            else if (t.name.StartsWith("Socket_")) sockets[t.name] = rack.InverseTransformPoint(t.position);
        }

        // 유효 폭: 기둥 안쪽 면 중 가장 안쪽 (기둥 하나라도 안으로 들어오면 그만큼 좁아짐)
        float halfW = float.MaxValue;
        foreach (var kv in parts)
            if (kv.Key.StartsWith("Post_")) halfW = Mathf.Min(halfW, kv.Value.center.x > 0 ? kv.Value.min.x : -kv.Value.max.x);
        lines.Add(new Line("유효 폭", spec.InnerWidthCm, Cm(2f * halfW)));

        // 면 깊이: 칸막이 면 ~ 앞 턱 안쪽 면 (단마다 재서 가장 좁은 값)
        if (parts.TryGetValue("Divider", out Bounds div))
        {
            float depthA = float.MaxValue, depthB = float.MaxValue;
            foreach (var kv in parts)
            {
                if (kv.Key.StartsWith("Lip_") && kv.Key.EndsWith("_A")) depthA = Mathf.Min(depthA, div.min.z - kv.Value.max.z);
                if (kv.Key.StartsWith("Lip_") && kv.Key.EndsWith("_B")) depthB = Mathf.Min(depthB, kv.Value.min.z - div.max.z);
            }
            lines.Add(new Line("A면 깊이", spec.InnerDepthCm, Cm(depthA)));
            lines.Add(new Line("B면 깊이", spec.InnerDepthCm, Cm(depthB)));
        }
        else lines.Add(new Line("Divider 없음", 0f, float.NaN));

        // 옆 턱이 유효 폭 밖에 있는지
        float lipIntrude = 0f;
        foreach (var kv in parts)
        {
            if (!kv.Key.StartsWith("Lip_") || !(kv.Key.EndsWith("_L") || kv.Key.EndsWith("_R"))) continue;
            Bounds b = kv.Value;
            lipIntrude = Mathf.Max(lipIntrude, halfW - (b.center.x > 0 ? b.min.x : -b.max.x));
        }
        lines.Add(new Line("턱 침범", 0f, Cm(lipIntrude)));

        for (int k = 1; k <= spec.Levels; k++)
        {
            if (!parts.TryGetValue($"Deck_{k}", out Bounds floor)) { lines.Add(new Line($"{k}단 선반판 없음", 0f, float.NaN)); continue; }
            string ceilName = k < spec.Levels ? $"Deck_{k + 1}" : "Deck_Top";
            if (!parts.TryGetValue(ceilName, out Bounds ceil)) { lines.Add(new Line($"{ceilName} 없음", 0f, float.NaN)); continue; }

            lines.Add(new Line($"{k}단 바닥 높이", spec.FloorTopCm(k), Cm(floor.max.y)));
            lines.Add(new Line($"{k}단 유효 높이", spec.LevelHeightCm(k), Cm(ceil.min.y - floor.max.y)));

            for (int face = 0; face < RackSpec.Faces; face++)
            {
                string name = $"Socket_{(face == 0 ? "A" : "B")}_L{k}";
                if (sockets.TryGetValue(name, out Vector3 sp))
                    lines.Add(new Line($"{k}단 {(face == 0 ? "A" : "B")}면 소켓 오차", 0f, Vector3.Distance(Units.MToCm(sp), spec.LevelOriginCm(k, face))));
                else lines.Add(new Line($"{name} 없음", 0f, float.NaN));
            }
        }

        // 바깥 치수: 모든 메시를 합친 경계
        Bounds all = default; bool first = true;
        foreach (var b in parts.Values) { if (first) { all = b; first = false; } else all.Encapsulate(b); }
        Vector3 outer = spec.OuterCm;
        lines.Add(new Line("바깥 폭", outer.x, Cm(all.size.x)));
        lines.Add(new Line("바깥 깊이", outer.z, Cm(all.size.z)));
        lines.Add(new Line("전체 높이", outer.y, Cm(all.max.y)));
        lines.Add(new Line("바닥(최저점)", 0f, Cm(all.min.y)));
        return lines;
    }

    static float Cm(float m) => Units.MToCm(m);

    /// <summary>자식 메시의 경계 8개 꼭짓점을 랙 로컬 좌표로 옮겨 다시 감싼 상자</summary>
    static Bounds LocalBounds(Transform rack, Transform child, Bounds meshBounds)
    {
        Vector3 c = meshBounds.center, e = meshBounds.extents;
        var b = new Bounds(rack.InverseTransformPoint(child.TransformPoint(c)), Vector3.zero);
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
            b.Encapsulate(rack.InverseTransformPoint(child.TransformPoint(corner)));
        }
        return b;
    }
}
