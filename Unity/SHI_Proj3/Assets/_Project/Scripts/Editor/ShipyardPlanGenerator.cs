using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 메뉴 Tools ▸ Shipyard Site ▸ Generate Mock Plan: 블록 계획 mock JSON(StreamingAssets/shipyard/site_plan.json)을 만든다.
/// 팀의 공정 일정·적치 결과가 오기 전까지 C 단계를 끝까지 돌려 보기 위한 것 (시드 고정이라 다시 만들어도 같음).
///  - 처음 적치장 블록: 열린 장면에 구워 둔 블록(SiteBlockInfo)의 번호를 그대로 쓰고, 반출 시각은 20분 ~ 6시간 뒤
///  - 새 블록 (v1.2, 2026-12-15 조립 자리 48개): 자리 하나 조립 8시간 → 10분마다 하나씩 조립 시작 가능.
///            처음 48개는 0 전에 시작한 것(공장이 돌던 상태)이라 release_min이 음수, 0부터 10분마다 하나씩 조립이 끝난다.
///            반출 시각 = 조립 시작 가능 시각 + 조립 8시간 + 도장 · 운반(약 1시간, v1.2 느린 속도) + 적치 1 ~ 5시간
///  - yard_slot은 비움 (적치 최적화 결과가 없으니 시뮬레이션 규칙으로 고름)
/// </summary>
public static class ShipyardPlanGenerator
{
    const string OutPath = "Assets/StreamingAssets/shipyard/site_plan.json";
    const int Seed = 20261211;
    const int NewBlocks = 240;
    const float AssemblyMin = 8f * 60f;                                        // ShipyardSim.assemblyTimePerPosition과 같게
    const float ReleaseEveryMin = AssemblyMin / ShipyardSiteLayout.AssemblyPositions;   // 10분
    const float ProcessMin = 60f;

    [MenuItem("Tools/Shipyard Site/Generate Mock Plan")]
    public static string Generate()
    {
        var rnd = new System.Random(Seed);
        var blocks = new List<SitePlanBlockDto>();

        var infos = Object.FindObjectsByType<SiteBlockInfo>(FindObjectsInactive.Include);
        // 처음 적치장 블록이 없으면(2026-12-14부터 빈 채로 시작) 새 블록만
        int maxId = 0;
        var ids = new List<string>();
        foreach (var info in infos) ids.Add(info.Id);
        ids.Sort(System.StringComparer.Ordinal);
        foreach (var id in ids)
        {
            blocks.Add(new SitePlanBlockDto
            {
                block_id = id, in_yard_at_start = true, release_min = 0f,
                ship_out_min = Round(20f + (float)rnd.NextDouble() * 340f), yard_slot = "",
            });
            if (int.TryParse(id.Replace("B-", ""), out int n)) maxId = Mathf.Max(maxId, n);
        }

        for (int i = 0; i < NewBlocks; i++)
        {
            float release = Round((i - ShipyardSiteLayout.AssemblyPositions) * ReleaseEveryMin);
            float stay = 60f + (float)rnd.NextDouble() * 240f;
            blocks.Add(new SitePlanBlockDto
            {
                block_id = $"B-{maxId + 1 + i:000}", in_yard_at_start = false, release_min = release,
                ship_out_min = Round(release + AssemblyMin + ProcessMin + stay), yard_slot = "",
            });
        }

        var plan = new SitePlanDto { plan_id = "SITE-MOCK-02", blocks = blocks.ToArray() };
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(OutPath));
        System.IO.File.WriteAllText(OutPath, JsonUtility.ToJson(plan, true));
        AssetDatabase.ImportAsset(OutPath);
        string msg = $"계획 저장: 처음 적치 {ids.Count} + 새 블록 {NewBlocks} → {OutPath}";
        Debug.Log("[ShipyardSite] " + msg);
        return msg;
    }

    static float Round(float m) => Mathf.Round(m * 10f) / 10f;
}
