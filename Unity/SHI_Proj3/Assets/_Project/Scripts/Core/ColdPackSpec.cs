/// <summary>
/// 냉동품 보냉 포장 규격 (2026-12-09 결정: 냉동품이 있는 주문은 택배를 나눈다 → 상온 상자 + 보냉 상자,
/// 보냉 상자 규격은 우리가 임의로 정함, 냉동 전용 차량은 없음 → 같은 롤테이너에 싣는다).
///
/// 보냉 상자 = 스티로폼(EPS) 상자. 안쪽 = 바깥 − 벽 두께 × 2, 그리고 맨 위에 아이스팩 한 층을 깔 자리를 뺀다.
/// 치수 순서는 다른 상자와 같이 [긴 변, 중간 변, 짧은 변] (cm). 짧은 변이 높이 (눕혀 놓음) → 아이스팩 층은 짧은 변에서 뺀다.
/// 택배 ID: 상온 상자 = 주문 ID 그대로(O-55012), 보냉 상자 = 주문 ID + "-F" (O-55012-F).
/// </summary>
public static class ColdPackSpec
{
    // TODO(팀 확정) 아래 값은 모두 우리 가정 (시중 EPS 보냉 박스 3~4호 크기 참고)
    public const float WallCm = 2.5f;          // EPS 벽 두께
    public const float IcePackLayerCm = 3f;    // 아이스팩 한 층 (안쪽 높이에서 뺌)
    public const float IcePackKg = 0.5f;       // 아이스팩 무게 (상자 하나에 한 층)
    public const float TareKg = 0.4f;          // 빈 보냉 상자 무게
    public const string ParcelSuffix = "-F";

    public static readonly (string Id, float[] OuterCm)[] Boxes =
    {
        ("F1", new[] { 30f, 22f, 20f }),
        ("F2", new[] { 36f, 26f, 24f }),
        ("F3", new[] { 42f, 30f, 28f }),
        ("F4", new[] { 50f, 36f, 32f }),
    };

    /// <summary>쓸 수 있는 안쪽 치수 [긴, 중간, 짧은] cm</summary>
    public static float[] Inner(float[] outer) =>
        new[] { outer[0] - 2f * WallCm, outer[1] - 2f * WallCm, outer[2] - 2f * WallCm - IcePackLayerCm };

    public static string ParcelId(string orderId) => orderId + ParcelSuffix;

    public static bool IsColdParcel(string parcelId) => parcelId != null && parcelId.EndsWith(ParcelSuffix);
}
