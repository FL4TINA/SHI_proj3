using UnityEngine;

/// <summary>
/// 선반 진열 규칙 (cm). mock 진열 생성기(Editor/MockSlottingGenerator)와 화면에 상자를 그리는 ShelfContents가 같은 숫자를 본다.
/// 실제 진열 결과는 팀 배치 엔진이 만든다. 엔진 규칙이 정해지면 이 값만 맞춘다.
///
/// 물품은 눕혀서 놓는다 (CLAUDE.md dims_cm 규칙: 짧은 변이 높이).
///   긴 변 → 선반 폭(x, 120), 중간 변 → 선반 깊이(z, 60), 짧은 변 → 높이(y).
///   한 칸(cell) = 단 하나를 x로 자른 띠. 칸 안에서 낱개를 x로 cols개, z로 rows개 깔고 layers층 쌓는다.
/// </summary>
public static class SlottingRules
{
    // TODO(팀 확정) 아티팩트 설정값: 치수 안전 마진 10 %, 물품 간격, 상단 여유, 최대 적층
    public const float SafetyMargin = 1.1f;   // 모델 추정 치수에 곱함
    public const float GapCm = 2f;            // 낱개 사이 간격
    public const float TopClearanceCm = 5f;   // 위 선반판 밑까지 남길 여유
    public const int MaxStack = 4;            // 최대 적층 수
    public const int FragileMaxStack = 2;     // 파손주의는 2층까지
    public const float HeavyKg = 5f;          // 이보다 무거우면 아래 단부터

    /// <summary>낱개 하나가 차지하는 간격 (x = 긴 변 방향, z = 중간 변 방향). 마진·간격 포함</summary>
    public static float PitchX(float[] dims) => dims[0] * SafetyMargin + GapCm;
    public static float PitchZ(float[] dims) => dims[1] * SafetyMargin + GapCm;

    /// <summary>단 깊이에 깔 수 있는 줄 수</summary>
    public static int Rows(float[] dims, RackSpec spec) => Mathf.FloorToInt(spec.InnerDepthCm / PitchZ(dims));

    /// <summary>단 높이에 쌓을 수 있는 최대 층수 (적층 한도·파손주의 반영)</summary>
    public static int MaxLayers(ItemDto item, RackSpec spec)
    {
        int byHeight = Mathf.FloorToInt((spec.LevelHeightCm - TopClearanceCm) / (item.dims_cm[2] * SafetyMargin));
        return Mathf.Min(byHeight, item.fragile ? FragileMaxStack : MaxStack);
    }

    /// <summary>칸 폭(cm) 안에 x로 놓이는 열 수</summary>
    public static int Cols(float[] dims, float cellWidthCm) => Mathf.FloorToInt(cellWidthCm / PitchX(dims) + 1e-3f);

    public static bool HasDims(ItemDto item) => item != null && item.dims_cm != null && item.dims_cm.Length >= 3;
}
