/// <summary>
/// 가상 조선소 블록 계획 JSON (StreamingAssets/shipyard/site_plan.json). 시각은 모두 "시뮬레이션 시작부터 분".
/// TODO(팀 확정): 형식은 우리 mock 제안. 팀의 공정 일정·적치 배치 결과가 나오면 필드 이름을 맞춘다
///
/// {
///   "plan_id": "SITE-MOCK-01",
///   "blocks": [
///     { "block_id": "B-003", "in_yard_at_start": true,  "release_min": 0,  "ship_out_min": 95,  "yard_slot": "" },
///     { "block_id": "B-018", "in_yard_at_start": false, "release_min": 0,  "ship_out_min": 260, "yard_slot": "C-2S" }
///   ]
/// }
/// - in_yard_at_start: 시작할 때 이미 적치장에 있는 블록 (장면에 구워 둔 블록과 block_id로 맞춤)
/// - release_min: 대조립을 시작해도 되는 시각 (조립 칸이 비어 있어야 실제로 시작)
/// - ship_out_min: 탑재하러 적치장에서 나가야 하는 시각 (납기). 늦게 나가면 지연으로 셈
/// - yard_slot: 적치 최적화가 정한 칸 이름 (예: "C-07" = 남쪽에서 3줄 7열). 비우면 시뮬레이션의 칸 고르기 규칙을 씀
/// </summary>
[System.Serializable]
public class SitePlanDto
{
    public string plan_id;
    public string start_date;   // 생산 일정 v0.3 (2026-12-16): 1일차 날짜 yyyy-MM-dd (날씨 달력). 비우면 SiteWeather 기본값
    public float start_hour;    // 시작 시각 (일정은 08:00)
    public SitePlanBlockDto[] blocks;
}

[System.Serializable]
public class SitePlanBlockDto
{
    public string block_id;
    public bool in_yard_at_start;
    public float release_min;
    public float ship_out_min;
    public string yard_slot;

    // ── 생산 일정 (tools/schedule/xlsx_to_plan.py). 비어 있으면(옛 mock) 크기는 카탈로그 규칙으로 뽑고 조립 · 도장 시간은 기본값 ──
    public float length_m, breadth_m;   // v0.5 (2026-12-21): 블록 길이 L · 폭 B m (크기 코드 · 모양 없음, 명세 6장 뽑기 규칙으로 만든 값)
    public string size_code;      // v0.3: 옛 크기 코드 (v0.5에서는 비어 있음, 안 씀)
    public string size_class;     // S · M · L (바닥 넓이 180 · 300 m² 기준)
    public int shape;             // v0.3: 옛 모양 번호 (v0.5에서는 0, 안 씀)
    public bool curved, upright;  // v0.3: 곡블록 · 세워서 적치 (v0.5에서는 없음, 안 씀)
    public string allowed_yards;  // 들어갈 수 있는 야적장 "W|E1|E2|T"
    public bool initial_wip;      // 시작할 때 이미 조립 중 (asm_hours = 남은 시간)
    public float asm_hours, paint_hours, height_m, weight_t;
    public string load_phase;     // normal 보통 · peak 혼잡
}
