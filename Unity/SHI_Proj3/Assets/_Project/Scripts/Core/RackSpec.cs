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

    // TODO(팀 확정) 아티팩트 "1200×600·3단" 프리셋. 선반판·기둥·밑면 높이는 우리 가정 (밑면 33 cm = Kiva 선반과 같은 AGV 리프트 높이)
    public static readonly RackSpec Artifact = new(120f, 60f, 50f, 3, 4f, 2f, 33f, 4f);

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
}
