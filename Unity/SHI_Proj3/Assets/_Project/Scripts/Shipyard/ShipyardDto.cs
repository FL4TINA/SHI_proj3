using System.Collections.Generic;

// 조선소 블록 배치 문제 (OGC 2026 「The Grand Shipyard Puzzle」 형식). 이름은 원본 JSON 키 그대로.
// JsonUtility는 다차원 배열(layers = [[[x, y], …], …])을 못 읽으므로 Newtonsoft(JsonConvert)로 읽는다 (ShipyardData).
//
// 좌표: 작업장(bay) 바닥 평면, 원점 = 작업장 왼쪽 아래 모서리, x = 폭(0 ~ width), y = 깊이(0 ~ height).
//   단위는 원본에 없음 → 1 = 1 m로 본다. TODO(팀 확정)
// 시간: 정수 날짜(day). 블록은 [ENTRY, EXIT) 동안 작업장을 차지한다.

public class ShipyardProblemDto
{
    public string name;
    public BayDto[] bays;
    public BlockDto[] blocks;
    public ObjectiveWeights weights;
}

public class BayDto
{
    public int width;    // x 방향 길이
    public int height;   // y 방향 길이 (원본 이름. 높이가 아니라 바닥 깊이다)
}

public class BlockDto
{
    public int release_time;      // 이 날부터 넣을 수 있다
    public int due_date;          // 목표 반출일 (EXIT가 이보다 늦으면 지연)
    public int processing_time;   // 작업 일수 (EXIT − ENTRY ≥ 이 값)
    public int workload;          // 작업량 (작업장 간 불균형 지표)
    public int[] bay_preferences; // 작업장별 선호 점수 (클수록 선호)
    public OrientationDto[] shape;
}

public class OrientationDto
{
    public int orientation;
    /// <summary>층 [아래 → 위][꼭짓점][x, y]. 첫 층 첫 꼭짓점이 기준점 (0, 0)</summary>
    public float[][][] layers;
}

public class ObjectiveWeights
{
    public float w1;   // 지연일 합
    public float w2;   // 작업장 간 작업량 불균형
    public float w3;   // 선호도 손실
}

/// <summary>풀이 한 줄 (원본 solution["operations"][day]의 원소). EXIT는 x, y, orient_idx 없음</summary>
public class BayOperationDto
{
    public string type;       // "ENTRY" | "EXIT"
    public int block_id;
    public int bay_id;
    public int x, y;          // 기준점 위치 (정수)
    public int orient_idx;
}

public class ShipyardSolutionDto
{
    /// <summary>날짜("0", "28" …) → 그날 작업. 같은 날은 EXIT를 모두 먼저, 그다음 ENTRY</summary>
    public Dictionary<string, List<BayOperationDto>> operations = new();
}
