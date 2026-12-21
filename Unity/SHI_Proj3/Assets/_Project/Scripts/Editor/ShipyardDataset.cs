// 적치장 드론뷰 이미지 데이터셋 생성 (2026-12-21, 팀 「이미지 데이터셋 생성 명령서」)
// TensorFlow Keras U-Net 학습용: 위에서 수직으로 찍은 사진 + 3색 정답 마스크(블록 · 빈 공간 · 사용 불가) + 사진별 블록 JSON.
//
// 시뮬레이터 장면(ShipyardSite)을 편집 모드에서 그대로 쓰되, 생성용 물체(블록 · 받침 · 바닥 덮개 · 방해물)는 저장하지 않는
// 임시 루트(DontSave)에 만들고, 바꾼 빛 · 그림자 거리 · 재질은 끝나면 되돌린다. 장면 파일은 바꾸지 않는다.
//
// 카메라 (명령서 2장, 모든 사진 동일): Orthographic, 회전 (90, 0, 0), 1024 × 1024, orthographicSize 51.2 (1 px = 0.1 m), 높이 100 m.
//   사진 위 = +z(북쪽), 사진 오른쪽 = +x.
// 정답 (3장): 블록 (255,0,0) = 2 · 정규 적치장 배치 구역 바닥 (0,255,0) = 1 · 나머지 (0,0,0) = 0.
//   Perception 패키지 대신 두 번째 렌더로 칠한다: 모든 장면 물체를 검정 Unlit으로, 생성 블록은 빨강, 배치 구역(YardArea.Strips) 바닥은 초록 판.
//   마스크 렌더는 안티에일리어싱 · 후처리 · 안개 끔 → 경계에 섞인 색이 없음 (없는 색 수를 manifest에 기록해 확인).
//   정규 적치장 바닥 = 면적 배치 구역(통로 · 울타리 · 레일 제외). 그 위의 크레인 · 트랜스포터 · 사람 · 자재는 검정.
// 무작위 (4장): 적치장(배치 구역 넓이 비율), 채운 정도 5구간 고르게, 블록 크기는 BlockCatalog(명세 6장),
//   폭 14 m 초과는 동쪽 2에만, 방향 80 % 0°/90° · 20 % ±10°, 간격 1 m 이상(YardArea.Margin 0.5 × 2), 빛 · 바닥 · 방해물 0 ~ 5개.
//   시드 = 20261221 + 사진 번호 → 같은 번호는 늘 같은 사진.
// 나누기 (6장): 번호 i의 채운 정도 구간 = i % 5, 묶음 = (i / 5) % 10 → 0 ~ 7 학습 · 8 검증 · 9 시험 (모든 묶음에 다섯 구간이 같은 수)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Random = System.Random;

public static class ShipyardDataset
{
    public const int Px = 1024;
    public const float OrthoSize = 51.2f, CamHeight = 100f, MPerPx = 0.1f;
    public const int MasterSeed = 20261221;
    public const int Total = 2000;
    const float FloorY = 0.03f;            // 적치장 바닥(Pad) 윗면
    const float KeelH = 1f;                // 받침 높이 (블록 밑면)
    const float GreenY = 0.25f;            // 마스크 초록 판: 바닥 표시선(ZoneLine · 통로 점선, 0.2 m)보다 위 → 칠한 선도 놓을 수 있는 바닥으로
    static readonly string[] YardCodes = { "W", "E1", "E2" };
    static readonly Dictionary<string, string> YardNames = new() { { "W", "서쪽" }, { "E1", "동쪽 1" }, { "E2", "동쪽 2" } };
    static readonly float[] FillLo = { 0f, 0.1f, 0.3f, 0.5f, 0.7f }, FillHi = { 0.1f, 0.3f, 0.5f, 0.7f, 0.9f };

