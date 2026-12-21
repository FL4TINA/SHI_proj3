// Unity ↔ FastAPI REST 클라이언트. 에디터·WebGL 빌드 둘 다 동작 (UnityWebRequest 사용).
//
// 사용: 빈 GameObject 에 붙이고 apiBaseUrl 설정.
//   - Unity 에디터 / npm run dev 대시보드:  http://localhost:8000
//   - nginx 빌드본(:8080) 안에서 돌 때:     비워 두면 같은 주소의 /api 사용
using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Tetris.Api
{
    public class TetrisApiClient : MonoBehaviour
    {
        public static TetrisApiClient Instance { get; private set; }

        [Tooltip("FastAPI 주소. 비우면 페이지와 같은 주소(WebGL 빌드본 전용)")]
        public string apiBaseUrl = "http://localhost:8000";
        public int timeoutSeconds = 30;
        public bool logRequests = true;
        /// <summary>마지막 요청의 HTTP 상태 코드 (0 = 서버에 닿지 못함)</summary>
        public long LastStatus { get; private set; }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        string Url(string path) => (apiBaseUrl ?? "").TrimEnd('/') + path;

        // ---------- 시뮬레이션 ----------
        public IEnumerator CreateRun(RunCreate body, Action<RunOut> onDone, Action<string> onError = null)
            => PostJson("/api/runs", body, onDone, onError);

        public IEnumerator FinishRun(int runId, int lastSimDay, Action<RunOut> onDone = null, Action<string> onError = null, string status = "finished")
            => PostJson($"/api/runs/{runId}/finish", new RunFinish { status = status, last_sim_day = lastSimDay }, onDone, onError);

        // ---------- 비전 모델: 드론뷰 이미지 → 후보 자리 ----------
        /// <param name="png">DroneCapture.CapturePng() 결과</param>
        /// <param name="blockWidth">놓을 블록 가로(m). 0 이면 모델이 예측한 크기 사용</param>
        public IEnumerator Predict(
            byte[] png, DroneCapture.View view, int runId, int simDay, string blockId,
            float blockWidth, float blockLength, Action<PredictOut> onDone, Action<string> onError = null,
            int topK = 5, float cellM = 1f, float marginM = 0f)
        {
            var form = new WWWForm();
            form.AddBinaryData("image", png, "drone.png", "image/png");
            form.AddField("view_width_m", F(view.widthM));
            form.AddField("view_height_m", F(view.heightM));
            form.AddField("center_x", F(view.centerX));
            form.AddField("center_z", F(view.centerZ));
            form.AddField("block_width_m", F(blockWidth));
            form.AddField("block_length_m", F(blockLength));
            form.AddField("run_id", runId);
            form.AddField("sim_day", simDay);
            form.AddField("block_id", blockId ?? "");
            form.AddField("top_k", topK);
            form.AddField("cell_m", F(cellM));
            form.AddField("margin_m", F(marginM));

            using var req = UnityWebRequest.Post(Url("/api/predict"), form);
            yield return Send(req, onDone, onError);
        }

        // ---------- 결과 저장 ----------
        public IEnumerator PostPlacements(int runId, PlacementIn[] items, Action<SavedCount> onDone = null, Action<string> onError = null)
            => PostJson($"/api/runs/{runId}/placements", new PlacementBatch { items = items }, onDone, onError);

        public IEnumerator PostDepartures(int runId, DepartureIn[] items, Action<SavedCount> onDone = null, Action<string> onError = null)
            => PostJson($"/api/runs/{runId}/departures", new DepartureBatch { items = items }, onDone, onError);

        public IEnumerator PostMetrics(int runId, MetricIn[] items, Action<SavedCount> onDone = null, Action<string> onError = null)
            => PostJson($"/api/runs/{runId}/metrics", new MetricBatch { items = items }, onDone, onError);

        // ---------- 공통 ----------
        IEnumerator PostJson<TReq, TRes>(string path, TReq body, Action<TRes> onDone, Action<string> onError)
        {
            var json = JsonUtility.ToJson(body);
            using var req = new UnityWebRequest(Url(path), "POST")
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json)),
                downloadHandler = new DownloadHandlerBuffer(),
            };
            req.SetRequestHeader("Content-Type", "application/json");
            yield return Send(req, onDone, onError);
        }

        IEnumerator Send<TRes>(UnityWebRequest req, Action<TRes> onDone, Action<string> onError)
        {
            req.timeout = timeoutSeconds;
            if (logRequests) Debug.Log($"[API] {req.method} {req.url}");
            yield return req.SendWebRequest();
            LastStatus = req.responseCode;

            if (req.result != UnityWebRequest.Result.Success)
            {
                var msg = $"[API] {req.method} {req.url} 실패: {req.responseCode} {req.error}\n{req.downloadHandler?.text}";
                Debug.LogWarning(msg);
                onError?.Invoke(msg);
                yield break;
            }
            if (onDone != null)
            {
                var text = req.downloadHandler.text;
                onDone(string.IsNullOrEmpty(text) ? default : JsonUtility.FromJson<TRes>(text));
            }
        }

        static string F(float v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
