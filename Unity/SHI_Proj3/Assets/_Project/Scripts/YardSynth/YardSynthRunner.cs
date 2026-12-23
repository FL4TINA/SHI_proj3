using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 가상 적치장 데이터셋 생성기 (팀 「데이터 설명서 v0.4」 형식). Play 중에 StartRun을 부르면 한 프레임에 한 장씩 만든다.
///
/// 출력 (저장소 루트 data/yard_synth_v2, git 제외):
///   {split}/images/{id}.png           RGB 2048×1536
///   {split}/instance_masks/{id}.png   16bit, 값 = instance_id (0 = 블록 아님)
///   {split}/semantic_masks/{id}.png   8bit, 값 = 클래스 0 ~ 6
///   tables/images.csv, blocks.csv, zones.csv, transport_log.csv, generation_config.json
///   COCO JSON은 tools/yard_synth/to_coco.py가 표와 마스크로 만든다
///
/// 이미지 번호 i의 장면은 시드 BaseSeed + i로 늘 똑같이 다시 만들 수 있다.
/// </summary>
public class YardSynthRunner : MonoBehaviour
{
    [SerializeField] Camera cam;
    [SerializeField] Light sun;
    [SerializeField] Shader idShader;
    [SerializeField] string outputFolder = "data/yard_synth_v2";   // 저장소 루트 기준

    // 5,000장: 설명서 비율(3500 : 750 : 750 : 500 = 5,500장)을 5,000장에 맞춰 줄인 값
    [SerializeField] int trainCount = 3182, valCount = 682, testCount = 682, oodCount = 454;

    public int Total => trainCount + valCount + testCount + oodCount;
    public int Done { get; private set; }
    public int Target { get; private set; }
    public bool Running { get; private set; }
    public float LastMs { get; private set; }
    public string LastError { get; private set; }
    public string OutputRoot => Path.GetFullPath(Path.Combine(Application.dataPath, "../../..", outputFolder));

    YardSceneBuilder builder;
    YardCapture capture;
    RenderPipelineAsset prevPipeline;
    UniversalRenderPipelineAsset clonedPipeline;
    ushort[] instance;
    byte[] semantic;

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    void OnEnable()
    {
        // 그림자가 화면 전체(최대 240 × 180 m)를 덮도록 파이프라인 설정을 복제해 이 장면에서만 쓴다 (원본 에셋은 안 바뀜)
        prevPipeline = QualitySettings.renderPipeline;
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
        {
            clonedPipeline = Instantiate(urp);
            clonedPipeline.name = urp.name + " (YardSynth)";
            clonedPipeline.shadowDistance = YardSynthSpec.CameraHeight + 60f;
            clonedPipeline.shadowCascadeCount = 1;
            clonedPipeline.mainLightShadowmapResolution = 4096;
            QualitySettings.renderPipeline = clonedPipeline;
        }
    }

    void OnDisable()
    {
        if (clonedPipeline != null)
        {
            QualitySettings.renderPipeline = prevPipeline;
            Destroy(clonedPipeline);
            clonedPipeline = null;
        }
        builder?.Clear();
        capture?.Dispose();
        capture = null;
        YardTextures.ClearCache();
    }

    public string SplitOf(int index)
    {
        if (index < trainCount) return "train";
        if (index < trainCount + valCount) return "val";
        if (index < trainCount + valCount + testCount) return "test";
        return "test_ood";
    }

    /// <summary>번호 start부터 count장 (count ≤ 0이면 끝까지). start = 0이면 표를 새로 쓰고, 아니면 이어 붙인다</summary>
    public void StartRun(int start = 0, int count = 0)
    {
        if (Running) return;
        StartCoroutine(Run(start, count <= 0 ? Total - start : Mathf.Min(count, Total - start)));
    }

    public void Stop() => stopRequested = true;
    bool stopRequested;

