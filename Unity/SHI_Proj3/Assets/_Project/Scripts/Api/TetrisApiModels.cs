// FastAPI 요청·응답 형식 (JsonUtility 용). 서버 쪽 정의: backend/app/schemas.py
using System;

namespace Tetris.Api
{
    [Serializable]
    public class RunCreate
    {
        public string name;
        public string placement_mode; // "grid"(칸 배치) | "area"(면적 배치)
        public string rule;           // "baseline"(기존·단순 규칙) | "ours"(우리 알고리즘)
        public int seed;
        public int sim_days;
        public string note = "";
    }

    [Serializable]
    public class RunOut
    {
        public int id;
        public string name;
        public string placement_mode;
        public string rule;
        public string status;
    }

    [Serializable]
    public class RunFinish
    {
        public string status = "finished"; // "finished" | "failed"
        public int last_sim_day;
    }

    [Serializable]
    public class Candidate
    {
        public int rank;      // 0 이 가장 좋은 후보
        public float x;       // 블록 중심 월드 X
        public float z;       // 블록 중심 월드 Z
        public float width;   // X 방향 길이(m)
        public float length;  // Z 방향 길이(m)
        public bool rotated;  // 90° 돌려 놓는 후보인지
        public float score;   // 0~1, 주변에 빈틈 없이 붙을수록 높음
    }

    [Serializable]
    public class PredictOut
    {
        public int prediction_id;
        public string mode;           // "model" | "heuristic"(모델 파일 없음)
        public string model_version;
        public float block_width_m;
        public float block_length_m;
        public string block_size_source; // "request" | "model"
        public float free_area_m2;
        public float free_ratio;
        public Candidate[] candidates;
        public float latency_ms;
    }

    [Serializable]
    public class PlacementIn
    {
        public int sim_day;
        public string block_id;
        public string yard;          // 예: "정규-서쪽", "정규-동쪽1", "정규-동쪽2", "임시"
        public float x;
        public float z;
        public float width;
        public float length;
        public bool rotated;
        public int prediction_id;    // 0 = 없음
        public int candidate_rank = -1; // -1 = 모델 후보가 아닌 자리
    }

    [Serializable]
    public class PlacementBatch { public PlacementIn[] items; }

    [Serializable]
    public class DepartureIn { public string block_id; public int sim_day; }

    [Serializable]
    public class DepartureBatch { public DepartureIn[] items; }

    [Serializable]
    public class MetricIn
    {
        public int sim_day;
        public int blocks_in_yard;
        public float utilization;      // 0~1
        public int temp_yard_blocks;   // 그날 임시 적치장에 있는 블록 수
        public int paint_wait_blocks;  // 자리가 없어 도장 셀에서 기다린 블록 수
        public float penalty;          // 그날 벌점 (임시 1점/일, 도장 대기 10점 등 Unity에서 계산)
        public int rehandles;          // 앞 블록에 막혀 먼저 옮긴 횟수
        public float distance_m;       // 그날 운반 거리 합
    }

    [Serializable]
    public class MetricBatch { public MetricIn[] items; }

    [Serializable]
    public class SavedCount { public int saved; }
}
