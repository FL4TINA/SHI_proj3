// 진열 JSON (StreamingAssets/mock/slotting.json 의 배열 원소 하나)

[System.Serializable]
public class SlottingDto
{
    public string item_id;
    public string shelf;          // "P-0217"
    public string cell;           // "L3-C2"
    public float[] cell_size_cm;  // [x, y, z]
    public string zone;           // "ambient" | "cold"
}
