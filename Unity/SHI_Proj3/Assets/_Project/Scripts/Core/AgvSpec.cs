/// <summary>
/// 선반 운반 AGV 규격 (cm). 모델 SM_AGV / SM_AGV_Lift와 같은 숫자.
/// Geek+ P500R 공식 수치 (시뮬레이션 환경 설정서 2026-12-07): 950 × 702 × 275 mm, 적재 600 kg, 회전 지름 950 mm,
/// 지원 선반 880×880 ~ 1020×1220, 선반 다리 사이 최소 800 mm, 들어 올리는 높이 60 mm.
/// 길이 = 진행 방향(AGV 로컬 +z), 폭 = 옆. 선반 밑에서는 회전하지 않는다 → 똑바로 들어가고, 들어 올린 뒤에만 돈다 (AgvShelfCarrier).
/// 들고 돌 때는 리프트가 반대로 돌아 선반 방향이 그대로다. 선반 자체를 돌리는 것은 스테이션에서만 (설정서 규칙 4).
/// </summary>
public static class AgvSpec
{
    // TODO(팀 확정) 리프트 원판 크기·차체/리프트 높이 나누기는 우리 가정 (예전: 76 × 76 → 78 × 50 → Kiva 78 × 78)
    public const float LengthCm = 95f;
    public const float WidthCm = 70.2f;
    public const float LiftTopCm = 27.5f;    // 리프트 윗면 (내려간 상태) = 전체 높이
    public const float LiftTravelCm = 6f;    // 들어 올리는 높이
    public const float TurnDiameterCm = 95f;
    public const float MinShelfGapCm = 80f;  // 선반 다리 사이 최소 폭

    /// <summary>다리와 최소 이만큼은 떨어져야 들어간다고 본다 (한쪽 기준)</summary>
    public const float SideClearanceCm = 2f;

    /// <summary>적재 한도 (선반 무게 포함)</summary>
    public const float MaxPayloadKg = 600f;
}
