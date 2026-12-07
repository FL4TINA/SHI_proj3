using UnityEngine;

/// <summary>
/// 단위 변환은 오직 여기서만 한다. (CLAUDE.md: "JSON은 cm, Unity는 m. 변환은 Units.CmToM() 한 곳에서만")
/// 다른 파일에서 "/ 100", "* 0.01" 같은 숫자를 직접 쓰지 않는다.
/// </summary>
public static class Units
{
    /// <summary>1 cm = 0.01 m</summary>
    public const float MetersPerCm = 0.01f;

    /// <summary>cm → m (스칼라)</summary>
    public static float CmToM(float cm) => cm * MetersPerCm;

    /// <summary>cm → m (벡터, x/y/z 각각)</summary>
    public static Vector3 CmToM(Vector3 cm) => cm * MetersPerCm;

    /// <summary>m → cm (Unity에서 잰 거리를 JSON·지표 단위로 돌려줄 때)</summary>
    public static float MToCm(float m) => m / MetersPerCm;
    public static Vector3 MToCm(Vector3 m) => m / MetersPerCm;

    /// <summary>JSON의 [x, y, z] 배열(cm) → Vector3(cm). 단위는 바꾸지 않는다</summary>
    public static Vector3 ToVector3(float[] xyz)
    {
        // 조용히 0을 넣으면 상자가 원점에 몰려 원인 찾기가 어렵다 → 즉시 예외
        if (xyz == null || xyz.Length != 3)
            throw new System.ArgumentException($"[x, y, z] 배열이 아님: 길이 {xyz?.Length.ToString() ?? "null"}");
        return new Vector3(xyz[0], xyz[1], xyz[2]);
    }
}
