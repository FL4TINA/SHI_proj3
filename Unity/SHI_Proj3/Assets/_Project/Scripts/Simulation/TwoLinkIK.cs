using UnityEngine;

/// <summary>
/// P6 2마디 팔 해석적 IK (순수 계산, MonoBehaviour 아님 → 씬 없이 테스트 가능).
///
/// 팔 모양 (모든 좌표는 "팔 루트" 기준, 단위 m):
///   루트 원점 = 베이스 회전축의 바닥.  베이스(Turret)가 Y축으로 yaw 회전
///   어깨 = (0, shoulderHeight, 0).  윗팔 L1 → 팔꿈치 → 아래팔 L2 → 손목 → 툴 toolLength → 툴 끝
///   각 마디는 자기 로컬 +Z 방향으로 뻗어 있고, 어깨·팔꿈치·손목은 로컬 X축으로만 꺾인다 (pitch)
///
/// 풀이:
///   1) yaw = atan2(x, z) 로 목표 쪽을 보게 돌리면 나머지는 수직 평면 하나의 2D 문제 (r = 수평 거리, h = 높이)
///   2) 툴은 항상 수직 아래 → 팔이 닿아야 할 곳은 손목점 = 목표 + 위 × toolLength
///   3) 어깨-팔꿈치-손목 삼각형 (변 L1, L2, d)에 코사인 법칙 → 팔꿈치 굽힘 q2, 어깨 각 q1
///   4) 손목 = 툴 절대 각이 -90°(아래)가 되도록 나머지를 채운다
///
/// 각도 규약 (이 클래스가 돌려주는 값):
///   Shoulder = 윗팔이 수평에서 위로 든 각 (q1, +가 위)
///   Elbow    = 팔꿈치 굽힘 (q2 ≥ 0, 0이면 일자). 아래팔 절대 각 = q1 - q2 (팔꿈치가 위로 솟는 "elbow-up" 해)
///   Wrist    = 손목 상대 각. 툴 절대 각 = q1 - q2 + Wrist = -90
/// Unity 회전으로 바꾸는 것은 ToLocalRotations()가 한 곳에서 한다 (X축 + 회전은 +Z를 "아래로" 숙인다 → 부호 반대)
/// </summary>
public static class TwoLinkIK
{
    /// <summary>삼각형이 완전히 펴지거나 접히는 경계에서 acos가 흔들리지 않게 남기는 여유 (m)</summary>
    public const float Margin = 1e-4f;

    /// <summary>베이스 바로 위(수평 거리 이 값 미만)에서는 yaw를 정할 수 없으므로 이전 yaw 유지 (m)</summary>
    public const float YawDeadZone = 1e-3f;

    public struct Arm
    {
        public float ShoulderHeight;   // 루트 바닥 ~ 어깨 축 높이
        public float UpperLength;      // L1 어깨 ~ 팔꿈치
        public float ForeLength;       // L2 팔꿈치 ~ 손목
        public float ToolLength;       // 손목 ~ 툴 끝 (흡착컵 바닥)

        public Arm(float shoulderHeight, float upper, float fore, float tool)
        {
            ShoulderHeight = shoulderHeight;
            UpperLength = upper;
            ForeLength = fore;
            ToolLength = tool;
        }

        public Vector3 Shoulder => new(0f, ShoulderHeight, 0f);
        public float MaxReach => UpperLength + ForeLength;
        public float MinReach => Mathf.Abs(UpperLength - ForeLength);
    }

    public struct Result
    {
        public float Yaw;        // 도. 루트 +Z 기준, 위에서 볼 때 시계 방향 + (Unity Y 회전과 같은 방향)
        public float Shoulder;   // 도. q1
        public float Elbow;      // 도. q2 (0 ~ 180)
        public float Wrist;      // 도. 손목 상대 각
        public bool Reachable;   // false면 최대/최소 거리로 잘라서 푼 것 (툴 끝이 목표에 못 닿음)
        public Vector3 Tip;      // 이 각도로 실제 도달하는 툴 끝 위치 (루트 좌표). Reachable이면 목표와 같다
    }

