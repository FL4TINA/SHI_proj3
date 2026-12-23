using System.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// StreamingAssets/shipyard/{name}.json (OGC 2026 문제 파일)을 UnityWebRequest로 읽는다.
/// WebGL에서는 파일을 직접 못 열므로 MockDataSource와 같은 방식으로 내려받는다.
/// </summary>
public static class ShipyardData
{
    public const string Folder = "shipyard";

    static string Url(string file)
    {
        string root = Application.streamingAssetsPath;
        if (!root.Contains("://")) root = new System.Uri(root).AbsoluteUri;   // 에디터: 디스크 경로 → file:/// URL
        return root + "/" + Folder + "/" + file;
    }

    public static async Task<ShipyardProblemDto> LoadProblem(string name)
    {
        string url = Url(name + ".json");
        using var request = UnityWebRequest.Get(url);
        await request.SendWebRequest();
        if (request.result != UnityWebRequest.Result.Success)
            throw new System.IO.IOException($"문제 파일 로딩 실패: {url}\n{request.error}");
        return Parse(request.downloadHandler.text);
    }

    public static ShipyardProblemDto Parse(string json) => JsonConvert.DeserializeObject<ShipyardProblemDto>(json);

    /// <summary>풀이를 원본 형식(solution["operations"])의 JSON 문자열로 (대회 검사 도구에 그대로 넣을 수 있게)</summary>
    public static string ToJson(ShipyardSolutionDto solution) =>
        JsonConvert.SerializeObject(solution, Formatting.Indented, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
}
