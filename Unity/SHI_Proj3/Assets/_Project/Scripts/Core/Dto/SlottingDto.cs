// 진열 JSON (StreamingAssets/mock/slotting.json 의 배열 원소 하나)

[System.Serializable]
public class SlottingDto
{
    public string item_id;
    public string shelf;          // "P-0217"
    public string cell;           // "L3-C2"
    public float[] cell_size_cm;  // [x, y, z]
    public string zone;           // "ambient" (냉동 "cold"는 지금 다루지 않음)

    // P10 3단계 (추가 필드). 없으면 qty 1 · layers 1로 본다 (예전 mock과 호환)
    public int qty;               // 이 칸에 넣은 낱개 수
    public int layers;            // 쌓은 층수 (눕혀서 짧은 변 높이로)

    // 양면 선반 (2026-12-07 추가). 없으면 A면
    public string face;           // "A"(앞, −z 쪽에서 꺼냄) | "B"(뒤)

    public int Qty => qty > 0 ? qty : 1;
    public int Face => face == "B" ? 1 : 0;
    public int Layers => layers > 0 ? layers : 1;
}
