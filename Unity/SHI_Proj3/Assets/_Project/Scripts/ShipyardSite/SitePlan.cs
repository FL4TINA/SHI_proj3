using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// 블록 계획 JSON을 StreamingAssets/shipyard/에서 읽는다 (UnityWebRequest라 WebGL에서도 동작).
/// 파일이 없거나 깨졌으면 null → 시뮬레이션은 계획 없이(B 단계 규칙대로) 돈다
/// </summary>
public static class SitePlan
{
    public const string DefaultFile = "site_plan.json";

    public static async Task<SitePlanDto> Load(string fileName = DefaultFile)
    {
        string root = Application.streamingAssetsPath;
        if (!root.Contains("://")) root = new System.Uri(root).AbsoluteUri;   // 에디터·PC 디스크 경로 → file:/// URL
        string url = root + "/shipyard/" + fileName;
        using var request = UnityWebRequest.Get(url);
        await request.SendWebRequest();
        if (request.result != UnityWebRequest.Result.Success)
        {
            Debug.LogWarning($"[ShipyardSim] 계획 파일 없음 → 계획 없이 진행: {url} ({request.error})");
            return null;
        }
        var plan = JsonUtility.FromJson<SitePlanDto>(request.downloadHandler.text);
        if (plan?.blocks == null || plan.blocks.Length == 0)
        {
            Debug.LogWarning($"[ShipyardSim] 계획 파일에 블록이 없음: {url}");
            return null;
        }
        return plan;
    }
}