    /// <summary>
    /// 툴 끝을 target(루트 좌표)에 두는 관절 각을 구한다.
    /// previousYaw: 베이스 바로 위 목표처럼 방향이 정해지지 않을 때 쓸 값 (팔이 엉뚱하게 도는 것 방지)
    /// </summary>
    public static Result Solve(Vector3 target, Arm arm, float previousYaw = 0f)
    {
        // 2) 툴이 수직 아래를 보므로 손목은 목표 바로 위
        Vector3 wrist = target + Vector3.up * arm.ToolLength;

        // 1) 베이스 yaw. atan2(x, z): +Z가 0°, +X가 90° (Unity의 Y 회전 방향과 같다)
        float r = new Vector2(wrist.x, wrist.z).magnitude;
        float yaw = r < YawDeadZone ? previousYaw : Mathf.Atan2(wrist.x, wrist.z) * Mathf.Rad2Deg;
        float h = wrist.y - arm.ShoulderHeight;          // 어깨 기준 높이 (아래면 음수)

        // 3) 삼각형 변 d. 범위 밖이면 잘라서 "가능한 만큼만" 뻗는다
        float L1 = arm.UpperLength, L2 = arm.ForeLength;
        float d = Mathf.Sqrt(r * r + h * h);
        float dMin = arm.MinReach + Margin;
        float dMax = arm.MaxReach - Margin;
        bool reachable = d >= dMin && d <= dMax;
        float dc = Mathf.Clamp(d, dMin, dMax);

        // 어깨 → 손목 방향 각 (수평 기준 위가 +). d가 0에 가까우면 방향이 없으니 수평으로 본다
        float lineAngle = d > Margin ? Mathf.Atan2(h, r) : 0f;

        // 코사인 법칙: dc² = L1² + L2² - 2·L1·L2·cos(180° - q2)  →  cos q2 = (dc² - L1² - L2²) / (2·L1·L2)
        // float 오차로 1.0000001 이 되면 acos가 NaN → 팔이 사라지므로 [-1, 1]로 자른다
        float cosQ2 = Mathf.Clamp((dc * dc - L1 * L1 - L2 * L2) / (2f * L1 * L2), -1f, 1f);
        float q2 = Mathf.Acos(cosQ2);

        // 어깨 = 손목 방향 + 삼각형 안쪽 각. "+"를 고르면 팔꿈치가 선분 위로 솟는다 (elbow-up).
        // 해를 하나로 고정해야 프레임마다 팔꿈치가 위아래로 뒤집히지 않는다
        float q1 = lineAngle + Mathf.Atan2(L2 * Mathf.Sin(q2), L1 + L2 * Mathf.Cos(q2));

        // 4) 툴 절대 각 = q1 - q2 + wrist = -90°
        float q1Deg = q1 * Mathf.Rad2Deg;
        float q2Deg = q2 * Mathf.Rad2Deg;
        float wristDeg = -90f - (q1Deg - q2Deg);

        var result = new Result
        {
            Yaw = yaw,
            Shoulder = q1Deg,
            Elbow = q2Deg,
            Wrist = wristDeg,
            Reachable = reachable,
        };
        result.Tip = ForwardTip(result, arm);
        return result;
    }

    /// <summary>
    /// 정기구학(FK): 관절 각 → 툴 끝 위치 (루트 좌표). Solve 검증용이자 "지금 팔 끝이 어디냐"를 알 때 쓴다
    /// </summary>
    public static Vector3 ForwardTip(in Result a, Arm arm)
    {
        float q1 = a.Shoulder * Mathf.Deg2Rad;
        float fore = (a.Shoulder - a.Elbow) * Mathf.Deg2Rad;               // 아래팔 절대 각
        float tool = (a.Shoulder - a.Elbow + a.Wrist) * Mathf.Deg2Rad;     // 툴 절대 각 (보통 -90°)

        // 수직 평면 안의 2D (r, h)
        float r = arm.UpperLength * Mathf.Cos(q1) + arm.ForeLength * Mathf.Cos(fore) + arm.ToolLength * Mathf.Cos(tool);
        float h = arm.UpperLength * Mathf.Sin(q1) + arm.ForeLength * Mathf.Sin(fore) + arm.ToolLength * Mathf.Sin(tool);

        // yaw로 수평 방향을 3D로 펼친다
        float yaw = a.Yaw * Mathf.Deg2Rad;
        return new Vector3(r * Mathf.Sin(yaw), arm.ShoulderHeight + h, r * Mathf.Cos(yaw));
    }

    /// <summary>
    /// 각도 → 각 관절 Transform의 localRotation. Unity 부호 변환은 여기 한 곳에서만 한다.
    /// 마디가 로컬 +Z로 뻗어 있을 때, X축 +회전은 +Z를 아래로 숙인다 → "위로 +"인 우리 각도와 부호가 반대
    /// </summary>
    public static void ToLocalRotations(in Result a,
        out Quaternion turret, out Quaternion shoulder, out Quaternion elbow, out Quaternion wrist)
    {
        turret = Quaternion.Euler(0f, a.Yaw, 0f);
        shoulder = Quaternion.Euler(-a.Shoulder, 0f, 0f);
        elbow = Quaternion.Euler(a.Elbow, 0f, 0f);       // 상대 각 -q2 → 부호 반전 +q2 (아래로 꺾임)
        wrist = Quaternion.Euler(-a.Wrist, 0f, 0f);
    }

    /// <summary>
    /// 바닥 높이 floorY(루트 좌표)에서 툴 끝이 닿을 수 있는 수평 반경 [min, max]. 바닥 위 도달 범위 원을 그릴 때 쓴다
    /// </summary>
    public static Vector2 FloorReach(Arm arm, float floorY = 0f)
    {
        float dh = floorY + arm.ToolLength - arm.ShoulderHeight;   // 손목 높이 - 어깨 높이
        float max = arm.MaxReach * arm.MaxReach - dh * dh;
        float min = arm.MinReach * arm.MinReach - dh * dh;
        return new Vector2(min > 0f ? Mathf.Sqrt(min) : 0f, max > 0f ? Mathf.Sqrt(max) : 0f);
    }
}