    IEnumerator Run(int start, int count)
    {
        Running = true;
        stopRequested = false;
        LastError = null;
        Done = 0;
        Target = count;
        builder ??= new YardSceneBuilder();
        capture ??= new YardCapture(idShader != null ? idShader : Shader.Find("Hidden/YardSynth/Id"));
        instance ??= new ushort[YardCapture.W * YardCapture.H];
        semantic ??= new byte[YardCapture.W * YardCapture.H];

        string root = OutputRoot;
        Directory.CreateDirectory(Path.Combine(root, "tables"));
        foreach (var s in new[] { "train", "val", "test", "test_ood" })
            foreach (var sub in new[] { "images", "instance_masks", "semantic_masks" })
                Directory.CreateDirectory(Path.Combine(root, s, sub));
        WriteConfig(root);

        bool fresh = start == 0;
        // 설명서 열 순서 그대로, 끝에 추가 열 (설명서에 없는 것)
        using var images = Table(root, "images.csv", fresh,
            "image_id,file_name,width,height,ortho_size_m,gsd_cm_per_px,cam_x_m,cam_y_m,cam_yaw_deg,layout_type,layout_id,sun_elevation_deg,weather,ground_texture,split,seed" +
            ",tilt_deg,sun_azimuth_deg,noise_sigma,extreme_condition,equipment,ood_factors");
        using var blocks = Table(root, "blocks.csv", fresh,
            "block_id,ship_id,block_no,image_id,instance_id,zone_id,block_type,outline,length_m,width_m,height_m,footprint_area_m2,x_m,y_m,rotation_deg,bbox_x,bbox_y,bbox_w,bbox_h,mask_area_px,occluded_ratio");
        using var zones = Table(root, "zones.csv", fresh,
            "zone_id,image_id,zone_polygon_px,zone_polygon_m,aisle_polygons_px,no_storage_polygons_px,zone_area_m2,aisle_area_m2,no_storage_area_m2,storable_area_m2,occupied_area_m2,free_area_m2,occupancy_rate,block_count" +
            ",aisle_polygons_m,no_storage_polygons_m");
        using var logs = Table(root, "transport_log.csv", fresh,
            "log_id,ship_id,block_no,image_id,event,transporter_id,zone_id,x_m,y_m,angle_deg,logged_at");

        for (int i = start; i < start + count && !stopRequested; i++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                MakeOne(i, root, images, blocks, zones, logs);
            }
            catch (System.Exception e)
            {
                LastError = $"{i}: {e.Message}";
                Debug.LogException(e);
                builder.Clear();
                break;
            }
            LastMs = sw.ElapsedMilliseconds;
            Done++;
            if (Done % 50 == 0) Debug.Log($"[YardSynth] {Done}/{count} (한 장 {LastMs:0} ms)");
            yield return null;
        }
        Running = false;
        Debug.Log($"[YardSynth] 끝: {Done}장 → {root}{(LastError != null ? " · 오류 " + LastError : "")}");
    }

    void MakeOne(int index, string root, StreamWriter images, StreamWriter blocksCsv, StreamWriter zonesCsv, StreamWriter logsCsv)
    {
        string split = SplitOf(index);
        var f = YardLayout.Generate(index, YardSynthSpec.BaseSeed + index, split);
        builder.Build(f, cam, sun);
        cam.targetTexture = capture.RgbTarget;   // WorldToScreenPoint도 2048×1536 기준이 되게

        byte[] rgb = capture.RenderRgb(cam, f.NoiseSigma, new System.Random(f.Seed ^ 0x5bd1e995));
        capture.RenderLabels(cam, builder.Tagged, instance, semantic);

        string id = f.ImageId;
        File.WriteAllBytes(Path.Combine(root, split, "images", id + ".png"), rgb);
        File.WriteAllBytes(Path.Combine(root, split, "instance_masks", id + ".png"), YardCapture.EncodeInstance(instance));
        File.WriteAllBytes(Path.Combine(root, split, "semantic_masks", id + ".png"), YardCapture.EncodeSemantic(semantic));

        // ── images.csv: 카메라 중심 = 화면 가운데 광선이 바닥(y = 0)에 닿는 점 (기울기까지 반영), 적치장 좌표
        Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        Vector3 hit = ray.origin + ray.direction * (-ray.origin.y / ray.direction.y);
        Vector2 camYard = f.ToYard(new Vector2(hit.x, hit.z));
        var equipCount = new SortedDictionary<string, int>();
        foreach (var e in f.Equipment)
        {
            string k = e.Kind.ToString().ToLowerInvariant();
            equipCount[k] = equipCount.TryGetValue(k, out int c) ? c + 1 : 1;
        }
        var equipText = new List<string>();
        foreach (var kv in equipCount) equipText.Add(kv.Key + ":" + kv.Value);
        images.WriteLine(string.Join(",",
            id, $"{split}/images/{id}.png", YardCapture.W, YardCapture.H, F(f.OrthoSize, 3), F(f.Gsd, 4), F(camYard.x, 2), F(camYard.y, 2), F(f.CamYawDeg, 1),
            f.LayoutType, f.LayoutId, F(f.SunElevation, 1), f.Weather, f.Ground, split, f.Seed,
            F(f.TiltDeg, 2), F(f.SunAzimuth, 1), F(f.NoiseSigma, 2), f.Extreme, string.Join("|", equipText), string.Join("|", f.OodFactors)));

        // ── blocks.csv: 박스·픽셀 수는 실제로 찍힌 인스턴스 마스크에서
        int n = f.Blocks.Count;
        var cnt = new int[n + 1];
        var minX = new int[n + 1]; var minY = new int[n + 1]; var maxX = new int[n + 1]; var maxY = new int[n + 1];
        for (int k = 0; k <= n; k++) { minX[k] = minY[k] = int.MaxValue; maxX[k] = maxY[k] = -1; }
        for (int y = 0, p = 0; y < YardCapture.H; y++)
            for (int x = 0; x < YardCapture.W; x++, p++)
            {
                int v = instance[p];
                if (v == 0 || v > n) continue;
                cnt[v]++;
                if (x < minX[v]) minX[v] = x; if (x > maxX[v]) maxX[v] = x;
                if (y < minY[v]) minY[v] = y; if (y > maxY[v]) maxY[v] = y;
            }
        float pxArea = (f.Gsd / 100f) * (f.Gsd / 100f);   // 1픽셀 넓이 m²
        foreach (var b in f.Blocks)
        {
            int v = b.InstanceId;
            bool seen = cnt[v] > 0;
            float expectedPx = b.Shape.FootprintArea / pxArea;
            float occluded = Mathf.Clamp01(1f - cnt[v] / expectedPx);
            Vector2 yard = f.ToYard(b.Pos);
            blocksCsv.WriteLine(string.Join(",",
                $"{id}_B{v:00}", b.ShipId, b.BlockNo, id, v, b.Zone.Id, b.Shape.Type, b.Shape.Outline,
                F(b.Shape.Length, 2), F(b.Shape.Width, 2), F(b.Shape.Height, 2), F(b.Shape.FootprintArea, 2), F(yard.x, 2), F(yard.y, 2), F(YardLayout.YardAngle(b), 1),
                seen ? minX[v] : 0, seen ? minY[v] : 0, seen ? maxX[v] - minX[v] + 1 : 0, seen ? maxY[v] - minY[v] + 1 : 0,
                cnt[v], F(occluded, 3)));
        }

        // ── zones.csv: 빈 면적 = 적치 가능 면적(전체 − 통로 − 금지 구역) − 적치 면적
        foreach (var z in f.Zones)
        {
            var aisles = z.Aisles.ConvertAll(Poly2D.RectPoly);
            var noStore = z.NoStorage.ConvertAll(Poly2D.RectPoly);
            float storable = z.StorableArea;
            zonesCsv.WriteLine(string.Join(",",
                z.Id, id, Q(PolyJson(z.Polygon, true, f)), Q(PolyJson(z.Polygon, false, f)), Q(PolysJson(aisles, true, f)), Q(PolysJson(noStore, true, f)),
                F(z.Area, 2), F(z.AisleArea, 2), F(z.NoStorageArea, 2), F(storable, 2), F(z.OccupiedArea, 2), F(storable - z.OccupiedArea, 2),
                F(z.OccupiedArea / storable, 4), z.BlockCount,
                Q(PolysJson(aisles, false, f)), Q(PolysJson(noStore, false, f))));
        }

        // ── transport_log.csv (가상 운반 기록, 약 2 % 누락)
        foreach (var lg in f.Logs)
        {
            var b = lg.Block;
            logsCsv.WriteLine(string.Join(",",
                $"L{id}_{b.InstanceId:00}", b.ShipId, b.BlockNo, id, "unload", lg.TransporterId, b.Zone.Id,
                F(lg.YardPos.x, 2), F(lg.YardPos.y, 2), F(lg.AngleDeg, 1), lg.Time.ToString("yyyy-MM-dd'T'HH:mm:ss", Inv) + "+09:00"));
        }
        images.Flush(); blocksCsv.Flush(); zonesCsv.Flush(); logsCsv.Flush();

        builder.Clear();
    }

    /// <summary>바닥 점 → 이미지 픽셀 (왼쪽 위 원점, y 아래로)</summary>
    Vector2 ToPixel(Vector2 ground)
    {
        Vector3 s = cam.WorldToScreenPoint(new Vector3(ground.x, 0f, ground.y));
        return new Vector2(s.x, YardCapture.H - s.y);
    }

    /// <summary>다각형 → JSON 좌표 목록. pixel = true면 이미지 픽셀, false면 적치장 좌표 m</summary>
    string PolyJson(Vector2[] poly, bool pixel, YardFrame f)
    {
        var sb = new StringBuilder("[");
        for (int k = 0; k < poly.Length; k++)
        {
            Vector2 p = pixel ? ToPixel(poly[k]) : f.ToYard(poly[k]);
            if (k > 0) sb.Append(',');
            sb.Append('[').Append(F(p.x, pixel ? 1 : 2)).Append(',').Append(F(p.y, pixel ? 1 : 2)).Append(']');
        }
        return sb.Append(']').ToString();
    }

    string PolysJson(List<Vector2[]> polys, bool pixel, YardFrame f)
    {
        var sb = new StringBuilder("[");
        for (int i = 0; i < polys.Count; i++) { if (i > 0) sb.Append(','); sb.Append(PolyJson(polys[i], pixel, f)); }
        return sb.Append(']').ToString();
    }

    static string Q(string s) => "\"" + s + "\"";

    static string F(float v, int digits) => v.ToString("F" + digits, Inv);

    static StreamWriter Table(string root, string name, bool fresh, string header)
    {
        string path = Path.Combine(root, "tables", name);
        bool writeHeader = fresh || !File.Exists(path) || new FileInfo(path).Length == 0;
        var w = new StreamWriter(path, append: !fresh, new UTF8Encoding(false));
        if (writeHeader) w.WriteLine(header);
        return w;
    }

    void WriteConfig(string root)
    {
        var splits = new Dictionary<string, int> { ["train"] = trainCount, ["val"] = valCount, ["test"] = testCount, ["test_ood"] = oodCount };
        var cfg = YardSynthSpec.ToConfig(splits, Application.unityVersion);
        File.WriteAllText(Path.Combine(root, "generation_config.json"), JsonConvert.SerializeObject(cfg, Formatting.Indented), new UTF8Encoding(false));
    }

    void OnGUI()
    {
        if (!Running && Done == 0) return;
        UiFont.Apply();
        GUI.Box(new Rect(10, 10, 420, 28), Running ? $"생성 중 {Done}/{Target} · 한 장 {LastMs:0} ms" : $"완료 {Done}장{(LastError != null ? " · 오류" : "")}");
    }
}
