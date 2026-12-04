// 물품 JSON (StreamingAssets/mock/items.json 의 배열 원소 하나). 입고 검수 / 출고 확인 공통
// JsonUtility 규칙: [Serializable] + public 필드 + 필드 이름 = JSON 키

[System.Serializable]
public class ItemDto
{
    public string item_id;      // "8801000000011"
    public string station;      // "inbound" | "outbound"
    public int category;
    public bool irregular;
    public float[] dims_cm;     // [긴, 중간, 짧은]
    public float weight_kg;     // 저울 입력 (예측 아님)
    public bool fragile;
    public bool cold;
    public float confidence;    // 0~1. 0.6 미만이면 대시보드 경고

    public const float LowConfidenceThreshold = 0.6f;
    public bool IsLowConfidence => confidence < LowConfidenceThreshold;   // 프로퍼티는 JsonUtility가 무시하므로 계산용으로 써도 안전
}
