using UnityEngine;

/// <summary>
/// 이동 선반(GTP 랙) 규격. 단위 cm (JSON과 같음). Blender 모델(SM_GtpRack)과 Unity 코드가 같은 숫자를 본다.
///
/// 랙 좌표: pivot = 바닥 중심, x = 폭, y = 위, z = 깊이 (앞 = −z, 롤테이너와 같은 규칙).
/// 단 번호는 1부터 (아래가 1단). 단 유효 공간 = 기둥 안쪽 폭 × 단 높이 × 기둥 안쪽 깊이.
/// 단의 원점 = 그 단 유효 공간의 왼쪽 앞 바닥 모서리 → 진열 결과를 놓을 때 적재 JSON pos_cm과 같은 규칙을 쓴다.
/// </summary>
public readonly struct RackSpec
{
    public readonly float InnerWidthCm;   // 유효 폭 (x)
    public readonly float InnerDepthCm;   // 유효 깊이 (z)
    public readonly float LevelHeightCm;  // 단 유효 높이 (선반판 윗면 ~ 위 선반판 밑면)
    public readonly int Levels;
    public readonly float PostCm;         // 기둥 각재 = 테두리 띠 폭
    public readonly float DeckCm;         // 선반판 두께
    public readonly float UndersideCm;    // 맨 아래 선반판 밑면 높이 (AGV가 들어가는 높이)
    public readonly float LipHeightCm;    // 낙하 방지 턱 높이 (기둥 띠 안에 있어 유효 공간을 줄이지 않음)

    public RackSpec(float innerWidthCm, float innerDepthCm, float levelHeightCm, int levels,
        float postCm, float deckCm, float undersideCm, float lipHeightCm)
    {
        InnerWidthCm = innerWidthCm; InnerDepthCm = innerDepthCm; LevelHeightCm = levelHeightCm; Levels = levels;
        PostCm = postCm; DeckCm = deckCm; UndersideCm = undersideCm; LipHeightCm = lipHeightCm;
    }

    // TODO(팀 확정) 정사각형 900×900·3단 (2026-12-07 피드백: 선반은 정사각형. 처음엔 아티팩트 "1200×600"이었음).
    // 단 높이 500, 선반판·기둥·밑면 높이는 우리 가정 (밑면 33 cm = Kiva 선반과 같은 AGV 리프트 높이)
    public static readonly RackSpec Gtp = new(90f, 90f, 50f, 3, 4f, 2f, 33f, 4f);

    // TODO(팀 확정) 아티팩트 설정값: 단 허용 하중 80 kg, 선반 자체 무게 120 kg
    public const float MaxLevelLoadKg = 80f;
    public const float ShelfWeightKg = 120f;

    /// <summary>level단(1부터) 바닥 = 선반판 윗면 높이</summary>
    public float FloorTopCm(int level) => UndersideCm + DeckCm + (level - 1) * (LevelHeightCm + DeckCm);

    /// <summary>맨 위 덮개 윗면 = 전체 높이</summary>
    public float TotalHeightCm => FloorTopCm(Levels + 1);   // 마지막 단 위 덮개 윗면 = "Levels+1단 바닥"과 같은 높이

    public Vector3 OuterCm => new(InnerWidthCm + 2f * PostCm, TotalHeightCm, InnerDepthCm + 2f * PostCm);

    /// <summary>단 하나의 유효 공간 크기 [x, y, z] cm</summary>
    public Vector3 LevelInnerCm => new(InnerWidthCm, LevelHeightCm, InnerDepthCm);

    /// <summary>level단 유효 공간의 왼쪽 앞 바닥 모서리 (랙 pivot 기준, cm)</summary>
    public Vector3 LevelOriginCm(int level) => new(-InnerWidthCm / 2f, FloorTopCm(level), -InnerDepthCm / 2f);

    /// <summary>랙 전체 유효 부피 (cm³). 선반 기준 부피 활용률의 분모</summary>
    public float UsableVolumeCm3 => InnerWidthCm * LevelHeightCm * InnerDepthCm * Levels;

    /// <summary>
    /// AGV가 이 랙 밑에 들어가서 들 수 있는가. 다리 사이 안쪽 = 유효 폭 × 유효 깊이 (기둥이 모서리에만 있음).
    /// AGV 길이는 랙의 긴 쪽, 폭은 짧은 쪽에 맞춰 들어간다고 본다. reason에 이유·여유를 적는다.
    /// </summary>
    public bool AgvFits(out string reason)
    {
        float longSide = Mathf.Max(InnerWidthCm, InnerDepthCm);
        float shortSide = Mathf.Min(InnerWidthCm, InnerDepthCm);
        float lengthGap = (longSide - AgvSpec.LengthCm) / 2f;   // 한쪽 여유
        float widthGap = (shortSide - AgvSpec.WidthCm) / 2f;
        float liftReach = AgvSpec.LiftTopCm + AgvSpec.LiftTravelCm;

        if (widthGap < AgvSpec.SideClearanceCm)
            reason = $"폭 {AgvSpec.WidthCm} cm가 다리 사이 {shortSide} cm에 안 들어감";
        else if (lengthGap < AgvSpec.SideClearanceCm)
            reason = $"길이 {AgvSpec.LengthCm} cm가 다리 사이 {longSide} cm에 안 들어감";
        else if (AgvSpec.LiftTopCm >= UndersideCm)
            reason = $"리프트 {AgvSpec.LiftTopCm} cm가 선반 밑면 {UndersideCm} cm보다 높아 밑으로 못 들어감";
        else if (liftReach <= UndersideCm)
            reason = $"리프트를 올려도 {liftReach} cm라 밑면 {UndersideCm} cm에 안 닿음";
        else
        {
            reason = $"가능 · 진입 방향 {(InnerWidthCm >= InnerDepthCm ? "x" : "z")} · 여유 폭 {widthGap:0.#} / 길이 {lengthGap:0.#} cm · 들림 {liftReach - UndersideCm:0.#} cm";
            return true;
        }
        return false;
    }
}
