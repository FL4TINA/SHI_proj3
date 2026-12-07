using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 임포트한 랙 모델을 실제로 재서 RackSpec과 비교한다 (P9 완료 기준: "Unity에서 칸 치수가 cm 단위로 정확히 일치").
/// 숫자를 눈으로 맞추는 대신, 메시 경계에서 유효 공간을 계산한다:
///   유효 폭  = 기둥 안쪽 면 사이 (Post_*),   유효 깊이 = 같은 방식 z
///   단 높이  = Deck_k 윗면 ~ Deck_(k+1) 밑면 (맨 위는 Deck_Top)
///   턱       = Lip_* 안쪽 면이 유효 공간을 침범하지 않는지
///   소켓     = Socket_Lk 위치가 RackSpec.LevelOriginCm(k)과 같은지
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

        // 유효 폭·깊이: 기둥 안쪽 면 중 가장 안쪽 (기둥 하나라도 안으로 들어오면 그만큼 좁아짐)
        float halfW = float.MaxValue, halfD = float.MaxValue;
        foreach (var kv in parts)
        {
            if (!kv.Key.StartsWith("Post_")) continue;
            Bounds b = kv.Value;
            halfW = Mathf.Min(halfW, b.center.x > 0 ? b.min.x : -b.max.x);
            halfD = Mathf.Min(halfD, b.center.z > 0 ? b.min.z : -b.max.z);
        }
        lines.Add(new Line("유효 폭", spec.InnerWidthCm, Cm(2f * halfW)));
        lines.Add(new Line("유효 깊이", spec.InnerDepthCm, Cm(2f * halfD)));

        // 턱이 유효 공간 밖에 있는지: 안쪽 면이 기둥 안쪽 면보다 안으로 들어오면 그 차이만큼 좁아진 것
        float lipIntrude = 0f;
        foreach (var kv in parts)
        {
            if (!kv.Key.StartsWith("Lip_")) continue;
            Bounds b = kv.Value;
            bool alongX = b.size.x > b.size.z;   // 앞·뒤 턱은 x로 길다
            float inner = alongX ? (b.center.z > 0 ? b.min.z : -b.max.z) : (b.center.x > 0 ? b.min.x : -b.max.x);
            float limit = alongX ? halfD : halfW;
            lipIntrude = Mathf.Max(lipIntrude, limit - inner);
        }
        lines.Add(new Line("턱 침범", 0f, Cm(lipIntrude)));

        for (int k = 1; k <= spec.Levels; k++)
        {
            if (!parts.TryGetValue($"Deck_{k}", out Bounds floor)) { lines.Add(new Line($"{k}단 선반판 없음", 0f, float.NaN)); continue; }
            string ceilName = k < spec.Levels ? $"Deck_{k + 1}" : "Deck_Top";
            if (!parts.TryGetValue(ceilName, out Bounds ceil)) { lines.Add(new Line($"{ceilName} 없음", 0f, float.NaN)); continue; }

            lines.Add(new Line($"{k}단 바닥 높이", spec.FloorTopCm(k), Cm(floor.max.y)));
            lines.Add(new Line($"{k}단 유효 높이", spec.LevelHeightCm, Cm(ceil.min.y - floor.max.y)));

            if (sockets.TryGetValue($"Socket_L{k}", out Vector3 s))
            {
                Vector3 expect = spec.LevelOriginCm(k);
                lines.Add(new Line($"{k}단 소켓 오차", 0f, Vector3.Distance(Units.MToCm(s), expect)));
            }
            else lines.Add(new Line($"Socket_L{k} 없음", 0f, float.NaN));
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
