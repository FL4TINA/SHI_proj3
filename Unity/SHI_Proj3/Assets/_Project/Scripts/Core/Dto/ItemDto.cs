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

    // P10 3단계 (진열용으로 추가한 필드. 없는 JSON은 빈 값/0으로 들어온다)
    public string name;         // 표시 이름 "생수 2L 6입"
    public string grade;        // 출고 빈도 ABC 등급 "A" | "B" | "C"
    public int qty;             // 입고 수량 (낱개)

    // 2026-12-07 추가: 액체류는 세워서 진열 (설정서 규칙 5). 데이터에 액체 플래그가 없어 상품명으로 분류한 값
    public bool liquid;

    // 2026-12-09 추가: 팀 모델 출력 (data/team/2026-12-08/README.md). 필드 추가만, 기존 이름은 그대로
    //   category = 대분류 폴더 번호 1~11 (04 없음), category_minor = 모델 중분류 번호 (입고·출고 체계 다름)
    //   출고는 분류·확신도가 null → JsonUtility는 null을 0으로 읽는다 (그래서 확신도 경고는 입고만 본다)
    public int category_minor;
    public string category_name;     // "가공식품 / 조미료"
    public float[] dims_spread_cm;   // 사진 6장 예측의 표준편차 cm [긴, 중간, 짧은]. 클수록 예측이 흔들림
    public int n_images;
    public string item_folder;       // AI Hub 원본 물품 폴더
    // 테스트 데이터의 정답 (검수 패널 "예측 vs 실제"용. 실서비스에는 없음)
    public float[] dims_true_cm;
    public int category_true;
    public int category_minor_true;

    public const float LowConfidenceThreshold = 0.6f;   // 팀 확인 (2026-12-08): 경고 25%, 경고 물품 정확도 42% vs 통과 92%
    public bool IsOutbound => station == "outbound";
    // 프로퍼티는 JsonUtility가 무시하므로 계산용으로 써도 안전. 출고는 분류를 안 하므로 경고 없음
    public bool IsLowConfidence => !IsOutbound && confidence < LowConfidenceThreshold;
}
