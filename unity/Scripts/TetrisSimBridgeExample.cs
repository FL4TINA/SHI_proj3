// 시뮬레이터와 API를 잇는 흐름 예시. 팀 시뮬레이터 코드의 해당 지점에서 같은 순서로 부르면 됨.
//
//   시뮬레이션 시작   → CreateRun
//   블록이 도착할 때  → 드론뷰 캡처 → Predict → 후보 표시 → (배치 알고리즘이 최종 자리 결정) → PostPlacements
//   블록이 반출될 때  → PostDepartures
//   하루가 끝날 때    → PostMetrics
//   시뮬레이션 끝     → FinishRun
using System;
using System.Collections;
using UnityEngine;

namespace Tetris.Api
{
    public class TetrisSimBridgeExample : MonoBehaviour
    {
        public DroneCapture drone;
        public CandidateMarkers markers;

        [Header("실험 설정")]
        public string runName = "실험";
        public string placementMode = "area"; // grid | area
        public string rule = "ours";          // baseline | ours
        public int seed = 0;
        public int simDays = 1095;            // 3개년

        public int RunId { get; private set; }
        public PredictOut LastPrediction { get; private set; }

        TetrisApiClient Api => TetrisApiClient.Instance;

        IEnumerator Start()
        {
            yield return Api.CreateRun(
                new RunCreate { name = runName, placement_mode = placementMode, rule = rule, seed = seed, sim_days = simDays },
                run => { RunId = run.id; Debug.Log($"[Sim] run #{run.id} 시작"); });
        }

        /// <summary>블록이 적치장에 들어오려 할 때. chooseFinal 은 팀 배치 알고리즘(후보를 보고 최종 자리 결정).</summary>
        public IEnumerator OnBlockArrive(int simDay, string blockId, float widthM, float lengthM,
            Func<PredictOut, PlacementIn> chooseFinal)
        {
            yield return null; // 블록·카메라가 그려진 뒤 캡처
            var png = drone.CapturePng();
            var view = drone.CurrentView();

            PredictOut pred = null;
            yield return Api.Predict(png, view, RunId, simDay, blockId, widthM, lengthM, p => pred = p);
            LastPrediction = pred;
            if (pred != null && markers != null) markers.Show(pred.candidates);

            // 서버가 안 되면 pred == null → 알고리즘이 후보 없이 자리를 정하게 함
            var final = chooseFinal(pred);
            if (final == null) yield break;
            final.sim_day = simDay;
            final.block_id = blockId;
            if (pred != null) final.prediction_id = pred.prediction_id;

            yield return Api.PostPlacements(RunId, new[] { final });
            if (markers != null) markers.Clear();
        }

        public IEnumerator OnBlockDepart(int simDay, string blockId)
            => Api.PostDepartures(RunId, new[] { new DepartureIn { block_id = blockId, sim_day = simDay } });

        public IEnumerator OnDayEnd(MetricIn metric) => Api.PostMetrics(RunId, new[] { metric });

        public IEnumerator OnSimEnd(int lastDay) => Api.FinishRun(RunId, lastDay);

        // 예: 모델 1번 후보를 그대로 쓰는 가장 단순한 chooseFinal
        public static PlacementIn TakeBest(PredictOut pred, string yard)
        {
            if (pred == null || pred.candidates == null || pred.candidates.Length == 0) return null;
            var c = pred.candidates[0];
            return new PlacementIn { yard = yard, x = c.x, z = c.z, width = c.width, length = c.length, rotated = c.rotated, candidate_rank = c.rank };
        }
    }
}