    /// <summary>저장 폴더: 저장소 루트의 exports/dataset (exports는 커밋하지 않음)</summary>
    public static string OutRoot(string name = "dataset") => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "exports", name));

    public static string SplitOf(int i) { int g = (i / 5) % 10; return g < 8 ? "train" : g == 8 ? "val" : "test"; }

    [MenuItem("SHI/Dataset/1 Preview 10 (exports\\dataset_preview)")]
    static void MenuPreview() { Debug.Log(Generate(0, 10, OutRoot("dataset_preview"))); EditorUtility.RevealInFinder(OutRoot("dataset_preview")); }

    [MenuItem("SHI/Dataset/2 Generate 2000 (exports\\dataset)")]
    static void MenuAll()
    {
        if (!EditorUtility.DisplayDialog("데이터셋 2,000장", "exports/dataset 에 2,000장을 만듭니다 (약 15 ~ 30분, 3 GB 안팎). 진행할까요?", "만들기", "취소")) return;
        for (int s = 0; s < Total; s += 50)
        {
            if (EditorUtility.DisplayCancelableProgressBar("데이터셋", $"{s} / {Total}", s / (float)Total)) break;
            Generate(s, Mathf.Min(50, Total - s), OutRoot());
        }
        EditorUtility.ClearProgressBar();
        Debug.Log(WriteManifest(OutRoot()));
    }

    // ───────────────────────── 한 번에 여러 장 ─────────────────────────

    class Blk { public Vector2 C; public float L, B, H, Angle, Top = float.NaN; public string Yard; public int Id; public string Name; public Color Paint; }
    class Obs { public Vector2 C; public float R; }

    /// <summary>번호 start ~ start+count−1 사진을 만든다. 같은 번호는 늘 같은 결과 (시드 고정)</summary>
    public static string Generate(int start, int count, string outRoot)
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (!scene.path.EndsWith("ShipyardSite.unity")) return "ShipyardSite 장면을 열어 주세요";
        if (EditorApplication.isPlaying) return "편집 모드에서만 (Play 중에는 실전 사진 real_test)";

        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        float oldShadow = urp != null ? urp.shadowDistance : 0f;
        var sun = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude).FirstOrDefault(l => l.type == LightType.Directional);
        Quaternion oldRot = sun ? sun.transform.rotation : Quaternion.identity;
        float oldInt = sun ? sun.intensity : 1f, oldTemp = sun ? sun.colorTemperature : 6500f;
        bool oldUseTemp = sun && sun.useColorTemperature;
        Color oldCol = sun ? sun.color : Color.white;
        bool oldFog = RenderSettings.fog;

        var root = new GameObject("DatasetGen") { hideFlags = HideFlags.DontSave };
        var camGo = new GameObject("DatasetCam") { hideFlags = HideFlags.DontSave };
        camGo.transform.SetParent(root.transform);
        var cam = camGo.AddComponent<Camera>();
        cam.enabled = false;
        cam.orthographic = true; cam.orthographicSize = OrthoSize; cam.aspect = 1f;
        cam.nearClipPlane = 0.3f; cam.farClipPlane = CamHeight + 20f;
        camGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        var camData = camGo.AddComponent<UniversalAdditionalCameraData>();
        var rgbRT = new RenderTexture(Px, Px, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 8 };
        var maskRT = new RenderTexture(Px, Px, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { antiAliasing = 1, filterMode = FilterMode.Point };
        var read = new Texture2D(Px, Px, TextureFormat.RGB24, false, true);
        var swaps = new List<(Renderer r, Material[] orig, Material[] black)>();
        var hidden = new List<Renderer>();   // 시뮬레이터 화면 표시(흐름 화살표 Flow)는 실제 물체가 아니라 끔
        var mats = new Mats();
        var log = new StringBuilder();
        int made = 0, badPx = 0;
        try
        {
            if (urp != null) urp.shadowDistance = 220f;   // 카메라가 100 m 위라 기본 50 m면 그림자가 안 생김
            var area = YardArea.Build();
            var strips = area.Strips.Where(s => YardCodes.Contains(s.YardCode)).ToList();
            // 마스크 때 검정으로 바꿀 장면 물체: 정규 적치장 근처(사진에 들어올 수 있는 곳)
            Rect union = strips.Select(s => s.R).Aggregate((p, q) => Rect.MinMaxRect(Mathf.Min(p.xMin, q.xMin), Mathf.Min(p.yMin, q.yMin), Mathf.Max(p.xMax, q.xMax), Mathf.Max(p.yMax, q.yMax)));
            var near = Rect.MinMaxRect(union.xMin - 80f, union.yMin - 80f, union.xMax + 80f, union.yMax + 80f);
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                if (r.transform.IsChildOf(root.transform) || !r.enabled) continue;
                if ((r.transform.parent != null && r.transform.parent.name == "Flow") || IsLabel(r.transform)) { r.enabled = false; hidden.Add(r); continue; }
                var b = r.bounds;
                if (b.max.x < near.xMin || b.min.x > near.xMax || b.max.z < near.yMin || b.min.z > near.yMax) continue;
                var orig = r.sharedMaterials;
                swaps.Add((r, orig, Enumerable.Repeat(mats.Black, orig.Length).ToArray()));
            }
            var stripsOf = YardCodes.ToDictionary(c => c, c => strips.Where(s => s.YardCode == c).ToList());
            var areaOf = YardCodes.ToDictionary(c => c, c => stripsOf[c].Sum(s => s.R.width * s.R.height));
            var tpModels = FindTransporterModels();

            for (int i = start; i < start + count; i++)
            {
                var rng = new Random(MasterSeed + i);
                var gen = new GameObject("Img") { hideFlags = HideFlags.DontSave };
                gen.transform.SetParent(root.transform);
                try
                {
                    // 적치장 (배치 구역 넓이 비율) · 채운 정도 (구간 i % 5 안에서 고르게)
                    double u = rng.NextDouble() * areaOf.Values.Sum();
                    string yard = YardCodes.First(c => (u -= areaOf[c]) < 0 || c == YardCodes[^1]);
                    int bin = i % 5;
                    float target = FillLo[bin] + (float)rng.NextDouble() * (FillHi[bin] - FillLo[bin]);

                    // 블록: 정규 3곳 모두 같은 채운 정도로 (사진에 옆 적치장이 들어와도 맞게)
                    var blocks = new List<Blk>();
                    foreach (var s in strips) blocks.AddRange(PackStrip(s, target, rng));
                    for (int k = 0; k < blocks.Count; k++) blocks[k].Id = k + 1;
                    foreach (var b in blocks) Jitter(b, blocks, strips, rng);

                    var redGo = new List<Renderer>();
                    foreach (var b in blocks) redGo.AddRange(MakeBlock(gen.transform, b, mats));

                    // 바닥 (마른 · 젖은 · 얼룩) + 마스크용 초록 판
                    string floor = new[] { "dry", "wet", "stain" }[rng.Next(3)];
                    var floorR = new List<Renderer>(); var greenR = new List<Renderer>();
                    foreach (var s in strips)
                    {
                        if (floor != "dry" || rng.NextDouble() < 0.6) floorR.Add(Quad(gen.transform, s.R, FloorY + 0.01f, mats.Floor(floor, rng)));
                        greenR.Add(Quad(gen.transform, s.R, GreenY, mats.Green));
                    }

                    // 카메라 위치: 고른 적치장 배치 구역 안 한 점 (넓이 비율)
                    var ys = stripsOf[yard];
                    double v = rng.NextDouble() * areaOf[yard];
                    var st = ys.First(s => (v -= s.R.width * s.R.height) < 0 || s == ys[^1]);
                    var camC = new Vector2(st.R.xMin + (float)rng.NextDouble() * st.R.width, st.R.yMin + (float)rng.NextDouble() * st.R.height);
                    camGo.transform.position = new Vector3(camC.x, CamHeight, camC.y);
                    var view = new Rect(camC.x - OrthoSize, camC.y - OrthoSize, OrthoSize * 2f, OrthoSize * 2f);

                    // 방해물 0 ~ 5개 (트랜스포터 · 사람 · 자재). 크레인은 장면에 있는 골리앗 (위치 고정)
                    var obsList = new List<Obs>();
                    int nObs = rng.Next(6);
                    var obsNames = new List<string>();
                    for (int k = 0; k < nObs; k++) obsNames.Add(MakeObstacle(gen.transform, view, blocks, obsList, tpModels, mats, rng));

                    // 빛: 해 고도 15 ~ 75°, 방향 0 ~ 360°, 밝기 · 색온도
                    float elev = 15f + (float)rng.NextDouble() * 60f, azim = (float)rng.NextDouble() * 360f;
                    float inten = 0.7f + (float)rng.NextDouble() * 0.9f, temp = 4500f + (float)rng.NextDouble() * 3500f;
                    if (sun)
                    {
                        sun.transform.rotation = Quaternion.Euler(elev, azim, 0f);
                        sun.intensity = inten; sun.useColorTemperature = true; sun.colorTemperature = temp; sun.color = Color.white;
                    }

                    string split = SplitOf(i), name = $"img_{i + 1:000000}";
                    foreach (var d in new[] { "images", "masks", "masks_color", "labels" }) Directory.CreateDirectory(Path.Combine(outRoot, d, split));

                    // 1) 사진
                    foreach (var g in greenR) g.enabled = false;
                    foreach (var f in floorR) f.enabled = true;
                    RenderFlags(cam, camData, rgb: true);
                    cam.targetTexture = rgbRT; cam.Render();
                    File.WriteAllBytes(Path.Combine(outRoot, "images", split, name + ".png"), Read(rgbRT, read).EncodeToPNG());

                    // 2) 마스크: 장면 전부 검정, 블록 빨강, 배치 구역 초록
                    foreach (var g in greenR) g.enabled = true;
                    foreach (var f in floorR) f.enabled = false;
                    foreach (var sw in swaps) if (sw.r) sw.r.sharedMaterials = sw.black;
                    var genR = gen.GetComponentsInChildren<Renderer>();
                    var genOrig = genR.Select(r => r.sharedMaterials).ToArray();
                    var redSet = new HashSet<Renderer>(redGo); var greenSet = new HashSet<Renderer>(greenR);
                    foreach (var r in genR)
                        if (!greenSet.Contains(r)) r.sharedMaterials = Enumerable.Repeat(redSet.Contains(r) ? mats.Red : mats.Black, r.sharedMaterials.Length).ToArray();
                    RenderSettings.fog = false;
                    RenderFlags(cam, camData, rgb: false);
                    cam.targetTexture = maskRT; cam.Render();
                    RenderSettings.fog = oldFog;
                    foreach (var sw in swaps) if (sw.r) sw.r.sharedMaterials = sw.orig;
                    for (int k = 0; k < genR.Length; k++) genR[k].sharedMaterials = genOrig[k];

                    var px = Read(maskRT, read).GetPixels32();
                    var cls = new byte[px.Length];
                    // 렌더 값이 순색에서 1 ~ 3 단계 어두운 픽셀이 조금 생김 (URP 화면 효과) → 가까운 클래스로. 순색에서 32 넘게 먼 색은 nBad
                    int nBlock = 0, nFree = 0, nBad = 0, nSnap = 0;
                    for (int k = 0; k < px.Length; k++)
                    {
                        var c = px[k];
                        byte cv = c.r > 128 && c.g < 128 && c.b < 128 ? (byte)2 : c.g > 128 && c.r < 128 && c.b < 128 ? (byte)1 : (byte)0;
                        cls[k] = cv;
                        if (cv == 2) nBlock++; else if (cv == 1) nFree++;
                        int dr = cv == 2 ? 255 - c.r : c.r, dg = cv == 1 ? 255 - c.g : c.g;
                        int d = Mathf.Max(dr, dg, c.b);
                        if (d > 32) nBad++; else if (d > 0) nSnap++;
                        px[k] = cv == 2 ? new Color32(255, 0, 0, 255) : cv == 1 ? new Color32(0, 255, 0, 255) : new Color32(0, 0, 0, 255);
                    }
                    badPx += nBad;
                    read.SetPixels32(px); read.Apply(false);
                    File.WriteAllBytes(Path.Combine(outRoot, "masks_color", split, name + ".png"), read.EncodeToPNG());
                    File.WriteAllBytes(Path.Combine(outRoot, "masks", split, name + ".png"), GrayPng(cls));

                    // 3) JSON
                    float yardUsed = blocks.Where(b => b.Yard == yard).Sum(b => b.L * b.B);
                    var j = new StringBuilder();
                    j.Append("{\n");
                    j.Append($"  \"image\": \"{name}.png\",\n  \"split\": \"{split}\",\n  \"yard\": \"{YardNames[yard]}\",\n  \"yard_code\": \"{yard}\",\n  \"seed\": {MasterSeed + i},\n");
                    j.Append($"  \"camera\": {{ \"x\": {F(camC.x)}, \"z\": {F(camC.y)}, \"height\": {F(CamHeight)}, \"orthoSize\": {F(OrthoSize)}, \"width\": {Px}, \"height_px\": {Px}, \"m_per_px\": {F(MPerPx)}, \"rotation\": [90, 0, 0] }},\n");
                    j.Append($"  \"fill_bin\": \"{FillLo[bin] * 100:0}-{FillHi[bin] * 100:0}\",\n  \"target_fill\": {F(target, 3)},\n  \"yard_fill\": {F(yardUsed / areaOf[yard], 3)},\n");
                    j.Append($"  \"fill_ratio\": {F(nBlock + nFree > 0 ? nBlock / (float)(nBlock + nFree) : 0f, 4)},\n");
                    j.Append($"  \"free_area_m2\": {F(nFree * MPerPx * MPerPx, 2)},\n  \"block_area_m2\": {F(nBlock * MPerPx * MPerPx, 2)},\n");
                    j.Append($"  \"pixels\": {{ \"block\": {nBlock}, \"free\": {nFree}, \"unusable\": {px.Length - nBlock - nFree}, \"snapped\": {nSnap}, \"other_color\": {nBad} }},\n");
                    j.Append($"  \"light\": {{ \"elevation_deg\": {F(elev)}, \"azimuth_deg\": {F(azim)}, \"intensity\": {F(inten, 2)}, \"color_temperature_k\": {F(temp, 0)} }},\n");
                    j.Append($"  \"floor\": \"{floor}\",\n  \"obstacles\": [{string.Join(", ", obsNames.Select(o => $"\"{o}\""))}],\n");
                    j.Append("  \"blocks\": [");
                    bool first = true;
                    foreach (var b in blocks)
                    {
                        var corners = TopCornersPx(b, cam);
                        if (corners.Max(p => p.x) < 0 || corners.Min(p => p.x) > Px || corners.Max(p => p.y) < 0 || corners.Min(p => p.y) > Px) continue;
                        bool full = corners.All(p => p.x >= 0 && p.x <= Px && p.y >= 0 && p.y <= Px);
                        j.Append(first ? "\n" : ",\n"); first = false;
                        j.Append($"    {{ \"id\": {b.Id}, \"yard\": \"{b.Yard}\", \"center_m\": [{F(b.C.x, 2)}, {F(b.C.y, 2)}], \"size_m\": [{F(b.L)}, {F(b.B)}, {F(b.H)}], \"angle_deg\": {F(b.Angle, 2)}, ");
                        j.Append($"\"corners_px\": [{string.Join(", ", corners.Select(p => $"[{F(p.x)}, {F(p.y)}]"))}], \"fully_visible\": {(full ? "true" : "false")} }}");
                    }
                    j.Append(first ? "]\n}\n" : "\n  ]\n}\n");
                    File.WriteAllText(Path.Combine(outRoot, "labels", split, name + ".json"), j.ToString(), new UTF8Encoding(false));
                    made++;
                }
                finally { UnityEngine.Object.DestroyImmediate(gen); }
            }
        }
        finally
        {
            foreach (var sw in swaps) if (sw.r) sw.r.sharedMaterials = sw.orig;
            foreach (var r in hidden) if (r) r.enabled = true;
            if (urp != null) urp.shadowDistance = oldShadow;
            if (sun) { sun.transform.rotation = oldRot; sun.intensity = oldInt; sun.colorTemperature = oldTemp; sun.useColorTemperature = oldUseTemp; sun.color = oldCol; }
            RenderSettings.fog = oldFog;
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(root);
            rgbRT.Release(); maskRT.Release();
            UnityEngine.Object.DestroyImmediate(rgbRT); UnityEngine.Object.DestroyImmediate(maskRT); UnityEngine.Object.DestroyImmediate(read);
            mats.Dispose();
        }
        log.Append($"dataset {start}..{start + count - 1}: {made}장 → {outRoot} · 섞인 색 픽셀 {badPx}");
        return log.ToString();
    }

    // ───────────────────────── 실전 시험 (real_test) ─────────────────────────

    /// <summary>
    /// 실전 시험 사진 한 장 (명령서 6장 real_test): Play 중 시뮬레이터가 일정대로 돌아가는 장면을 학습 사진과 같은 카메라로 찍는다.
    /// 카메라 위치만 시드(20261221 + 900000 + k)로 정규 적치장 위 한 점. 정답은 같은 방법(두 번째 렌더): 시뮬레이터 블록(SiteBlockInfo) 빨강,
    /// 배치 구역 초록, 나머지 검정. 비 · 눈 입자는 마스크에서 끔(사진에는 그대로). 흐름 화살표는 둘 다 끔
    /// </summary>
    public static string CaptureReal(int k, string outRoot)
    {
        if (!EditorApplication.isPlaying) return "Play 중에만";
        var sim = UnityEngine.Object.FindFirstObjectByType<ShipyardSim>();
        if (sim == null) return "ShipyardSim 없음";
        var rng = new Random(MasterSeed + 900000 + k);
        var root = new GameObject("DatasetReal") { hideFlags = HideFlags.DontSave };
        var cam = new GameObject("Cam").AddComponent<Camera>();
        cam.transform.SetParent(root.transform);
        cam.enabled = false; cam.orthographic = true; cam.orthographicSize = OrthoSize; cam.aspect = 1f;
        cam.nearClipPlane = 0.3f; cam.farClipPlane = CamHeight + 20f;
        cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        var camData = cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        float oldShadow = urp != null ? urp.shadowDistance : 0f;
        var rgbRT = new RenderTexture(Px, Px, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 8 };
        var maskRT = new RenderTexture(Px, Px, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { antiAliasing = 1, filterMode = FilterMode.Point };
        var read = new Texture2D(Px, Px, TextureFormat.RGB24, false, true);
        var mats = new Mats();
        var hidden = new List<Renderer>();
        var swaps = new List<(Renderer r, Material[] orig)>();
        var noMask = new List<Renderer>();
        string split = "real_test", name = $"img_{k + 1:000000}";
        try
        {
            if (urp != null) urp.shadowDistance = 220f;
            var strips = YardArea.Build().Strips.Where(s => YardCodes.Contains(s.YardCode)).ToList();
            var areaOf = YardCodes.ToDictionary(c => c, c => strips.Where(s => s.YardCode == c).Sum(s => s.R.width * s.R.height));
            double u = rng.NextDouble() * areaOf.Values.Sum();
            string yard = YardCodes.First(c => (u -= areaOf[c]) < 0 || c == YardCodes[^1]);
            var ys = strips.Where(s => s.YardCode == yard).ToList();
            double v = rng.NextDouble() * areaOf[yard];
            var st = ys.First(s => (v -= s.R.width * s.R.height) < 0 || s == ys[^1]);
            var camC = new Vector2(st.R.xMin + (float)rng.NextDouble() * st.R.width, st.R.yMin + (float)rng.NextDouble() * st.R.height);
            cam.transform.position = new Vector3(camC.x, CamHeight, camC.y);

            var greenR = strips.Select(s => Quad(root.transform, s.R, GreenY, mats.Green)).ToList();
            foreach (var g in greenR) g.enabled = false;
            var blockR = new HashSet<Renderer>();
            var blocks = new List<Blk>();
            int id = 0;
            foreach (var bi in UnityEngine.Object.FindObjectsByType<SiteBlockInfo>(FindObjectsInactive.Exclude))
            {
                if (bi.HeightM <= 0f) continue;
                foreach (var r in bi.GetComponentsInChildren<Renderer>()) blockR.Add(r);
                var t = bi.transform; var f = t.forward;
                var c = new Vector2(t.position.x, t.position.z);
                var inS = strips.FirstOrDefault(s => s.R.Contains(c));
                blocks.Add(new Blk { Id = ++id, Name = bi.Id, C = c, L = bi.LengthM, B = bi.WidthM, H = bi.HeightM * t.lossyScale.y, Top = t.position.y + bi.HeightM * t.lossyScale.y,
                    Angle = Mathf.Repeat(Mathf.Atan2(f.z, f.x) * Mathf.Rad2Deg, 180f), Yard = inS != null ? inS.YardCode : "-" });
            }
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                if (r.transform.IsChildOf(root.transform) || !r.enabled) continue;
                if ((r.transform.parent != null && r.transform.parent.name == "Flow") || IsLabel(r.transform)) { r.enabled = false; hidden.Add(r); continue; }
                if (r is ParticleSystemRenderer || r is TrailRenderer) { noMask.Add(r); continue; }
                swaps.Add((r, r.sharedMaterials));
            }

            foreach (var d in new[] { "images", "masks", "masks_color", "labels" }) Directory.CreateDirectory(Path.Combine(outRoot, d, split));
            RenderFlags(cam, camData, rgb: true);
            cam.targetTexture = rgbRT; cam.Render();
            File.WriteAllBytes(Path.Combine(outRoot, "images", split, name + ".png"), Read(rgbRT, read).EncodeToPNG());

            foreach (var g in greenR) g.enabled = true;
            foreach (var r in noMask) r.enabled = false;
            // 도장색 등은 MaterialPropertyBlock(_BaseColor)으로 칠해져 있어 재질만 바꾸면 그 색이 남음 → 마스크 동안 비움
            var blocksSaved = new List<(Renderer r, int slot, MaterialPropertyBlock b)>();
            foreach (var (r, orig) in swaps)
            {
                var rb = new MaterialPropertyBlock(); r.GetPropertyBlock(rb);
                if (!rb.isEmpty) { blocksSaved.Add((r, -1, rb)); r.SetPropertyBlock(null); }
                for (int i = 0; i < orig.Length; i++) { var bs = new MaterialPropertyBlock(); r.GetPropertyBlock(bs, i); if (!bs.isEmpty) { blocksSaved.Add((r, i, bs)); r.SetPropertyBlock(null, i); } }
                r.sharedMaterials = Enumerable.Repeat(blockR.Contains(r) ? mats.Red : mats.Black, orig.Length).ToArray();
            }
            bool oldFog = RenderSettings.fog; RenderSettings.fog = false;
            RenderFlags(cam, camData, rgb: false);
            cam.targetTexture = maskRT; cam.Render();
            RenderSettings.fog = oldFog;
            foreach (var (r, orig) in swaps) if (r) r.sharedMaterials = orig;
            foreach (var (r, slot, b) in blocksSaved) if (r) { if (slot < 0) r.SetPropertyBlock(b); else r.SetPropertyBlock(b, slot); }
            foreach (var r in noMask) if (r) r.enabled = true;
            swaps.Clear(); noMask.Clear();

            var px = Read(maskRT, read).GetPixels32();
            var cls = new byte[px.Length];
            int nBlock = 0, nFree = 0, nBad = 0, nSnap = 0;
            for (int q = 0; q < px.Length; q++)
            {
                var c = px[q];
                byte cv = c.r > 128 && c.g < 128 && c.b < 128 ? (byte)2 : c.g > 128 && c.r < 128 && c.b < 128 ? (byte)1 : (byte)0;
                cls[q] = cv;
                if (cv == 2) nBlock++; else if (cv == 1) nFree++;
                int d = Mathf.Max(cv == 2 ? 255 - c.r : c.r, cv == 1 ? 255 - c.g : c.g, c.b);
                if (d > 32) nBad++; else if (d > 0) nSnap++;
                px[q] = cv == 2 ? new Color32(255, 0, 0, 255) : cv == 1 ? new Color32(0, 255, 0, 255) : new Color32(0, 0, 0, 255);
            }
            read.SetPixels32(px); read.Apply(false);
            File.WriteAllBytes(Path.Combine(outRoot, "masks_color", split, name + ".png"), read.EncodeToPNG());
            File.WriteAllBytes(Path.Combine(outRoot, "masks", split, name + ".png"), GrayPng(cls));

            var j = new StringBuilder("{\n");
            j.Append($"  \"image\": \"{name}.png\",\n  \"split\": \"{split}\",\n  \"source\": \"simulation\",\n  \"yard\": \"{YardNames[yard]}\",\n  \"yard_code\": \"{yard}\",\n  \"seed\": {MasterSeed + 900000 + k},\n");
            j.Append($"  \"sim\": {{ \"run\": \"{sim.RunLabel}\", \"day\": {F(sim.SimTime / 86400f + 1f, 2)}, \"date\": \"{sim.DateOfDay(Mathf.FloorToInt(sim.SimTime / 86400f) + 1)}\", \"work_stop\": {(sim.WorkStop ? "true" : "false")} }},\n");
            j.Append($"  \"camera\": {{ \"x\": {F(camC.x)}, \"z\": {F(camC.y)}, \"height\": {F(CamHeight)}, \"orthoSize\": {F(OrthoSize)}, \"width\": {Px}, \"height_px\": {Px}, \"m_per_px\": {F(MPerPx)}, \"rotation\": [90, 0, 0] }},\n");
            j.Append($"  \"fill_ratio\": {F(nBlock + nFree > 0 ? nBlock / (float)(nBlock + nFree) : 0f, 4)},\n");
            j.Append($"  \"free_area_m2\": {F(nFree * MPerPx * MPerPx, 2)},\n  \"block_area_m2\": {F(nBlock * MPerPx * MPerPx, 2)},\n");
            j.Append($"  \"pixels\": {{ \"block\": {nBlock}, \"free\": {nFree}, \"unusable\": {px.Length - nBlock - nFree}, \"snapped\": {nSnap}, \"other_color\": {nBad} }},\n");
            j.Append("  \"blocks\": [");
            bool first = true;
            foreach (var b in blocks)
            {
                var corners = TopCornersPx(b, cam);
                if (corners.Max(p => p.x) < 0 || corners.Min(p => p.x) > Px || corners.Max(p => p.y) < 0 || corners.Min(p => p.y) > Px) continue;
                bool full = corners.All(p => p.x >= 0 && p.x <= Px && p.y >= 0 && p.y <= Px);
                j.Append(first ? "\n" : ",\n"); first = false;
                j.Append($"    {{ \"id\": {b.Id}, \"block_id\": \"{b.Name}\", \"yard\": \"{b.Yard}\", \"center_m\": [{F(b.C.x, 2)}, {F(b.C.y, 2)}], \"size_m\": [{F(b.L)}, {F(b.B)}, {F(b.H)}], \"angle_deg\": {F(b.Angle, 2)}, ");
                j.Append($"\"corners_px\": [{string.Join(", ", corners.Select(p => $"[{F(p.x)}, {F(p.y)}]"))}], \"fully_visible\": {(full ? "true" : "false")} }}");
            }
            j.Append(first ? "]\n}\n" : "\n  ]\n}\n");
            File.WriteAllText(Path.Combine(outRoot, "labels", split, name + ".json"), j.ToString(), new UTF8Encoding(false));
            return $"{name} {yard} day {sim.SimTime / 86400f + 1f:0.0} blocks {nBlock} free {nFree} bad {nBad}";
        }
        finally
        {
            foreach (var (r, orig) in swaps) if (r) r.sharedMaterials = orig;
            foreach (var r in noMask) if (r) r.enabled = true;
            foreach (var r in hidden) if (r) r.enabled = true;
            if (urp != null) urp.shadowDistance = oldShadow;
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(root);
            rgbRT.Release(); maskRT.Release();
            UnityEngine.Object.DestroyImmediate(rgbRT); UnityEngine.Object.DestroyImmediate(maskRT); UnityEngine.Object.DestroyImmediate(read);
            mats.Dispose();
        }
    }

    // ───────────────────────── 배치 ─────────────────────────

    /// <summary>
    /// 배치 구역 하나를 세로 열로 채운다: 열 첫 블록은 길이를 깊이(z) 방향으로, 남은 깊이에 들어가는 블록을 같은 열에 더 넣음 (길이 또는 폭 방향).
    /// 다 채운 뒤 무작위로 빼서 target 채운 정도에 맞춘다. 블록 사이 · 구역 가장자리 여유 = YardArea.Margin (블록 사이 1 m)
    /// </summary>
    static List<Blk> PackStrip(YardArea.Strip s, float target, Random rng)
    {
        const float m = YardArea.Margin;
        var all = new List<Blk>();
        bool narrow = s.YardCode != "E2";
        BlockCatalog.Pick Next()
        {
            for (int g = 0; ; g++)
            {
                var p = BlockCatalog.Sample(rng);
                if (!narrow || BlockCatalog.FitsNarrowYard(p.Type.B) || g > 200) return p;
            }
        }
        // 남은 틈에 들어가는 블록 찾기: 카탈로그에서 최대 40번 뽑아 처음 맞는 것 (맞는 것만 고르므로 꽉 찬 사진은 작은 블록이 조금 많아짐)
        bool TryFit(float w, float d, out BlockCatalog.Pick p, out bool alongZ)
        {
            for (int g = 0; g < 40; g++)
            {
                p = Next();
                if (p.Type.L <= d && p.Type.B <= w) { alongZ = true; return true; }
                if (p.Type.B <= d && p.Type.L <= w) { alongZ = false; return true; }
            }
            p = default; alongZ = true; return false;
        }
        BlockCatalog.Pick? pending = null;
        float x = s.R.xMin + m;
        int fails = 0;
        while (fails < 6)
        {
            var p = pending ?? Next(); pending = null;
            float depth = s.R.height - 2f * m;
            float left = s.R.xMax - m - x;
            // 열 첫 블록: 길이를 깊이 방향(기본) 또는 폭을 깊이 방향(길이가 열 폭)
            bool firstZ = rng.NextDouble() < 0.6 || p.Type.L > left;
            if (p.Type.B > left || (firstZ && p.Type.L > depth))
            {
                // 끝에 남은 폭: 들어가는 블록을 찾아 봄
                if (!TryFit(left, depth, out p, out firstZ)) { fails++; continue; }
            }
            fails = 0;
            float colW = firstZ ? p.Type.B : p.Type.L;
            var col = new List<(BlockCatalog.Pick p, bool alongZ)> { (p, firstZ) };
            float used = firstZ ? p.Type.L : p.Type.B;
            for (int g = 0; g < 4; g++)
            {
                float rem = depth - used - 2f * m;
                if (rem < BlockCatalog.BMin) break;
                if (!TryFit(colW, rem, out var q, out bool qz)) break;
                col.Add((q, qz)); used += (qz ? q.Type.L : q.Type.B) + 2f * m;
            }
            // 남은 깊이를 열 안에서 무작위로 나눠 블록 사이에 둠 (늘 앞쪽에 붙지 않게)
            float slack = depth - used;
            float z = s.R.yMin + m + (float)rng.NextDouble() * slack * 0.5f;
            foreach (var (q, alongZ) in col)
            {
                float dz = alongZ ? q.Type.L : q.Type.B, dx = alongZ ? q.Type.B : q.Type.L;
                float cx = x + colW / 2f + ((float)rng.NextDouble() - 0.5f) * (colW - dx);
                all.Add(new Blk { C = new Vector2(cx, z + dz / 2f), L = q.Type.L, B = q.Type.B, H = q.Height, Angle = alongZ ? 90f : 0f, Yard = s.YardCode });
                z += dz + 2f * m;
            }
            x += colW + 2f * m;
        }
        // 채운 정도 맞추기: 넓이가 target에 닿을 때까지 무작위 순서로 남김
        float areaS = s.R.width * s.R.height, need = target * areaS, sum = 0f;
        var keep = new List<Blk>();
        foreach (var b in all.OrderBy(_ => rng.Next()))
        {
            if (sum >= need) break;
            if (sum + b.L * b.B > need && sum + b.L * b.B - need > need - sum) break;   // 넘치는 쪽이 더 멀면 그만
            keep.Add(b); sum += b.L * b.B;
        }
        return keep;
    }

    /// <summary>20 %는 ±10° 안에서 비튼다. 이웃 블록과 1 m · 구역 가장자리와 0.5 m를 못 지키면 각을 줄이고, 안 되면 그대로</summary>
    static void Jitter(Blk b, List<Blk> all, List<YardArea.Strip> strips, Random rng)
    {
        if (rng.NextDouble() >= 0.2) return;
        float d = (float)(rng.NextDouble() * 2 - 1) * 10f;
        if (Mathf.Abs(d) < 1f) d = d < 0 ? -1f : 1f;
        float a0 = b.Angle;
        var st = strips.First(s => s.YardCode == b.Yard && s.R.Contains(b.C));
        for (int t = 0; t < 4; t++, d *= 0.5f)
        {
            b.Angle = a0 + d;
            var poly = Corners(b, YardArea.Margin);
            if (!poly.All(p => p.x >= st.R.xMin && p.x <= st.R.xMax && p.y >= st.R.yMin && p.y <= st.R.yMax)) continue;
            if (all.Any(o => o != b && Overlap(poly, Corners(o, YardArea.Margin)))) continue;
            return;
        }
        b.Angle = a0;
    }

    /// <summary>바닥 꼭짓점 (x, z), 사방 여유 pad. 길이 방향 = angle (+x에서 +z 쪽, 위에서 보아 반시계)</summary>
    static Vector2[] Corners(Blk b, float pad)
    {
        float a = b.Angle * Mathf.Deg2Rad;
        var u = new Vector2(Mathf.Cos(a), Mathf.Sin(a)); var w = new Vector2(-u.y, u.x);
        float hl = b.L / 2f + pad, hb = b.B / 2f + pad;
        return new[] { b.C - u * hl - w * hb, b.C + u * hl - w * hb, b.C + u * hl + w * hb, b.C - u * hl + w * hb };
    }

    static bool Overlap(Vector2[] p, Vector2[] q)
    {
        foreach (var poly in new[] { p, q })
            for (int i = 0; i < 4; i++)
            {
                var e = poly[(i + 1) % 4] - poly[i]; var n = new Vector2(-e.y, e.x);
                float a0 = p.Min(v => Vector2.Dot(v, n)), a1 = p.Max(v => Vector2.Dot(v, n));
                float b0 = q.Min(v => Vector2.Dot(v, n)), b1 = q.Max(v => Vector2.Dot(v, n));
                if (a1 <= b0 || b1 <= a0) return false;
            }
        return true;
    }

    // ───────────────────────── 물체 ─────────────────────────

    static Quaternion Yaw(float angleDeg) => Quaternion.Euler(0f, -angleDeg, 0f);   // 로컬 +x(길이)를 angle 방향으로

    /// <summary>블록 직육면체 + 받침 (3 m 간격, 높이 1 m). 블록 렌더러를 돌려줌 (마스크 빨강)</summary>
    static IEnumerable<Renderer> MakeBlock(Transform parent, Blk b, Mats mats)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = $"Block_{b.Id}";
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(new Vector3(b.C.x, FloorY + KeelH + b.H / 2f, b.C.y), Yaw(b.Angle));
        go.transform.localScale = new Vector3(b.L, b.H, b.B);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mats.Paint(b.Paint = mats.PaintColor(b.Id));
        int n = Mathf.Max(2, Mathf.FloorToInt((b.L - 1.4f) / 3f) + 1);
        for (int k = 0; k < n; k++)
        {
            float t = n == 1 ? 0f : -b.L / 2f + 0.7f + k * (b.L - 1.4f) / (n - 1);
            var s = GameObject.CreatePrimitive(PrimitiveType.Cube);
            UnityEngine.Object.DestroyImmediate(s.GetComponent<Collider>());
            s.transform.SetParent(parent, false);
            s.transform.SetPositionAndRotation(go.transform.position + go.transform.right * t + Vector3.down * (b.H / 2f + KeelH / 2f), go.transform.rotation);
            s.transform.localScale = new Vector3(0.4f, KeelH, b.B - 0.6f);
            s.GetComponent<MeshRenderer>().sharedMaterial = mats.Keel;
        }
        yield return r;
    }

    static Renderer Quad(Transform parent, Rect r, float y, Material m)
    {
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        UnityEngine.Object.DestroyImmediate(q.GetComponent<Collider>());
        q.transform.SetParent(parent, false);
        q.transform.SetPositionAndRotation(new Vector3(r.center.x, y, r.center.y), Quaternion.Euler(90f, 0f, 0f));
        q.transform.localScale = new Vector3(r.width, r.height, 1f);
        var mr = q.GetComponent<MeshRenderer>();
        mr.sharedMaterial = m;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        return mr;
    }

    static List<GameObject> FindTransporterModels()
    {
        var list = new List<GameObject>();
        var park = GameObject.Find("FleetPark");
        if (park == null) return list;
        foreach (Transform fleet in park.transform)
            foreach (Transform c in fleet)
                if (c.name.Contains("_tp_") && !c.name.StartsWith("Label")) list.Add(c.gameObject);
        return list;
    }

    /// <summary>방해물 하나: 블록 · 다른 방해물과 겹치지 않는 사진 안 바닥 자리. 이름을 돌려줌</summary>
    static string MakeObstacle(Transform parent, Rect view, List<Blk> blocks, List<Obs> obs, List<GameObject> tps, Mats mats, Random rng)
    {
        int kind = rng.Next(3);   // 0 트랜스포터 · 1 사람 · 2 자재
        if (kind == 0 && tps.Count == 0) kind = 2;
        for (int t = 0; t < 40; t++)
        {
            var c = new Vector2(view.xMin + 5f + (float)rng.NextDouble() * (view.width - 10f), view.yMin + 5f + (float)rng.NextDouble() * (view.height - 10f));
            float yaw = (float)rng.NextDouble() * 360f;
            GameObject go; float rad;
            if (kind == 0)
            {
                var src = tps[rng.Next(tps.Count)];
                go = UnityEngine.Object.Instantiate(src);
                var b = Bounds(go); rad = Mathf.Max(b.extents.x, b.extents.z);
                go.transform.position += new Vector3(c.x - b.center.x, FloorY - b.min.y, c.y - b.center.z);
                go.transform.RotateAround(new Vector3(c.x, 0f, c.y), Vector3.up, yaw);
            }
            else if (kind == 1)
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.transform.position = new Vector3(c.x, FloorY + 0.9f, c.y);
                go.transform.localScale = new Vector3(0.5f, 0.9f, 0.5f);
                go.GetComponent<Renderer>().sharedMaterial = mats.Person(rng);
                rad = 0.5f;
            }
            else
            {
                go = new GameObject("Material");
                float l = 2f + (float)rng.NextDouble() * 6f, w = 1f + (float)rng.NextDouble() * 1.5f;
                int layers = 1 + rng.Next(4);
                for (int k = 0; k < layers; k++)
                {
                    var p = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    p.transform.SetParent(go.transform, false);
                    p.transform.localPosition = new Vector3(0f, FloorY + 0.15f + k * 0.32f, 0f);
                    p.transform.localScale = new Vector3(l, 0.3f, w);
                    p.GetComponent<Renderer>().sharedMaterial = mats.Steel;
                }
                go.transform.SetPositionAndRotation(new Vector3(c.x, 0f, c.y), Quaternion.Euler(0f, yaw, 0f));
                rad = l / 2f + 0.3f;
            }
            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(parent, true);
            foreach (var col in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(col);
            bool hit = obs.Any(o => (o.C - c).magnitude < o.R + rad + 1f)
                       || blocks.Any(b => DistToBlock(b, c) < rad + 0.5f);
            if (hit) { UnityEngine.Object.DestroyImmediate(go); continue; }
            obs.Add(new Obs { C = c, R = rad });
            return kind == 0 ? "transporter" : kind == 1 ? "person" : "material";
        }
        return "none";
    }

    /// <summary>장면 이름표 (Label_*, 글자 TextMesh): 실제 물체가 아니므로 사진에서 뺌</summary>
    static bool IsLabel(Transform t)
    {
        for (var x = t; x != null; x = x.parent) if (x.name.StartsWith("Label")) return true;
        return t.GetComponent<TextMesh>() != null;
    }

    static float DistToBlock(Blk b, Vector2 p)
    {
        float a = b.Angle * Mathf.Deg2Rad;
        var u = new Vector2(Mathf.Cos(a), Mathf.Sin(a)); var w = new Vector2(-u.y, u.x);
        var d = p - b.C;
        float x = Mathf.Max(0f, Mathf.Abs(Vector2.Dot(d, u)) - b.L / 2f), y = Mathf.Max(0f, Mathf.Abs(Vector2.Dot(d, w)) - b.B / 2f);
        return Mathf.Sqrt(x * x + y * y);
    }

    static Bounds Bounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        var b = rs.Length > 0 ? rs[0].bounds : new Bounds(go.transform.position, Vector3.one);
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    // ───────────────────────── 렌더 · 저장 ─────────────────────────

    static void RenderFlags(Camera cam, UniversalAdditionalCameraData d, bool rgb)
    {
        cam.clearFlags = rgb ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        d.renderPostProcessing = rgb;
        d.antialiasing = AntialiasingMode.None;
        d.renderShadows = rgb;
    }

    static Texture2D Read(RenderTexture rt, Texture2D tex)
    {
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, Px, Px), 0, 0, false);
        tex.Apply(false);
        RenderTexture.active = prev;
        return tex;
    }

    /// <summary>윗면 꼭짓점 4개를 사진 좌표(px, 위가 0)로. 명령서 5장 GetCornersPx와 같은 계산 (피벗이 가운데인 1 × 1 × 1 상자)</summary>
    static Vector2[] TopCornersPx(Blk b, Camera cam)
    {
        var c = Corners(b, 0f);
        float top = float.IsNaN(b.Top) ? FloorY + KeelH + b.H : b.Top;
        return c.Select(p =>
        {
            var vp = cam.WorldToViewportPoint(new Vector3(p.x, top, p.y));
            return new Vector2(vp.x * Px, (1f - vp.y) * Px);
        }).ToArray();
    }

    /// <summary>값 0 · 1 · 2 흑백 8비트 PNG (사진과 같은 방향: 첫 줄 = 위)</summary>
    static byte[] GrayPng(byte[] cls)
    {
        // Texture2D 읽기 결과는 아래 줄이 먼저 → PNG 인코더도 같은 순서를 받으므로 그대로 둔다
        var t = new Texture2D(Px, Px, TextureFormat.R8, false, true);
        t.SetPixelData(cls, 0);
        t.Apply(false);
        var png = t.EncodeToPNG();
        UnityEngine.Object.DestroyImmediate(t);
        return png;
    }

    static string F(float v, int d = 1) => v.ToString("F" + d, System.Globalization.CultureInfo.InvariantCulture);

    // ───────────────────────── manifest ─────────────────────────

    /// <summary>전체 설정 · 시드 · 묶음별 · 적치장별 · 채운 정도 구간별 장수</summary>
    public static string WriteManifest(string outRoot)
    {
        var counts = new SortedDictionary<string, int>();
        long bad = 0; int n = 0;
        foreach (var f in Directory.GetFiles(Path.Combine(outRoot, "labels"), "*.json", SearchOption.AllDirectories))
        {
            var s = File.ReadAllText(f);
            string split = Path.GetFileName(Path.GetDirectoryName(f));
            string yard = Between(s, "\"yard_code\": \"", "\""), bin = Between(s, "\"fill_bin\": \"", "\"");
            void Add(string k) { counts[k] = counts.TryGetValue(k, out var c) ? c + 1 : 1; }
            Add($"split/{split}"); Add($"yard/{split}/{yard}"); Add($"fill/{split}/{bin}");
            bad += long.Parse(Between(s, "\"other_color\": ", " "));
            n++;
        }
        var j = new StringBuilder("{\n");
        j.Append($"  \"name\": \"shipyard_yard_topview\",\n  \"created\": \"{DateTime.Now:yyyy-MM-dd HH:mm}\",\n  \"source\": \"Unity ShipyardSite (Scripts/Editor/ShipyardDataset.cs)\",\n");
        j.Append($"  \"master_seed\": {MasterSeed},\n  \"seed_rule\": \"seed = master_seed + index (index 0 = img_000001)\",\n  \"images\": {n},\n");
        j.Append($"  \"camera\": {{ \"projection\": \"orthographic\", \"rotation\": [90, 0, 0], \"width\": {Px}, \"height_px\": {Px}, \"orthoSize\": {F(OrthoSize)}, \"height\": {F(CamHeight)}, \"m_per_px\": {F(MPerPx)}, \"image_up\": \"+z (north)\", \"image_right\": \"+x\" }},\n");
        j.Append("  \"classes\": { \"0\": \"unusable (black)\", \"1\": \"free yard floor (0,255,0)\", \"2\": \"block (255,0,0)\" },\n");
        j.Append("  \"split_rule\": \"fill bin = index % 5, group = (index / 5) % 10: 0-7 train, 8 val, 9 test\",\n");
        j.Append("  \"fill_bins\": [\"0-10\", \"10-30\", \"30-50\", \"50-70\", \"70-90\"],\n");
        j.Append($"  \"block_catalog\": \"BlockCatalog v{BlockCatalog.Version} (L {BlockCatalog.LMin}-{BlockCatalog.LMax}, B {BlockCatalog.BMin}-{BlockCatalog.BMax} triangular; B > {BlockCatalog.NarrowMaxWidth} only in E2)\",\n");
        j.Append($"  \"block_gap_m\": {F(YardArea.Margin * 2f)},\n  \"keel_height_m\": {F(KeelH)},\n");
        j.Append("  \"size_m\": \"[length, breadth, height]\", \"angle_deg\": \"length axis from +x toward +z (counter-clockwise seen from above)\",\n");
        j.Append($"  \"mask_other_color_pixels\": {bad},\n");
        j.Append("  \"counts\": {\n" + string.Join(",\n", counts.Select(kv => $"    \"{kv.Key}\": {kv.Value}")) + "\n  }\n}\n");
        File.WriteAllText(Path.Combine(outRoot, "manifest.json"), j.ToString(), new UTF8Encoding(false));
        return $"manifest: {n}장, 섞인 색 {bad}";
    }

    static string Between(string s, string a, string b)
    {
        int i = s.IndexOf(a, StringComparison.Ordinal); if (i < 0) return "";
        i += a.Length; int k = s.IndexOfAny(b == " " ? new[] { ',', ' ', '}', '\n' } : b.ToCharArray(), i);
        return k < 0 ? s.Substring(i) : s.Substring(i, k - i);
    }

    // ───────────────────────── 재질 ─────────────────────────

    class Mats : IDisposable
    {
        readonly List<UnityEngine.Object> made = new();
        public readonly Material Black, Red, Green, Keel, Steel;
        readonly Dictionary<Color, Material> paint = new();
        readonly Texture2D[] stains;
        static readonly Color[] Palette =
        {
            new(0.55f, 0.25f, 0.2f), new(0.62f, 0.3f, 0.24f), new(0.45f, 0.47f, 0.5f), new(0.33f, 0.35f, 0.37f),
            new(0.6f, 0.62f, 0.6f), new(0.4f, 0.46f, 0.42f), new(0.7f, 0.68f, 0.62f),
        };

        public Mats()
        {
            Black = Unlit(Color.black); Red = Unlit(Color.red); Green = Unlit(Color.green);
            Keel = Lit(new Color(0.42f, 0.36f, 0.28f), 0.1f); Steel = Lit(new Color(0.3f, 0.31f, 0.33f), 0.4f);
            var rng = new Random(MasterSeed);
            stains = Enumerable.Range(0, 4).Select(_ => StainTex(rng)).ToArray();
        }

        Material Unlit(Color c)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { hideFlags = HideFlags.DontSave };
            m.SetColor("_BaseColor", c);
            made.Add(m); return m;
        }

        Material Lit(Color c, float smooth, Texture2D tex = null)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { hideFlags = HideFlags.DontSave };
            m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", smooth);
            if (tex != null) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", new Vector2(3f, 1f)); }
            made.Add(m); return m;
        }

        public Color PaintColor(int id) => Palette[(id * 7919) % Palette.Length];
        public Material Paint(Color c) { if (!paint.TryGetValue(c, out var m)) paint[c] = m = Lit(c, 0.35f); return m; }

        public Material Person(Random rng) => Lit(Color.HSVToRGB((float)rng.NextDouble(), 0.6f, 0.8f), 0.2f);

        /// <summary>바닥 덮개: dry 콘크리트 · wet 어둡고 매끈 · stain 얼룩 텍스처 (사진마다 새로)</summary>
        public Material Floor(string kind, Random rng)
        {
            float g = 0.5f + (float)rng.NextDouble() * 0.15f;
            var c = new Color(g, g * 0.98f, g * 0.93f);
            if (kind == "wet") return Lit(c * 0.55f, 0.75f + (float)rng.NextDouble() * 0.2f);
            if (kind == "stain")
            {
                var m = Lit(c, 0.15f, stains[rng.Next(stains.Length)]);
                m.SetTextureOffset("_BaseMap", new Vector2((float)rng.NextDouble(), (float)rng.NextDouble()));
                return m;
            }
            return Lit(c, 0.1f);
        }

        Texture2D StainTex(Random rng)
        {
            const int n = 256;
            var t = new Texture2D(n, n, TextureFormat.RGB24, true) { hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Repeat };
            var px = new Color[n * n];
            float ox = (float)rng.NextDouble() * 100f, oy = (float)rng.NextDouble() * 100f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float v = Mathf.PerlinNoise(ox + x / 40f, oy + y / 40f) * 0.6f + Mathf.PerlinNoise(ox + x / 9f, oy + y / 9f) * 0.4f;
                    float s = Mathf.SmoothStep(0f, 1f, (v - 0.55f) * 4f);   // 짙은 얼룩 (기름 · 녹물)
                    float k = 1f - 0.45f * s;
                    px[y * n + x] = new Color(k, k * (0.97f + 0.03f * s), k * (0.92f - 0.1f * s));
                }
            t.SetPixels(px); t.Apply(true);
            made.Add(t); return t;
        }

        public void Dispose() { foreach (var o in made) if (o) UnityEngine.Object.DestroyImmediate(o); }
    }
}
