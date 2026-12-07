using UnityEngine;

/// <summary>
/// 이동 선반(GTP 랙) 규격. 단위 cm (JSON과 같음). Blender 모델(SM_GtpRack)과 Unity 코드가 같은 숫자를 본다.
///
/// 랙 좌표: pivot = 바닥 중심, x = 폭, y = 위, z = 깊이.
/// 양면 선반: 가운데 칸막이로 앞면 A(−z 쪽에서 꺼냄)와 뒷면 B(+z 쪽)로 나뉜다. 면 번호 0 = A, 1 = B.
/// 단 번호는 1부터 (아래가 1단). 단마다 높이가 다르다.
/// 면·단 유효 공간 = 기둥 안쪽 폭 × 단 높이 × 면 깊이(앞 테두리 ~ 칸막이).
/// 원점 = 그 면을 마주 본 사람 기준 왼쪽 앞 바닥 모서리 → 진열 결과를 놓을 때 적재 JSON pos_cm과 같은 규칙.
///   A면: 랙 로컬 그대로. B면: 랙 로컬에서 Y 180° 돌린 방향 (FaceRotation)
/// </summary>
public readonly struct RackSpec
{
    public readonly float OuterWidthCm;   // 바깥 폭 (x) = 로봇 제조사 선반 규격
    public readonly float OuterDepthCm;   // 바깥 깊이 (z)
    public readonly float PostCm;         // 모서리 기둥 각재 (폭에서 빠짐)
    public readonly float EdgeCm;         // 앞·뒤 테두리 띠 (낙하 방지 턱이 이 안에 있음)
    public readonly float DividerCm;      // 가운데 칸막이 두께
    public readonly float DeckCm;         // 선반판 두께
    public readonly float UndersideCm;    // 맨 아래 선반판 밑면 높이 (AGV가 들어가는 높이)
    public readonly float LipHeightCm;    // 낙하 방지 턱 높이
    readonly float[] levelHeightsCm;      // 단 유효 높이 (아래부터)
    readonly float[] levelLoadKg;         // 단 허용 하중 (양면 합)

    public const int Faces = 2;

    public RackSpec(float outerWidthCm, float outerDepthCm, float postCm, float edgeCm, float dividerCm, float deckCm,
        float undersideCm, float lipHeightCm, float[] levelHeightsCm, float[] levelLoadKg)
    {
        OuterWidthCm = outerWidthCm; OuterDepthCm = outerDepthCm; PostCm = postCm; EdgeCm = edgeCm; DividerCm = dividerCm;
        DeckCm = deckCm; UndersideCm = undersideCm; LipHeightCm = lipHeightCm;
        this.levelHeightsCm = levelHeightsCm; this.levelLoadKg = levelLoadKg;
    }

    // TODO(팀 확정) 시뮬레이션 환경 설정서(2026-12-07): Geek+ P500R용 1020×1020 양면 5단,
    // 단 높이 500/350/250/250/250 mm, 단 하중 150/100/50/50/50 kg, 밑면 300 mm.
    // 기둥 40·테두리 20·칸막이 20·선반판 20 mm는 우리 가정 → 면 바닥 940 × 480 (설정서 "약 940 × 480")
    // (예전: 아티팩트 1200×600·3단 → 정사각형 900×900·3단)
    public static readonly RackSpec Gtp = new(102f, 102f, 4f, 2f, 2f, 2f, 30f, 4f,
        new[] { 50f, 35f, 25f, 25f, 25f }, new[] { 150f, 100f, 50f, 50f, 50f });

    // TODO(팀 확정) 설정서: 선반 자체 무게 120 kg, 물품 합 400 kg (P500R 600 kg − 120 − 충격 여유 80)
    public const float ShelfWeightKg = 120f;
    public const float MaxGoodsKg = 400f;

    public int Levels => levelHeightsCm.Length;
    public float InnerWidthCm => OuterWidthCm - 2f * PostCm;                          // 94
    /// <summary>면 하나의 깊이 (앞 테두리 안쪽 ~ 칸막이)</summary>
    public float InnerDepthCm => (OuterDepthCm - 2f * EdgeCm - DividerCm) / 2f;     // 48

    public float LevelHeightCm(int level) => levelHeightsCm[level - 1];
    public float LevelLoadKg(int level) => levelLoadKg[level - 1];

    /// <summary>level단(1부터) 바닥 = 선반판 윗면 높이</summary>
    public float FloorTopCm(int level)
    {
        float y = UndersideCm + DeckCm;
        for (int k = 1; k < level; k++) y += levelHeightsCm[k - 1] + DeckCm;
        return y;
    }

    /// <summary>맨 위 덮개 윗면 = 전체 높이</summary>
    public float TotalHeightCm => FloorTopCm(Levels) + levelHeightsCm[Levels - 1] + DeckCm;

    public Vector3 OuterCm => new(OuterWidthCm, TotalHeightCm, OuterDepthCm);

    /// <summary>한 면·한 단의 유효 공간 크기 [x, y, z] cm (면 기준 좌표)</summary>
    public Vector3 LevelInnerCm(int level) => new(InnerWidthCm, LevelHeightCm(level), InnerDepthCm);

    /// <summary>면 기준 좌표 → 랙 로컬 회전 (A = 그대로, B = Y 180°)</summary>
    public static Quaternion FaceRotation(int face) => Quaternion.Euler(0f, face == 1 ? 180f : 0f, 0f);

    /// <summary>face면 level단 유효 공간의 왼쪽 앞 바닥 모서리 (랙 pivot 기준, cm)</summary>
    public Vector3 LevelOriginCm(int level, int face = 0) =>
        FaceRotation(face) * new Vector3(-InnerWidthCm / 2f, 0f, -(DividerCm / 2f + InnerDepthCm)) + Vector3.up * FloorTopCm(level);

    /// <summary>면 기준 좌표(cm, 원점 = 왼쪽 앞 바닥) → 랙 로컬(cm)</summary>
    public Vector3 FaceToRackCm(int level, int face, Vector3 faceCm) => LevelOriginCm(level, face) + FaceRotation(face) * faceCm;

    public float TotalLevelHeightCm
    {
        get { float h = 0f; foreach (float l in levelHeightsCm) h += l; return h; }
    }

    /// <summary>랙 전체 유효 부피 (cm³, 양면). 선반 기준 부피 활용률의 분모</summary>
    public float UsableVolumeCm3 => InnerWidthCm * InnerDepthCm * Faces * TotalLevelHeightCm;

    /// <summary>"150/100/50/50/50" 같은 표시용 문자열</summary>
    public string LevelsText(bool loads) => string.Join("/", System.Array.ConvertAll(loads ? levelLoadKg : levelHeightsCm, v => (loads ? v : v * 10f).ToString("0")));

    /// <summary>
    /// AGV가 이 랙 밑에 들어가서 들 수 있는가. 로봇은 다리 사이(기둥 안쪽 폭)로 들어가 반대쪽 다리 사이로 나갈 수 있으므로
    /// 폭만 다리 사이에 맞으면 되고, 길이는 선반 바깥보다 길지만 않으면 된다. reason에 이유·여유를 적는다.
    /// </summary>
    public bool AgvFits(out string reason)
    {
        float gap = InnerWidthCm;                                    // 다리 사이 (정사각형이라 두 방향 같음)
        float widthGap = (gap - AgvSpec.WidthCm) / 2f;              // 한쪽 여유
        float overhang = (AgvSpec.LengthCm - OuterDepthCm) / 2f;    // 선반 밖으로 나오는 길이 (음수면 안쪽)
        float liftReach = AgvSpec.LiftTopCm + AgvSpec.LiftTravelCm;

        if (gap < AgvSpec.MinShelfGapCm)
            reason = $"다리 사이 {gap} cm가 로봇 최소 요구 {AgvSpec.MinShelfGapCm} cm보다 좁음";
        else if (widthGap < AgvSpec.SideClearanceCm)
            reason = $"폭 {AgvSpec.WidthCm} cm가 다리 사이 {gap} cm에 안 들어감";
        else if (overhang > 0f)
            reason = $"길이 {AgvSpec.LengthCm} cm가 선반 {OuterDepthCm} cm보다 {overhang:0.#} cm씩 나옴";
        else if (AgvSpec.LiftTopCm >= UndersideCm)
            reason = $"리프트 {AgvSpec.LiftTopCm} cm가 선반 밑면 {UndersideCm} cm보다 높아 밑으로 못 들어감";
        else if (liftReach <= UndersideCm)
            reason = $"리프트를 올려도 {liftReach} cm라 밑면 {UndersideCm} cm에 안 닿음";
        else
        {
            reason = $"가능 · 여유 폭 {widthGap:0.#} cm · 길이 안쪽 {-overhang:0.#} cm · 들림 {liftReach - UndersideCm:0.#} cm";
            return true;
        }
        return false;
    }
}
