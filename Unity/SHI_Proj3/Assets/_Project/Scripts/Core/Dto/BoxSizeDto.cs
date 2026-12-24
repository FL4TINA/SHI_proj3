// 규격 상자 JSON (StreamingAssets/mock/box_sizes.json, 팀 전달 2026-12-08 그대로). 필요한 필드만 읽는다

[System.Serializable]
public class BoxSizeDto
{
    public string box;            // "B001"
    public float[] box_size_cm;   // [긴, 중간, 짧은]
    public float volume_cm3;
}

[System.Serializable]
public class BoxSizesDto
{
    public BoxSizeDto[] boxes;
}
