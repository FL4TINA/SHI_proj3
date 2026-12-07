/// <summary>
/// 선반 운반 AGV 규격 (cm). 모델 SM_AGV / SM_AGV_Lift와 같은 숫자.
/// 정사각형 76 × 76 (2026-12-07, 정사각형 선반 900×900에 맞춤. 다리 사이 90 cm에 한쪽 7 cm 여유).
/// 길이 = 진행 방향(AGV 로컬 +z), 폭 = 옆. 선반 밑에서는 회전하지 않는다 → 똑바로 들어가고, 들어 올린 뒤에만 돈다 (AgvShelfCarrier).
/// </summary>
public static class AgvSpec
{
    // TODO(팀 확정) AGV 크기는 우리 가정 (예전: 아티팩트 랙용 직사각형 78 × 50, 그 전: Kiva용 78 × 78)
    public const float LengthCm = 76f;
    public const float WidthCm = 76f;
    public const float LiftTopCm = 30f;      // 리프트 윗면 (내려간 상태)
    public const float LiftTravelCm = 10f;   // 들어 올리는 높이

    /// <summary>다리·선반판과 최소 이만큼은 떨어져야 들어간다고 본다 (한쪽 기준)</summary>
    public const float SideClearanceCm = 2f;

    // TODO(팀 확정) 아티팩트 설정값: AGV 적재 한도 (선반 무게 포함)
    public const float MaxPayloadKg = 1000f;
}
