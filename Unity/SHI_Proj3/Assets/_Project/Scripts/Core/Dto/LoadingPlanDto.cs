// 적재 JSON (StreamingAssets/mock/loading.json) ↔ C# 클래스
//
// JsonUtility 규칙 (이걸 어기면 값이 전부 0 / null 로 들어온다)
//  - 클래스에 [System.Serializable]
//  - public "필드"만 읽는다. 프로퍼티 { get; set; } 는 무시됨
//  - 필드 이름 = JSON 키 이름 (대소문자, 밑줄까지 똑같이). 그래서 C# 관례와 달리 snake_case
//  - JSON 배열 [ ... ] ↔ C# 배열 T[]
//
// 이 파일은 예시로 완성해 두었다. 나머지 DTO(Item/Slotting/Packing)는 이걸 보고 직접 채운다.

[System.Serializable]
public class LoadingPlanDto
{
    public string container;            // "RC-01"
    public string camp;                 // "camp-A"
    public string robot;                // "arm-1"
    public float[] container_inner_cm;  // [x, y, z] 롤테이너 내부 크기
    public PlacementDto[] placements;   // order 순서대로 실행
}

[System.Serializable]
public class PlacementDto
{
    public int order;
    public string parcel;               // "P-001"
    public float[] dims_cm;             // [긴 변, 중간 변, 짧은 변]  ← [x,y,z] 아님! (BoxGeometry에서 해석)
    public float[] pos_cm;              // [x, y, z] 롤테이너 내부 원점 기준, 상자의 최소 모서리
    public int rot_deg;                 // 0 또는 90 (Y축 회전)
    public float weight_kg;
    public bool fragile;
}
