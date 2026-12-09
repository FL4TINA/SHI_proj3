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
    // TODO(팀 확정) 아래 값은 모두 우리 가정 (2026-12-09 사용자: 보냉 상자 규격은 임의로 정함)
    public const float WallCm = 2.5f;          // EPS 벽 두께
    public const float IcePackLayerCm = 3f;    // 아이스팩 한 층 (안쪽 높이에서 뺌)
    public const float IcePackKg = 0.5f;       // 아이스팩 무게 (상자 하나에 한 층)
    public const float TareKg = 0.4f;          // 빈 보냉 상자 무게
    public const string ParcelSuffix = "-F";

    // 바깥 [긴, 중간, 짧은] cm, 부피 작은 순. 냉동품(팀 데이터 cold 20종)이 길쭉한 것(소시지·드레싱)·납작한 것·덩어리로 나뉘어 모양별로 둠
    public static readonly (string Id, float[] OuterCm)[] Boxes =
    {
        ("F1", new[] { 38f, 20f, 18f }),   // 길쭉한 것 (안쪽 33 × 15 × 10)
        ("F2", new[] { 46f, 24f, 16f }),   // 더 긴 납작한 것 (41 × 19 × 8)
        ("F3", new[] { 40f, 30f, 18f }),   // 납작한 것 (35 × 25 × 10)
        ("F4", new[] { 36f, 30f, 30f }),   // 덩어리 (31 × 25 × 22)
        ("F5", new[] { 44f, 34f, 28f }),   // 중간 (39 × 29 × 20)
        ("F6", new[] { 50f, 40f, 40f }),   // 큰 것 (45 × 35 × 32)
    };

    /// <summary>쓸 수 있는 안쪽 치수 [긴, 중간, 짧은] cm</summary>
    public static float[] Inner(float[] outer) =>
        new[] { outer[0] - 2f * WallCm, outer[1] - 2f * WallCm, outer[2] - 2f * WallCm - IcePackLayerCm };

    public static string ParcelId(string orderId) => orderId + ParcelSuffix;

    public static bool IsColdParcel(string parcelId) => parcelId != null && parcelId.EndsWith(ParcelSuffix);
}
