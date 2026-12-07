using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// P7 붕괴 판정 (순수 계산, MonoBehaviour 아님 → 씬 없이 테스트 가능).
/// 물리 시뮬레이션을 돌린 "뒤"의 자세를 계획 자세와 비교해서, 많이 밀리거나 기울어진 상자를 붕괴로 본다.
///
/// 물리 결과를 읽어 오는 일(Rigidbody, 기다리기)은 PhysicsStackRunner가 하고, 여기는 숫자 비교만 한다.
/// 계획만 보고 미리 예측하는 기하 검사는 Metrics.FindUnsupported (둘을 비교하면 예측이 맞는지 알 수 있다)
/// </summary>
public static class StackChecker
{
    // TODO(팀 확정) 붕괴 기준. 계획 위치에서 2 cm 넘게 밀렸거나 5° 넘게 기울면 붕괴
    public const float MaxShiftCm = 2f;
    public const float MaxTiltDeg = 5f;

    /// <summary>롤테이너 좌표계(Container 로컬, m)에서의 상자 자세</summary>
    public readonly struct Pose
    {
        public readonly Vector3 Position;   // 상자 중심
        public readonly Quaternion Rotation;

        public Pose(Vector3 position, Quaternion rotation)
        {
            Position = position;
            Rotation = rotation;
        }
    }

    public readonly struct BoxResult
    {
        public readonly string Id;
        public readonly float ShiftCm;      // 중심이 움직인 거리
        public readonly float TiltDeg;      // 상자 "위쪽"이 기운 각 (수직축 회전은 세지 않음)
        public readonly bool Collapsed;

        public BoxResult(string id, float shiftCm, float tiltDeg, bool collapsed)
        {
            Id = id;
            ShiftCm = shiftCm;
            TiltDeg = tiltDeg;
            Collapsed = collapsed;
        }
    }

    /// <summary>상자 하나: 계획 자세 vs 실제 자세</summary>
    public static BoxResult Check(string id, in Pose planned, in Pose actual,
        float maxShiftCm = MaxShiftCm, float maxTiltDeg = MaxTiltDeg)
    {
        // 거리는 m로 재서 Units로 cm 변환 (변환은 Units 한 곳에서만)
        float shiftCm = Units.MToCm(Vector3.Distance(planned.Position, actual.Position));

        // 기울기 = 상자 위쪽 방향끼리의 각. 제자리에서 빙글 도는 것(yaw)은 무너진 게 아니므로 빼고 본다
        float tiltDeg = Vector3.Angle(planned.Rotation * Vector3.up, actual.Rotation * Vector3.up);

        bool collapsed = shiftCm > maxShiftCm || tiltDeg > maxTiltDeg;
        return new BoxResult(id, shiftCm, tiltDeg, collapsed);
    }

    /// <summary>전체 상자. ids·planned·actual은 같은 순서</summary>
    public static List<BoxResult> Evaluate(IReadOnlyList<string> ids, IReadOnlyList<Pose> planned, IReadOnlyList<Pose> actual,
        float maxShiftCm = MaxShiftCm, float maxTiltDeg = MaxTiltDeg)
    {
        var result = new List<BoxResult>(ids.Count);
        for (int i = 0; i < ids.Count; i++)
            result.Add(Check(ids[i], planned[i], actual[i], maxShiftCm, maxTiltDeg));
        return result;
    }

    /// <summary>붕괴한 상자 수 (Metrics 지표 "붕괴 여부"·게임 감점에 쓴다)</summary>
    public static int CountCollapsed(IReadOnlyList<BoxResult> results)
    {
        int n = 0;
        foreach (var r in results) if (r.Collapsed) n++;
        return n;
    }
}
