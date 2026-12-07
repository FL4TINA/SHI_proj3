/// <summary>
/// 선반 운반 AGV 규격 (cm). 모델 SM_AGV / SM_AGV_Lift와 같은 숫자.
/// 직사각형: 길이(진행 방향, AGV 로컬 +z) 78 × 폭 50. 폭이 선반 다리 사이 좁은 쪽(GTP 랙 60 cm)에 들어가야 한다.
/// 선반 밑에서는 회전하지 않는다 → 길이 방향을 랙의 긴 쪽에 맞춰 똑바로 들어가고, 들어 올린 뒤에만 돈다 (AgvShelfCarrier).
/// </summary>
public static class AgvSpec
{
    // TODO(팀 확정) 아티팩트 AGV 크기는 명시 없음. 78 cm 길이는 기존 Kiva 선반(90×90)에도 들어가도록 유지
    public const float LengthCm = 78f;
    public const float WidthCm = 50f;
    public const float LiftTopCm = 30f;      // 리프트 윗면 (내려간 상태)
    public const float LiftTravelCm = 10f;   // 들어 올리는 높이

    /// <summary>다리·선반판과 최소 이만큼은 떨어져야 들어간다고 본다 (한쪽 기준)</summary>
    public const float SideClearanceCm = 2f;

    // TODO(팀 확정) 아티팩트 설정값: AGV 적재 한도 (선반 무게 포함)
    public const float MaxPayloadKg = 1000f;
}
