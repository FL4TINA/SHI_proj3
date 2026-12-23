using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 정사영상 촬영 경로 (순수 C#, 2026-12-14). 사진측량 드론처럼 구역을 격자(잔디깎기) 경로로 날며 수직 아래 사진을 찍는다.
///
///  사진 한 장이 덮는 땅 (짐벌 −90°, 카메라 위쪽 = 비행 방향):
///    진행 방향 길이 L = 2 h tan(세로 화각 / 2),  옆 폭 W = 2 h tan(가로 화각 / 2)
///  앞뒤 겹침 f → 사진 간격 = L (1 − f),  옆 겹침 s → 줄 간격 = W (1 − s)
///  줄은 구역의 긴 변 방향. 줄 수는 짧은 변을 다 덮을 만큼, 줄 묶음은 구역 가운데에 맞춤.
///  줄 양 끝에 LeadIn m를 더 날아 방향을 바로잡은 뒤 구역 안에서 찍는다.
///  줄마다 방향을 번갈아 (→ ← →) 왕복한다.
/// </summary>
public class SurveyPlan
{
    public struct Line
    {
        public Vector3 Start, End;           // 촬영 고도, 리드인 포함
        public Vector3 FirstPhoto, Dir;      // 첫 사진 자리, 진행 방향 (단위 벡터)
        public int Photos;
        public Vector3 Photo(int i) => FirstPhoto + Dir * (i * Spacing);
        public float Spacing;
    }

    public const float LeadIn = 12f;

    public Rect Area;            // x = x, y = z (m)
    public float GroundY, Altitude;   // Altitude = 땅 위 높이, 비행 고도(월드 y) = GroundY + Altitude
    public float FootprintAlong, FootprintAcross, PhotoSpacing, LineSpacing;
    public float FrontOverlap, SideOverlap;
    public bool AlongX;
    public readonly List<Line> Lines = new();

    public float FlightY => GroundY + Altitude;

    public int PhotoCount { get { int n = 0; foreach (var l in Lines) n += l.Photos; return n; } }

    /// <summary>줄 위 + 줄 사이 거리 (m)</summary>
    public float Length
    {
        get
        {
            float d = 0f;
            for (int i = 0; i < Lines.Count; i++)
            {
                d += Vector3.Distance(Lines[i].Start, Lines[i].End);
                if (i > 0) d += Vector3.Distance(Lines[i - 1].End, Lines[i].Start);
            }
            return d;
        }
    }

    /// <summary>지상 표본 거리 (cm/px): 사진 한 픽셀이 땅에서 몇 cm인가</summary>
    public float GsdCm(int imageWidthPx) => FootprintAcross / imageWidthPx * 100f;

    /// <param name="vfov">카메라 세로 화각 (도)</param>
    /// <param name="aspect">사진 가로 / 세로</param>
    public static SurveyPlan Build(Rect area, float groundY, float altitude, float vfov, float aspect, float frontOverlap, float sideOverlap)
    {
        var p = new SurveyPlan
        {
            Area = area, GroundY = groundY, Altitude = altitude,
            FrontOverlap = Mathf.Clamp(frontOverlap, 0f, 0.95f), SideOverlap = Mathf.Clamp(sideOverlap, 0f, 0.95f),
        };
        float tv = Mathf.Tan(vfov * 0.5f * Mathf.Deg2Rad);
        p.FootprintAlong = 2f * altitude * tv;
        p.FootprintAcross = 2f * altitude * tv * aspect;
        p.PhotoSpacing = p.FootprintAlong * (1f - p.FrontOverlap);
        p.LineSpacing = p.FootprintAcross * (1f - p.SideOverlap);

        p.AlongX = area.width >= area.height;
        float longLen = p.AlongX ? area.width : area.height;
        float shortLen = p.AlongX ? area.height : area.width;
        int lines = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(0f, shortLen - p.FootprintAcross) / p.LineSpacing) + 1);
        float span = (lines - 1) * p.LineSpacing;
        float shortMid = p.AlongX ? area.center.y : area.center.x;
        int photos = Mathf.Max(2, Mathf.CeilToInt(longLen / p.PhotoSpacing) + 1);
        float photoSpan = (photos - 1) * p.PhotoSpacing;   // longLen 이상: 양 끝 사진이 구역 끝에 걸침
        float longMid = p.AlongX ? area.center.x : area.center.y;
        float y = p.FlightY;

        for (int i = 0; i < lines; i++)
        {
            float c = shortMid - span / 2f + i * p.LineSpacing;
            bool forward = i % 2 == 0;
            float a0 = longMid - photoSpan / 2f, a1 = longMid + photoSpan / 2f;
            if (!forward) (a0, a1) = (a1, a0);
            float sign = forward ? 1f : -1f;
            Vector3 P(float along) => p.AlongX ? new Vector3(along, y, c) : new Vector3(c, y, along);
            var dir = p.AlongX ? new Vector3(sign, 0f, 0f) : new Vector3(0f, 0f, sign);
            p.Lines.Add(new Line
            {
                Start = P(a0 - sign * LeadIn), End = P(a1 + sign * 2f),
                FirstPhoto = P(a0), Dir = dir, Photos = photos, Spacing = p.PhotoSpacing,
            });
        }
        return p;
    }

    /// <summary>자동 비행 경유점: 줄마다 시작 → 끝. 기수 = 진행 방향, 짐벌 수직 아래</summary>
    public List<DroneWaypoint> Waypoints()
    {
        var list = new List<DroneWaypoint>();
        for (int i = 0; i < Lines.Count; i++)
        {
            var l = Lines[i];
            float yaw = Quaternion.LookRotation(l.Dir).eulerAngles.y;
            string label = $"촬영 줄 {i + 1}/{Lines.Count}";
            list.Add(new DroneWaypoint { Pos = l.Start, Kind = InspectKind.Top, GimbalPitch = -90f, FaceYaw = yaw, Hold = 1f, Label = label });
            list.Add(new DroneWaypoint { Pos = l.End, Kind = InspectKind.Top, GimbalPitch = -90f, Label = label });
        }
        return list;
    }
}
