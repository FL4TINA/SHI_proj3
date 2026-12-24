using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 게임 자동 점검. 1) 문제 만들기 · 정산을 여러 시드로 (장면 없이) 2) Play에서 네 단계를 같은 함수로 끝까지 풀어 봄.
/// 에디터 없이: Unity.exe [-batchmode] -projectPath … -executeMethod WarehouseGameTest.Batch (끝나면 스스로 종료, 실패 = 1). 사진은 환경 변수 SHOT_DIR, 화면 글자는 -batchmode를 빼야 찍힘
/// </summary>
[InitializeOnLoad]
public static class WarehouseGameTest
{
    const string Key = "WarehouseGameTest";
    static WarehouseGame game;
    static double next, limit;
    static int shots;

    // Play에서 도메인을 다시 읽는 설정이면 SessionState로 이어 가고, 안 읽는 설정이면 Play()가 바로 건다
    static WarehouseGameTest() { if (SessionState.GetBool(Key, false)) Hook(); }

    static void Hook()
    {
        game = null; shots = 0; next = 0; taken.Clear();
        limit = EditorApplication.timeSinceStartup + 90;
        EditorApplication.update -= Tick; EditorApplication.update += Tick;
    }

    public static void Batch()
    {
        try { WarehouseGameSetup.Build(); Rules(); Play(); }
        catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    [MenuItem("SHI/Game/2 Self Test (rules)")]
    public static void Rules()
    {
        string dir = Application.streamingAssetsPath + "/mock/";
        var items = JsonUtil.FromJsonArray<ItemDto>(File.ReadAllText(dir + "items.json")).Where(i => !i.IsOutbound).ToArray();
        var boxes = JsonUtility.FromJson<BoxSizesDto>(File.ReadAllText(dir + "box_sizes.json")).boxes;

        // 판정 함수 확인 (답을 아는 경우)
        Check(PackingRules.Fits(new[] { 10f, 10f, 10f }, new[] { 10f, 10f, 10f }, new[] { 20f, 10f, 10f }), "두 개 딱 맞음");
        Check(!PackingRules.Fits(new[] { 10f, 10f, 10f }, new[] { 10f, 10f, 10.1f }, new[] { 20f, 10f, 10f }), "0.1 cm 큼");
        var spec = new ContainerSpec();
        var pl = new PlayerPlacementSolver();
        var a = new ParcelDto { parcel = "a", dims_cm = new[] { 50f, 40f, 30f }, weight_kg = 1f, fragile = true };
        var b = new ParcelDto { parcel = "b", dims_cm = new[] { 50f, 40f, 30f }, weight_kg = 5f };
        var task = pl.Solve(new[] { a, b }, spec);
        Check(pl.Place(a, pl.Preview(a, 0, 0, 0)) && pl.Place(b, pl.Preview(b, 30, 0, 0)), "두 개 놓기");
        Check(pl.Placed[1].pos_cm[1] == 30f, "위에 얹힘");
        Check(pl.Preview(a, 60, 0, 0) == null, "옆으로 나감");
        pl.Finish();
        Check(task.IsCompleted, "끝내면 계획이 나옴");
        var bad = GameScoring.Settle(new GameStats { Seconds = 9999 }, task.Result, 2);
        Check(bad.Rows.Any(r => r.Won == GameScoring.Crushed) && bad.Rows.Any(r => r.Won == GameScoring.Collapse) && bad.Rows.Any(r => r.Won == GameScoring.HeavyTop), "파손 · 붕괴 · 무게 벌점");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        double worst = 0; int minTotal = int.MaxValue; float fillMin = 1f, fillMax = 0f; int wrongSum = 0;
        const int N = 100;
        for (int s = 1; s <= N; s++)
        {
            double t0 = sw.Elapsed.TotalMilliseconds;
            var g = GameRound.Generate(items, boxes, s);
            worst = Math.Max(worst, sw.Elapsed.TotalMilliseconds - t0);
            if (s <= 5) Check(GameRound.Generate(items, boxes, s).Lots.Select(l => l.Item.item_id).SequenceEqual(g.Lots.Select(l => l.Item.item_id)), "같은 시드 = 같은 문제");
            foreach (var o in g.Orders) Check(o.Options.Contains(o.Best) && o.Options.Any(x => !PackingRules.Fits(o.TrueDims, x.box_size_cm)), "맞는 상자 · 안 맞는 상자 모두 있음");
            var parcels = g.Orders.Select(o => o.Pack(o.Best)).Concat(g.Coworker).ToArray();
            var plan = GreedyPlacementSolver.SolveNow(parcels, g.Container);
            Check(Metrics.FindOverlaps(plan.placements).Count == 0 && Metrics.FindOutOfBounds(plan.placements, g.Container.InnerCm).Count == 0, "겹침 · 삐져나옴 없음");
            var r = GameScoring.Settle(new GameStats { InspectRight = 6, SlotGood = 6, Seconds = 100 }, plan, parcels.Length);
            Check(plan.placements.Length == parcels.Length && r.Rows.All(x => x.Won > 0), $"시드 {s} 위반 없이 풀림");
            minTotal = Math.Min(minTotal, r.Total); fillMin = Mathf.Min(fillMin, r.FillRatio); fillMax = Mathf.Max(fillMax, r.FillRatio); wrongSum += g.Lots.Count(l => l.IsWrong);
        }
        Debug.Log($"[GameTest] 규칙 통과: {N}판, 만들기 최대 {worst:0} ms, 적재율 {fillMin:P0} ~ {fillMax:P0}, 틀린 예측 평균 {wrongSum / (float)N:0.0} / 6");
    }

    static void Check(bool ok, string what) { if (!ok) throw new Exception("[GameTest] 실패: " + what); }

    /// <summary>켜 둔 에디터에서: Play로 끝까지 풀어 보고 Play만 멈춘다 (에디터는 끄지 않음). 사진은 화면 글자까지 Captures/game 에</summary>
    [MenuItem("SHI/Game/3 Self Test (play)")]
    public static void PlayInEditor()
    {
        if (EditorApplication.isPlaying || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Play();
    }

    static void Play() { SessionState.SetBool(Key, true); EditorSceneManager.OpenScene(WarehouseGameSetup.ScenePath); Hook(); EditorApplication.EnterPlaymode(); }

    static void End(int code) { SessionState.SetBool(Key, false); EditorApplication.update -= Tick; if (Unattended) EditorApplication.Exit(code); else EditorApplication.ExitPlaymode(); }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > limit) throw new Exception($"[GameTest] 시간 초과 (단계 {(game != null ? game.Now.ToString() : "없음")})");
            if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
            if (game == null) { game = UnityEngine.Object.FindAnyObjectByType<WarehouseGame>(); return; }
            if (game.Error != null) throw new Exception(game.Error);
            next = EditorApplication.timeSinceStartup + 0.05;
            switch (game.Now)
            {
                case WarehouseGame.Phase.Title: if (game.Round.Seed != 7) { game.NewRound(7); return; } if (Shot("0title")) return; game.Begin(); Wait(0.6); break;
                case WarehouseGame.Phase.Walk: if (Shot($"{game.Step + 1}walk")) return; game.EnterStation(); Wait(1.2); break;
                case WarehouseGame.Phase.Inspect: if (game.Index == 0 && Shot("1inspect")) return; game.Inspect(game.CurrentLot.IsWrong); break;
                case WarehouseGame.Phase.Slot:
                    if (game.Index == 5 && Shot("2slot")) return;
                    var (r, lv) = GameRound.AutoSlot(game.CurrentLot, game.Round.Racks);
                    Check(r >= 0 && game.SlotAt(r, lv), "진열"); break;
                case WarehouseGame.Phase.Pack:
                    if (game.Index == 0) { if (Shot("3pack")) return; int wrong = Array.FindIndex(game.CurrentOrder.Options, o => !PackingRules.Fits(game.CurrentOrder.TrueDims, o.box_size_cm)); Check(!game.PackIn(wrong), "안 맞는 상자 거절"); }
                    Check(game.PackIn(Array.IndexOf(game.CurrentOrder.Options, game.CurrentOrder.Best)), "포장"); break;
                case WarehouseGame.Phase.Load:
                    if (game.Loader.Waiting.Count == 0) { if (Shot("4load")) return; game.Loader.Finish(); Wait(0.3); break; }
                    if (game.Loader.Placed.Count == 3 && shots < 100) { shots = 100; game.UndoParcel(); Check(game.Loader.Placed.Count == 2, "되돌리기"); break; }
                    var plan = GreedyPlacementSolver.SolveNow(game.Loader.Waiting.Select(Copy).Concat(game.Loader.Placed.Select(Copy)).ToArray(), game.Round.Container);
                    var at = plan.placements[game.Loader.Placed.Count];
                    var p = game.Loader.Waiting.First(w => w.parcel == at.parcel);
                    game.Hold(p);
                    Check(game.PlaceHeld(game.Loader.Preview(p, at.pos_cm[0], at.pos_cm[2], at.rot_deg)), "적재");
                    Wait(0.4); break;
                case WarehouseGame.Phase.Result:
                    if (Shot("5result")) return;
                    Check(game.Result.Loaded == game.ParcelTotal && game.Result.AtRisk.Count == 0 && game.Stats.InspectMissed == 0 && game.Stats.PackFails == 1, "정산 값");
                    Debug.Log($"[GameTest] Play 통과: {game.Result.Total}원 / 최대 {game.Result.Max} 등급 {game.Result.Grade}, " + string.Join(" · ", game.Result.Rows.Select(x => $"{x.Label} {x.Won}")));
                    End(0); break;
            }
        }
        catch (Exception e) { Debug.LogException(e); End(1); }
    }

    static ParcelDto Copy(ParcelDto p) => p;
    static ParcelDto Copy(PlacementDto p) => new() { parcel = p.parcel, dims_cm = p.dims_cm, weight_kg = p.weight_kg, fragile = p.fragile };
    static void Wait(double s) => next = EditorApplication.timeSinceStartup + s;

    static string ShotDir => Environment.GetEnvironmentVariable("SHOT_DIR");
    /// <summary>창이 없거나 SHOT_DIR을 준 실행 = 끝나면 에디터까지 종료. 사람이 켜 둔 에디터에서는 false</summary>
    static bool Unattended => Application.isBatchMode || !string.IsNullOrEmpty(ShotDir);
    static readonly System.Collections.Generic.HashSet<string> taken = new();

    /// <summary>처음 부르면 찍고 true (찍히는 동안 화면이 안 바뀌게 이번 차례는 쉰다), 두 번째부터 false</summary>
    static bool Shot(string name)
    {
        if (!taken.Add(name)) return false;
        if (!Application.isBatchMode)
        {
            string to = !string.IsNullOrEmpty(ShotDir) ? ShotDir : Path.GetFullPath(Application.dataPath + "/../Captures/game");
            Directory.CreateDirectory(to);
            ScreenCapture.CaptureScreenshot($"{to}/{name}.png");
            Wait(0.5);
            return true;
        }
        string dir = ShotDir;
        if (string.IsNullOrEmpty(dir)) return false;
        var cam = Camera.main;
        var rt = new RenderTexture(1280, 720, 24);
        cam.targetTexture = rt; cam.Render(); cam.targetTexture = null;
        RenderTexture.active = rt;
        var t = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        t.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        RenderTexture.active = null;
        File.WriteAllBytes($"{dir}/{name}.png", t.EncodeToPNG());
        UnityEngine.Object.Destroy(t); rt.Release();
        return false;
    }
}
