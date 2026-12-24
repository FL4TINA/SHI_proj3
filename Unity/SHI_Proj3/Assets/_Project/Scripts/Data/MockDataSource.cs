using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// StreamingAssets/mock/*.json 을 UnityWebRequest로 읽는 IDataSource 구현.
///
/// 왜 File.ReadAllText가 아닌가:
///  WebGL 게임은 브라우저 안에서 돈다. StreamingAssets는 웹 서버에 파일로 올라가 있으므로
///  "인터넷 주소로 내려받기"를 해야 한다. UnityWebRequest는 에디터(로컬 파일)와
///  WebGL(https 주소) 양쪽을 같은 코드로 처리한다.
/// </summary>
public class MockDataSource : IDataSource
{
    /// <summary>loading.json에 들어 있는 기본 롤테이너 id</summary>
    public const string DefaultContainer = "RC-01";

    readonly string baseUrl;   // .../StreamingAssets/mock

    public MockDataSource()
    {
        string root = Application.streamingAssetsPath;

        // 에디터·PC: "D:/.../StreamingAssets" 같은 디스크 경로 → "file:///D:/..." URL로 바꿔 준다
        // WebGL: 이미 "https://.../StreamingAssets" 라서 그대로
        if (!root.Contains("://"))
            root = new System.Uri(root).AbsoluteUri;

        // Path.Combine 금지: Windows에서 "\"가 섞여 URL이 깨진다. 항상 "/"로 잇는다
        baseUrl = root + "/mock";
    }

    /// <summary>파일 하나를 내려받아 문자열로. 다운로드 코드는 여기 한 곳에만 둔다</summary>
    async Task<string> LoadText(string fileName)
    {
        string url = baseUrl + "/" + fileName;

        // UnityWebRequest는 네이티브 자원을 쥐고 있으므로 다 쓰면 Dispose → using
        using var request = UnityWebRequest.Get(url);

        // 여기서 함수가 "책갈피를 꽂고" 빠져나간다. 게임은 계속 프레임을 그리고,
        // 다운로드가 끝나면 다음 줄부터 메인 스레드에서 이어서 실행된다. (Unity 6은 바로 await 가능)
        // ※ Task.Run 금지: 새 스레드를 만들어 WebGL에서 동작하지 않는다
        await request.SendWebRequest();

        if (request.result != UnityWebRequest.Result.Success)
            throw new System.IO.IOException($"mock 로딩 실패: {url}\n{request.error}");

        return request.downloadHandler.text;
    }

    public async Task<LoadingPlanDto> GetLoadingPlan(string containerId)
    {
        // 기본 계획(RC-01)은 loading.json. 다른 id는 loading_{id}.json (P7 테스트용 RC-98, RC-99 …)
        string file = string.IsNullOrEmpty(containerId) || containerId == DefaultContainer
            ? "loading.json"
            : $"loading_{containerId}.json";
        string json = await LoadText(file);
        var plan = JsonUtility.FromJson<LoadingPlanDto>(json);   // 최상위가 { } 객체 → 바로 변환

        // placements가 비어 있으면 대부분 DTO 필드 이름이 JSON 키와 다른 경우
        if (plan?.placements == null || plan.placements.Length == 0)
            Debug.LogWarning($"{file}: placements가 비어 있음. LoadingPlanDto 필드 이름을 확인하세요.");

        return plan;
    }

    public async Task<ItemDto[]> GetItems(string station)
    {
        string json = await LoadText("items.json");
        var all = JsonUtil.FromJsonArray<ItemDto>(json);           // 최상위가 [ ] 배열 → 도우미로
        return all.Where(i => i.station == station).ToArray();
    }

    public async Task<SlottingDto[]> GetSlotting()
        => JsonUtil.FromJsonArray<SlottingDto>(await LoadText("slotting.json"));

    public async Task<PackingDto[]> GetPacking()
        => JsonUtil.FromJsonArray<PackingDto>(await LoadText("packing.json"));

    public async Task<BoxSizeDto[]> GetBoxSizes()
        => JsonUtility.FromJson<BoxSizesDto>(await LoadText("box_sizes.json")).boxes;
}
