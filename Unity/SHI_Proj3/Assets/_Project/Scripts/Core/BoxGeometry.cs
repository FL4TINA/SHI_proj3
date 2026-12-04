using UnityEngine;

/// <summary>
/// 적재 JSON의 치수·좌표 해석 (순수 계산, MonoBehaviour 아님 → 테스트 쉬움).
/// 모든 값은 cm. m 변환은 호출하는 쪽에서 Units로 한다.
///
/// CLAUDE.md "좌표·단위 규칙":
///  - dims_cm = [긴 L, 중간 M, 짧은 S]. 상자는 눕혀 놓는다(짧은 변이 높이)
///      rot_deg = 0  → (x, y, z) = (L, S, M)
///      rot_deg = 90 → (x, y, z) = (M, S, L)
///  - pos_cm = 롤테이너 내부 원점 기준, 상자의 "최소 모서리" [x, y, z]
/// </summary>
public static class BoxGeometry
{
    // TODO(팀 확정) 원점 = 롤테이너 내부 바닥의 "왼쪽 앞" 모서리.
    //   지금 가정: +x = 오른쪽, +y = 위, +z = 안쪽(뒤). 즉 롤테이너 오브젝트의 로컬 축과 같은 방향.
    //   이 가정이 바뀌면 이 파일과 LoadingPlayer만 고친다.

    /// <summary>dims_cm [L, M, S] + rot_deg → 롤테이너 좌표계에서의 축별 크기 (x, y, z) cm</summary>
    public static Vector3 SizeCm(float[] dims, int rotDeg)
    {
        if (dims == null || dims.Length != 3)
            throw new System.ArgumentException($"dims_cm는 [긴, 중간, 짧은] 3개여야 함: 길이 {dims?.Length.ToString() ?? "null"}");

        float L = dims[0], M = dims[1], S = dims[2];

        switch (rotDeg)
        {
            case 0:  return new Vector3(L, S, M);
            case 90: return new Vector3(M, S, L);
            default: throw new System.ArgumentException($"rot_deg는 0 또는 90만 허용: {rotDeg}");
        }
    }

    /// <summary>최소 모서리 + 크기 → 상자 중심 (cm). Unity Cube는 중심이 transform.position 이라서 필요</summary>
    public static Vector3 CenterCm(Vector3 minCornerCm, Vector3 sizeCm) => minCornerCm + sizeCm * 0.5f;
}
