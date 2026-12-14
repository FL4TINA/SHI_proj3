using System.Collections.Generic;
using UnityEngine;

/// <summary>자동 순찰 상태: 스테이션에서 대기 → 수직 이륙 → 경유점 순찰 → 스테이션 위로 복귀 → 착륙</summary>
public enum DroneState { Idle, Takeoff, Patrol, Return, Land }

/// <summary>
/// 자동 순찰 상태 머신 (순수 C#, MonoBehaviour 없음 → 시험하기 쉬움). 매 물리 틱 Tick(현재 위치)을 부르면
/// 원하는 속도·기수·짐벌 각을 돌려준다. 실제로 움직이는 건 DroneInspectorController (Rigidbody).
///  Takeoff: 패드 위에서 수직으로 순항 고도까지 (ClimbSpeed)
///  Patrol:  경유점마다 직선 비행, 도착(0.6 m 안)하면 Hold초 머묾. 다 돌면 Return
///  Return:  순항 고도보다 낮으면 먼저 올라가고, 스테이션 위로 수평 이동
///  Land:    패드 위로 내려옴. 가까울수록 느리게 (마지막 0.3 m/s), 0.03 m 안이면 착륙 → Idle
/// </summary>
public class DroneAutopilot
{
    public struct Command
    {
        public Vector3 Velocity;
        public float? Yaw;            // 기수 목표 (월드 각, null이면 그대로)
        public float GimbalPitch;     // −90 = 수직 아래
        public float? GimbalYawWorld; // 짐벌이 볼 월드 방위 (null이면 기수 방향)
        public bool Landed;
    }

    public DroneState State { get; private set; } = DroneState.Idle;
    public IReadOnlyList<DroneWaypoint> Route => route;
    public int Index { get; private set; }
    public Vector3 Home { get; private set; }
    public float CruiseAltitude { get; private set; }
    public string Target => State == DroneState.Patrol && Index < route.Count ? route[Index].Label : null;

    public float CruiseSpeed = DroneSpec.CruiseSpeed;
    public float ClimbSpeed = DroneSpec.ClimbSpeed;
    public const float Arrive = 0.6f, LandArrive = 0.4f, Touchdown = 0.03f;

    List<DroneWaypoint> route = new();
    float holdLeft;
    bool holding;

    /// <summary>home = 착륙 패드 윗면 (드론 원점 = 스키드 바닥)</summary>
    public void Begin(List<DroneWaypoint> waypoints, Vector3 home, float cruiseAltitude)
    {
        route = waypoints ?? new List<DroneWaypoint>();
        Home = home;
        CruiseAltitude = Mathf.Max(cruiseAltitude, home.y + 3f);
        Index = 0;
        holding = false;
        State = DroneState.Takeoff;
    }

    /// <summary>순찰을 그만두고 집으로 (날씨 악화, H 키). 이미 착륙 중이면 그대로</summary>
    public void ReturnHome()
    {
        if (State == DroneState.Takeoff || State == DroneState.Patrol) State = DroneState.Return;
    }

    /// <summary>수동 조종으로 넘어갈 때</summary>
    public void Stop() => State = DroneState.Idle;

    public Command Tick(Vector3 pos, float dt)
    {
        var cmd = new Command { GimbalPitch = -90f };
        switch (State)
        {
            case DroneState.Takeoff:
            {
                var t = new Vector3(Home.x, CruiseAltitude, Home.z);
                cmd.Velocity = Toward(pos, t, ClimbSpeed, ClimbSpeed);
                cmd.GimbalPitch = -30f;
                if (Mathf.Abs(pos.y - CruiseAltitude) < 0.3f)
                    State = route.Count > 0 ? DroneState.Patrol : DroneState.Return;
                break;
            }
            case DroneState.Patrol:
            {
                if (Index >= route.Count) { State = DroneState.Return; break; }
                var w = route[Index];
                var d = w.Pos - pos;
                cmd.GimbalPitch = w.GimbalPitch;
                if (!holding && d.magnitude < Arrive) { holding = true; holdLeft = w.Hold; }
                if (holding)
                {
                    cmd.Velocity = Toward(pos, w.Pos, CruiseSpeed, ClimbSpeed);   // 바람 없이 제자리 유지
                    if (w.FaceYaw.HasValue) { cmd.Yaw = w.FaceYaw; cmd.GimbalYawWorld = w.FaceYaw; }
                    holdLeft -= dt;
                    if (holdLeft <= 0f) { holding = false; Index++; }
                }
                else
                {
                    cmd.Velocity = Toward(pos, w.Pos, CruiseSpeed, ClimbSpeed);
                    cmd.Yaw = YawOf(d);
                    if (w.FaceYaw.HasValue && d.magnitude < 6f) { cmd.Yaw = w.FaceYaw; cmd.GimbalYawWorld = w.FaceYaw; }
                }
                break;
            }
            case DroneState.Return:
            {
                cmd.GimbalPitch = -45f;
                var toHome = new Vector3(Home.x - pos.x, 0f, Home.z - pos.z);
                if (toHome.magnitude < LandArrive) { State = DroneState.Land; break; }   // 이미 패드 위면 바로 착륙
                if (pos.y < CruiseAltitude - 1f)
                {
                    cmd.Velocity = Toward(pos, new Vector3(pos.x, CruiseAltitude, pos.z), CruiseSpeed, ClimbSpeed);
                    break;
                }
                var t = new Vector3(Home.x, Mathf.Max(CruiseAltitude, pos.y), Home.z);
                var flat = new Vector3(t.x - pos.x, 0f, t.z - pos.z);
                cmd.Velocity = Toward(pos, t, CruiseSpeed, ClimbSpeed);
                cmd.Yaw = YawOf(flat);
                if (flat.magnitude < LandArrive) State = DroneState.Land;
                break;
            }
            case DroneState.Land:
            {
                cmd.GimbalPitch = -90f;
                float h = pos.y - Home.y;
                float vDown = Mathf.Clamp(h * 0.6f, 0.3f, ClimbSpeed);
                var flat = new Vector3(Home.x - pos.x, 0f, Home.z - pos.z);
                cmd.Velocity = Vector3.ClampMagnitude(flat * 2f, 1f) + Vector3.down * Mathf.Min(vDown, h / Mathf.Max(dt, 1e-3f));
                if (h < Touchdown) { State = DroneState.Idle; cmd.Landed = true; cmd.Velocity = Vector3.zero; }
                break;
            }
        }
        return cmd;
    }

    /// <summary>목표점으로 가는 속도: 멀면 최고 속도, 가까우면 거리에 비례해 줄임 (P 제어). 위아래는 climb으로 따로 제한</summary>
    public static Vector3 Toward(Vector3 pos, Vector3 target, float maxSpeed, float climb)
    {
        var d = target - pos;
        var v = d.normalized * Mathf.Min(maxSpeed, d.magnitude * 0.8f);
        v.y = Mathf.Clamp(v.y, -climb, climb);
        return v;
    }

    static float? YawOf(Vector3 d)
    {
        d.y = 0f;
        return d.sqrMagnitude > 1f ? Quaternion.LookRotation(d).eulerAngles.y : (float?)null;
    }
}
