using UnityEngine;

/// <summary>
/// 적치장 점검 드론과 무인 스테이션 규격 (2026-12-14). Blender 원본 blender/drone.blend → Art/Models/SM_InspectionDrone.fbx, SM_DroneDock.fbx.
/// 실제 기종이 정해진 게 아니라 가상 규격이다: 대각 축간 거리 85 cm급 산업용 쿼드콥터, 1.4 m 상자형 스테이션.
/// 순찰 고도·속도는 우리가 정한 값이라 TODO(팀 확정).
/// </summary>
public static class DroneSpec
{
    // ---- 기체 (cm, [x, y, z] = 폭, 높이, 깊이) ----
    public static readonly Vector3 BodyCm = new Vector3(25f, 15f, 35f);      // 동체
    public const float MotorDiagonalCm = 85f;                                 // 대각 모터 축 사이 거리
    public const float PropDiameterCm = 38f;
    public static readonly Vector3 OverallCm = new Vector3(94.7f, 38.3f, 82.2f);   // 프로펠러 포함 외곽 (FBX 측정값)
    public const float GimbalPitchMin = -90f, GimbalPitchMax = 20f;           // 아래 −90°(수직) ~ 위 20°

    // ---- 스테이션 (cm) ----
    public static readonly Vector3 DockCm = new Vector3(140f, 80f, 140f);
    public const float PadRaisedCm = 80f;      // 패드를 올렸을 때 윗면 높이 (드론 착륙면)
    public const float PadStowedCm = 35f;      // 내렸을 때 (드론을 품고 문 닫힘)
    public const float DoorTravelCm = 70f;     // 문 한 짝이 옆으로 빠지는 거리

    // ---- 비행 (m, m/s) TODO(팀 확정) ----
    public const float PatrolAltitude = 15f;   // 적치장 위 점검 고도 (블록 최고 5 m + 10 m)
    public const float TransitClearance = 8f;  // 이동 구간: 경로 위 가장 높은 건물 + 이만큼
    public const float CruiseSpeed = 8f, ManualSpeed = 6f, ClimbSpeed = 3f, YawSpeed = 90f;
    public const float MaxAltitude = 120f;     // 항공안전법 기준 150 m 미만, 여유를 둠

    // ---- 정사영상 촬영 (2026-12-14) TODO(팀 확정) ----
    // 격자 경로로 날며 수직 아래 사진을 겹치게 찍는다. 앞뒤 70~80 %, 옆 60~70 %가 사진측량에서 흔히 쓰는 값
    public const float SurveyAltitude = 50f;         // 땅 위 (m). 화각 50°·4:3이면 사진 한 장이 땅 62 × 47 m
    public const float SurveySpeed = 8f;             // 줄 위 비행 속도 (m/s)
    public const float FrontOverlap = 0.75f, SideOverlap = 0.65f;
    public const int PhotoWidthPx = 1024, PhotoHeightPx = 768;   // 촬영 해상도 (4:3)
}
