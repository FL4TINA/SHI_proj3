using System.Collections.Generic;

/// <summary>
/// 가상 적치장 합성 데이터 규격 (팀 「데이터 설명서 v0.3」). 랜덤화 범위·해상도·클래스는 모두 여기 한 곳.
/// generation_config.json도 이 값으로 만든다 (ToConfig).
///
/// 설명서와 다른 점: Unity Perception 패키지 대신 직접 만든 마스크 렌더(YardCapture)를 쓴다.
///   Perception은 개발 중단 + Unity 6 미지원이라, 설명서 3장의 대안("블록마다 고유 값을 칠하는 셰이더로 한 번 더 렌더링")을 택함.
///   그래서 raw_solo/ 없이 처음부터 최종 형식(16bit 인스턴스, 8bit 의미 분할)으로 저장한다.
/// </summary>
public static class YardSynthSpec
{
    public const string DatasetVersion = "yard_synth_v1";
    public const int Width = 2048, Height = 1536;

    // 카메라: 직교, 수직 촬영
    public const float OrthoMin = 60f, OrthoMax = 90f;   // m (화면 세로의 절반)
    public const float TiltMaxDeg = 3f;
    public static readonly int[] YawSteps = { 0, 90, 180, 270 };
    public const float CameraHeight = 80f;               // 바닥에서 카메라까지 m (직교라 결과에는 영향 없음, 그림자 범위만 결정)
    public const float NoiseSigmaMin = 0.5f, NoiseSigmaMax = 3f;   // RGB 가우스 잡음 (0 ~ 255 기준)

    // 블록
    public static readonly string[] BlockTypes = { "flat", "curved", "l_shape" };
    public const float BlockLengthMin = 8f, BlockLengthMax = 30f;
    public const float BlockRotationMaxDeg = 20f;
    public const float BlockGap = 1.0f;          // 블록 사이 최소 간격 m
    public const float ZoneEdgeMargin = 0.5f;    // 구역 경계선에서 띄우는 거리 m

    // 적치 구역·도로
    public const float OccupancyMin = 0.1f, OccupancyMax = 0.9f;
    public const float RoadWidthMin = 8f, RoadWidthMax = 14f;
    public const float ZoneMinSize = 34f;        // 30 m 블록이 들어가도록
    public const float LZoneChance = 0.25f;      // 일부 L자 구역

    // 바닥·날씨·조명·방해물
    public static readonly string[] GroundTextures = { "concrete", "concrete_wet", "soil", "asphalt" };
    public static readonly string[] Weathers = { "clear", "overcast", "fog", "rain" };
    public const float SunElevationMin = 20f, SunElevationMax = 80f;
    public const int EquipmentMin = 0, EquipmentMax = 6;
    public const int PuddlesMax = 3;

    // test_ood 전용 (학습·검증·테스트 생성에서는 절대 쓰지 않음)
    public static readonly string[] OodBlockTypes = { "superstructure" };
    public static readonly string[] OodGroundTextures = { "snow" };
    public const float OodSunMin = 10f, OodSunMax = 20f;

    public const int BaseSeed = 20261211;

    // 의미 분할 클래스 (최종 픽셀 값)
    public const byte ClsBackground = 0, ClsStorageFree = 1, ClsBlock = 2, ClsRoad = 3, ClsEquipment = 4;

    /// <summary>GSD cm/px = Orthographic Size × 2 × 100 ÷ 이미지 세로</summary>
    public static float Gsd(float orthoSize) => orthoSize * 2f * 100f / Height;

    public static Dictionary<string, object> ToConfig(Dictionary<string, int> splits, string unityVersion) => new()
    {
        ["dataset_version"] = DatasetVersion,
        ["unity_editor"] = unityVersion,
        ["perception_package"] = "not used (custom id-shader mask render, see YardCapture)",
        ["image"] = new { width = Width, height = Height, format = "png" },
        ["camera"] = new
        {
            projection = "orthographic",
            rotation_x_deg = 90,
            ortho_size_m = new[] { OrthoMin, OrthoMax },
            tilt_deg = new[] { 0f, TiltMaxDeg },
            yaw_steps_deg = YawSteps,
            noise_sigma = new[] { NoiseSigmaMin, NoiseSigmaMax },
        },
        ["randomization"] = new
        {
            block_types = BlockTypes,
            block_length_m = new[] { BlockLengthMin, BlockLengthMax },
            block_rotation_deg = new[] { -BlockRotationMaxDeg, BlockRotationMaxDeg },
            occupancy_rate = new[] { OccupancyMin, OccupancyMax },
            ground_textures = GroundTextures,
            sun_elevation_deg = new[] { SunElevationMin, SunElevationMax },
            weather = Weathers,
            equipment_per_image = new[] { EquipmentMin, EquipmentMax },
            puddles = new[] { 0, PuddlesMax },
            road_width_m = new[] { RoadWidthMin, RoadWidthMax },
        },
        ["test_ood_holdout"] = new
        {
            block_types = OodBlockTypes,
            ground_textures = OodGroundTextures,
            sun_elevation_deg = new[] { OodSunMin, OodSunMax },
        },
        ["splits"] = splits,
        ["base_seed"] = BaseSeed,
        ["semantic_classes"] = new object[]
        {
            new { id = 0, name = "background", rgba = new[] { 0, 0, 0, 255 } },
            new { id = 1, name = "storage_free", perception_label = "storage_area", rgba = new[] { 67, 160, 71, 255 } },
            new { id = 2, name = "block", rgba = new[] { 211, 47, 47, 255 } },
            new { id = 3, name = "road", rgba = new[] { 141, 141, 141, 255 } },
            new { id = 4, name = "equipment", rgba = new[] { 251, 192, 45, 255 } },
        },
    };
}
