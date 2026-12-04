// 포장 JSON (StreamingAssets/mock/packing.json 의 배열 원소 하나)

[System.Serializable]
public class PackingDto
{
    public string order_id;       // "O-55012"
    public string[] items;        // 담긴 item_id 목록
    public string box;            // "B2"
    public float[] box_size_cm;   // [x, y, z]
    public float fill_ratio;      // 0~1. 0.5 미만이면 과대포장(빈 공간 50% 초과)
}
