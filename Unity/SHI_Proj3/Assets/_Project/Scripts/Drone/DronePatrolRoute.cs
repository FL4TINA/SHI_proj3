using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>점검 대상 종류: 위에서 내려다보는 적치물 / 옆에서 보는 벽면</summary>
public enum InspectKind { Top, Facade }

/// <summary>점검 대상 하나 (이름 + 월드 외곽 상자)</summary>
public struct InspectTarget
{
    public string Name;
    public Bounds Bounds;
    public InspectTarget(string name, Bounds bounds) { Name = name; Bounds = bounds; }
}

/// <summary>순찰 경유점: 도착하면 Hold초 머물며 짐벌을 GimbalPitch(아래 −90)로, FaceYaw가 있으면 기수를 그 방향으로</summary>
public struct DroneWaypoint
{
    public Vector3 Pos;
    public InspectKind Kind;
    public float GimbalPitch;
    public float? FaceYaw;
    public float Hold;
    public string Label;
}

/// <summary>
/// 순찰 경로 만들기 (순수 C#, 2026-12-14).
///  - 적치물(Top): 상자 위 PatrolAltitude(또는 윗면 + 8 m 중 높은 쪽)에서 짐벌 수직 아래
///  - 벽면(Facade, 높이 8 m 이상이고 두께가 높이의 1/4 미만): 스테이션 쪽 면 앞 10 m, 벽 중간 높이에서 짐벌 수평으로 벽을 봄
///  - 순서: 적치물을 z 방향 줄(6 m 안이면 같은 줄)로 묶고 줄마다 x 방향을 번갈아(지그재그) 돈다.
///    스테이션에 가까운 줄·끝에서 시작. 벽면은 적치물 다음에
/// </summary>
public static class DronePatrolRoute
{
    public const float RowTolerance = 6f;
    public const float TopClearance = 8f;
    public const float FacadeStandoff = 10f;
    public const float DefaultHold = 1f;

    public static InspectKind Classify(Bounds b)
        => b.size.y >= 8f && Mathf.Min(b.size.x, b.size.z) < 0.25f * b.size.y ? InspectKind.Facade : InspectKind.Top;

    public static List<DroneWaypoint> Build(Vector3 home, IList<InspectTarget> targets, float patrolAltitude, float hold = DefaultHold)
    {
        var route = new List<DroneWaypoint>();
        var tops = targets.Where(t => Classify(t.Bounds) == InspectKind.Top).ToList();
        var walls = targets.Where(t => Classify(t.Bounds) == InspectKind.Facade).ToList();

        // 줄 묶기 (z 순)
        var rows = new List<List<InspectTarget>>();
        foreach (var t in tops.OrderBy(t => t.Bounds.center.z))
        {
            if (rows.Count == 0 || t.Bounds.center.z - rows[^1][0].Bounds.center.z > RowTolerance) rows.Add(new List<InspectTarget>());
            rows[^1].Add(t);
        }
        if (rows.Count > 0)
        {
            // 스테이션에 가까운 줄부터
            float dFirst = Mathf.Abs(rows[0][0].Bounds.center.z - home.z), dLast = Mathf.Abs(rows[^1][0].Bounds.center.z - home.z);
            if (dLast < dFirst) rows.Reverse();
            // 첫 줄은 스테이션에 가까운 끝에서 시작, 다음 줄부터 번갈아
            var first = rows[0];
            bool ascending = Mathf.Abs(first.Min(t => t.Bounds.center.x) - home.x) <= Mathf.Abs(first.Max(t => t.Bounds.center.x) - home.x);
            foreach (var row in rows)
            {
                var ordered = ascending ? row.OrderBy(t => t.Bounds.center.x) : row.OrderByDescending(t => t.Bounds.center.x);
                foreach (var t in ordered)
                {
                    var c = t.Bounds.center;
                    route.Add(new DroneWaypoint
                    {
                        Pos = new Vector3(c.x, Mathf.Max(patrolAltitude, t.Bounds.max.y + TopClearance), c.z),
                        Kind = InspectKind.Top, GimbalPitch = -90f, FaceYaw = null, Hold = hold, Label = t.Name,
                    });
                }
                ascending = !ascending;
            }
        }

        foreach (var w in walls.OrderBy(w => (w.Bounds.center - home).sqrMagnitude))
        {
            var b = w.Bounds;
            bool thinX = b.size.x < b.size.z;
            Vector3 axis = thinX ? Vector3.right : Vector3.forward;
            float side = Mathf.Sign(Vector3.Dot(home - b.center, axis));
            if (side == 0f) side = 1f;
            Vector3 n = axis * side;
            float half = thinX ? b.extents.x : b.extents.z;
            var pos = b.center + n * (half + FacadeStandoff);
            pos.y = Mathf.Max(3f, b.min.y + b.size.y * 0.5f);
            route.Add(new DroneWaypoint
            {
                Pos = pos, Kind = InspectKind.Facade, GimbalPitch = 0f,
                FaceYaw = Quaternion.LookRotation(-n).eulerAngles.y, Hold = hold * 2f, Label = w.Name,
            });
        }
        return route;
    }

    /// <summary>경로 총 길이 (m): 스테이션 위 순항 고도 → 경유점 → 다시 스테이션 위</summary>
    public static float Length(Vector3 home, float cruiseAltitude, IList<DroneWaypoint> route)
    {
        var p = new Vector3(home.x, cruiseAltitude, home.z);
        float len = cruiseAltitude - home.y;
        var start = p;
        foreach (var w in route) { len += Vector3.Distance(p, w.Pos); p = w.Pos; }
        len += Vector3.Distance(p, start) + (cruiseAltitude - home.y);
        return len;
    }
}
