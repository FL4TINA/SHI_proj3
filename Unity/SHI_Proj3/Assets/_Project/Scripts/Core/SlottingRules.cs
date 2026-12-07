using UnityEngine;

/// <summary>
/// 선반 진열 규칙 (cm). mock 진열 생성기(Editor/MockSlottingGenerator)와 화면에 상자를 그리는 ShelfContents가 같은 숫자를 본다.
/// 실제 진열 결과는 팀 배치 엔진이 만든다. 엔진 규칙이 정해지면 이 값만 맞춘다.
/// 근거: 시뮬레이션 환경 설정서(2026-12-07) "운영 규칙"
///   1. 긴 변 50 cm 초과 또는 개당 20 kg 이상은 선반에 안 올리고 팔레트 랙으로 (IsPallet)
///   2. 단별 하중 한도 150/100/50/50/50 kg (RackSpec.LevelLoadKg)
///   3. 선반 하나 물품 합 400 kg (RackSpec.MaxGoodsKg)
///   5. 가장 짧은 변을 높이로 눕힌다. 액체류는 세워서 고정 (PlacedSize)
///   6. 물품 간격 20~30 mm, 위쪽 여유 80 mm 이상
///
/// 면 기준 좌표(원점 = 그 면 단의 왼쪽 앞 바닥): x = 폭 방향(94), y = 위, z = 안쪽(면 깊이 48).
///   한 칸(cell) = 한 면·한 단을 x로 자른 띠. 칸 안에서 낱개를 x로 cols개, z로 rows개 깔고 layers층 쌓는다.
/// </summary>
public static class SlottingRules
{
    // TODO(팀 확정) 설정서는 "검증 오차의 90% 분위만큼 치수를 키움". 모델이 없어 고정 10 %
    public const float SafetyMargin = 1.1f;   // 모델 추정 치수에 곱함
    public const float GapCm = 2.5f;          // 낱개 사이 간격 (설정서 20~30 mm)
    public const float TopClearanceCm = 8f;   // 위 선반판 밑까지 남길 여유 (설정서 80 mm 이상)
    public const int MaxStack = 4;            // 최대 적층 수 (우리 가정)
    public const int FragileMaxStack = 2;     // 파손주의는 2층까지 (우리 가정)
    public const float HeavyKg = 5f;          // 이보다 무거우면 아래 단부터 (무게중심)

    // TODO(팀 확정) 설정서 규칙 1: 팔레트 랙 기준 (기준값은 데이터 분포로 확정 예정)
    public const float PalletLongCm = 50f;
    public const float PalletKg = 20f;

    /// <summary>선반 대신 팔레트 랙으로 보낼 물품 (긴 변 50 cm 초과 또는 20 kg 이상)</summary>
    public static bool IsPallet(ItemDto item) => HasDims(item) && (item.dims_cm[0] > PalletLongCm || item.weight_kg >= PalletKg);

    /// <summary>
    /// 놓인 모양 (면 기준 x, y, z cm). 보통은 눕혀서 긴 변 x · 짧은 변 높이 · 중간 변 z (CLAUDE.md dims_cm 규칙).
    /// 액체류는 세워서: 긴 변이 높이, 중간 변 x, 짧은 변 z.
    /// </summary>
    public static Vector3 PlacedSize(ItemDto item)
    {
        float[] d = item.dims_cm;
        return item.liquid ? new Vector3(d[1], d[0], d[2]) : new Vector3(d[0], d[2], d[1]);
    }

    /// <summary>낱개 하나가 차지하는 간격 (x, z). 마진·간격 포함</summary>
    public static float PitchX(ItemDto item) => PlacedSize(item).x * SafetyMargin + GapCm;
    public static float PitchZ(ItemDto item) => PlacedSize(item).z * SafetyMargin + GapCm;
    public static float UnitHeight(ItemDto item) => PlacedSize(item).y * SafetyMargin;

    /// <summary>면 깊이에 깔 수 있는 줄 수</summary>
    public static int Rows(ItemDto item, RackSpec spec) => Mathf.FloorToInt(spec.InnerDepthCm / PitchZ(item));

    /// <summary>level단에 쌓을 수 있는 최대 층수 (높이·적층 한도·파손주의·액체 반영). 0이면 그 단에 안 들어감</summary>
    public static int MaxLayers(ItemDto item, RackSpec spec, int level)
    {
        int byHeight = Mathf.FloorToInt((spec.LevelHeightCm(level) - TopClearanceCm) / UnitHeight(item));
        int limit = item.liquid ? 1 : item.fragile ? FragileMaxStack : MaxStack;   // 세운 액체는 위에 안 쌓음
        return Mathf.Min(byHeight, limit);
    }

    /// <summary>칸 폭(cm) 안에 x로 놓이는 열 수</summary>
    public static int Cols(ItemDto item, float cellWidthCm) => Mathf.FloorToInt(cellWidthCm / PitchX(item) + 1e-3f);

    public static bool HasDims(ItemDto item) => item != null && item.dims_cm != null && item.dims_cm.Length >= 3;
}
