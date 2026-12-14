using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// 정사영상 촬영 (2026-12-14). 드론에 붙인다 (DroneInspectorController와 같은 오브젝트).
///
/// 실제 방식 (팀 자료):
///   1) 격자 경로로 날며 앞뒤 70~80 %, 옆 60~70 % 겹치게 사진을 찍음
///   2) 사진측량 프로그램(WebODM/OpenDroneMap, Pix4D, Metashape, DJI Terra)이 3D 복원 → 위에서 본 이미지로 합침 (수십 분 ~ 몇 시간)
///   3) 땅에 위치를 아는 표시(지상기준점, GCP)를 두면 m 단위 축척·위치가 정확해짐
/// 여기서 하는 것 (시뮬레이션):
///   1) SurveyPlan 격자 경로로 자동 비행, 사진 자리를 지나면 짐벌 카메라로 1024×768 한 장을 찍음
///   2) 사진 네 모서리 광선을 땅(GroundY) 평면에 투영해 모자이크 RenderTexture에 바로 붙임 (사진 자세를 알므로 3D 복원 생략)
///      사진 가운데만 붙여(겹침 빼고 + 15 %) 높은 블록의 기울어 보임을 줄임. 그래도 땅 기준 투영이라 블록 옆면이 조금 보임
///      = 일반 정사영상의 한계 그대로 (트루 정사영상은 3D 형상이 있어야 함)
///   3) GPS 오차를 흉내 냄: 촬영마다 위치에 비행 전체 치우침(gpsBias) + 사진마다 흔들림(gpsJitter)을 더해 투영
///      GCP가 찍힌 사진에서 그 GCP가 투영된 자리와 실제 자리의 차이를 모아 치우침을 추정 → 화면에서 모자이크를 그만큼 옮겨 보정
///   에디터·PC 빌드에서 exportPhotos를 켜면 사진 PNG와 자세 CSV(poses.csv)·GCP CSV를 Captures/Survey_시각/에 저장 → WebODM 등에 넣어 볼 수 있음
/// </summary>
public class DroneSurvey : MonoBehaviour
{
    [SerializeField] DroneInspectorController drone;
    [Tooltip("Unlit/Texture 머티리얼 (M_OrthoBlit). 모자이크에 사진을 붙이고 GCP 판을 그릴 때 씀")]
    [SerializeField] Material blitMaterial;
    [SerializeField] int mosaicMaxPx = 2048;
    [SerializeField] float surveyFov = 50f;

    [Header("GPS 오차 흉내 (m)")]
    [SerializeField] float gpsBias = 1.6f;
    [SerializeField] float gpsJitter = 0.25f;

    [Header("사진 저장 (WebGL에서는 안 됨)")]
    [SerializeField] bool exportPhotos;

    public SurveyPlan Plan { get; private set; }
    public RenderTexture Mosaic => mosaic;
    public int PhotosTaken { get; private set; }
    public bool Running => drone != null && drone.AutoMode && Plan != null && !done;
    public bool Done => done && PhotosTaken > 0;
    public bool Configured => hasArea;
    public string ExportFolder { get; private set; }

    public struct Gcp
    {
        public string Name;
        public Vector3 Pos;          // 실제 위치 (측량값)
        public Vector3 EstSum;       // 사진에서 투영해 얻은 위치 합 (보정 전)
        public int Seen;
        public Vector3 Est => Seen > 0 ? EstSum / Seen : Pos;
    }
    public readonly List<Gcp> Gcps = new();

    /// <summary>GCP로 추정한 위치 치우침 (투영 위치 − 실제). 화면에서 모자이크를 이만큼 되돌려 그림</summary>
    public Vector3 EstimatedBias
    {
        get
        {
            Vector3 s = Vector3.zero; int n = 0;
            foreach (var g in Gcps) if (g.Seen > 0) { s += g.Est - g.Pos; n++; }
            return n > 0 ? s / n : Vector3.zero;
        }
    }
    public int GcpSeen { get { int n = 0; foreach (var g in Gcps) if (g.Seen > 0) n++; return n; } }

    /// <summary>GCP 평균 오차 (m). corrected = 추정 치우침을 뺀 뒤</summary>
    public float GcpError(bool corrected)
    {
        var bias = corrected ? EstimatedBias : Vector3.zero;
        float s = 0f; int n = 0;
        foreach (var g in Gcps)
            if (g.Seen > 0) { var d = g.Est - bias - g.Pos; d.y = 0f; s += d.magnitude; n++; }
        return n > 0 ? s / n : 0f;
    }

    Rect area;
    float groundY;
    bool hasArea, done;
    RenderTexture mosaic, photo;
    int lineIdx = -1, photoIdx;
    Vector3 bias;
    System.Random rng = new(7);
    readonly List<GameObject> gcpMarkers = new();
    StringBuilder poseCsv;

    void Awake()
    {
        if (drone == null) drone = GetComponent<DroneInspectorController>();
    }

    void OnDestroy()
    {
        if (mosaic != null) { mosaic.Release(); Destroy(mosaic); }
        if (photo != null) { photo.Release(); Destroy(photo); }
    }

    /// <summary>촬영 구역(위에서 본 x·z 사각형)과 땅 높이. GCP 판을 네 모서리 안쪽과 가운데에 놓는다</summary>
    public void Configure(Rect xzArea, float ground, float gcpInset = 8f)
    {
        area = xzArea; groundY = ground; hasArea = true;
        foreach (var m in gcpMarkers) if (m != null) Destroy(m);
        gcpMarkers.Clear(); Gcps.Clear();
        var pts = new[]
        {
            new Vector2(area.xMin + gcpInset, area.yMin + gcpInset), new Vector2(area.xMax - gcpInset, area.yMin + gcpInset),
            new Vector2(area.xMax - gcpInset, area.yMax - gcpInset), new Vector2(area.xMin + gcpInset, area.yMax - gcpInset),
            area.center,
        };
        for (int i = 0; i < pts.Length; i++)
        {
            var p = new Vector3(pts[i].x, ground, pts[i].y);
            Gcps.Add(new Gcp { Name = "GCP" + (i + 1), Pos = p });
            gcpMarkers.Add(MakeMarker("GCP" + (i + 1), p));
        }
        Plan = MakePlan();
    }

    SurveyPlan MakePlan() => SurveyPlan.Build(area, groundY, DroneSpec.SurveyAltitude, surveyFov,
        (float)DroneSpec.PhotoWidthPx / DroneSpec.PhotoHeightPx, DroneSpec.FrontOverlap, DroneSpec.SideOverlap);

    /// <summary>지상기준점 판: 2 × 2 m 흑백 바둑판 (사진에서 찾기 쉬운 무늬). 충돌체 없음</summary>
    GameObject MakeMarker(string name, Vector3 p)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform.parent, false);
        go.transform.position = p + Vector3.up * 0.02f;
        go.transform.localScale = new Vector3(2f, 0.04f, 2f);
        var tex = new Texture2D(2, 2) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        tex.SetPixels(new[] { Color.white, Color.black, Color.black, Color.white });
        tex.Apply();
        var r = go.GetComponent<Renderer>();
        if (blitMaterial != null) r.material = new Material(blitMaterial) { mainTexture = tex };
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    /// <summary>자동 비행 시작할 때 부름 (DroneInspectorController.RouteProvider): 모자이크 비우고 경유점 돌려줌</summary>
    public List<DroneWaypoint> StartRoute()
    {
        if (!hasArea) return new List<DroneWaypoint>();
        if (drone.GimbalCamera != null) drone.GimbalCamera.fieldOfView = surveyFov;
        Plan = MakePlan();
        float aspect = area.width / Mathf.Max(1f, area.height);
        int w = aspect >= 1f ? mosaicMaxPx : Mathf.RoundToInt(mosaicMaxPx * aspect);
        int h = aspect >= 1f ? Mathf.RoundToInt(mosaicMaxPx / aspect) : mosaicMaxPx;
        if (mosaic == null || mosaic.width != w || mosaic.height != h)
        {
            if (mosaic != null) { mosaic.Release(); Destroy(mosaic); }
            mosaic = new RenderTexture(w, h, 0) { name = "RT_OrthoMosaic", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            mosaic.Create();
        }
        if (photo == null)
        {
            photo = new RenderTexture(DroneSpec.PhotoWidthPx, DroneSpec.PhotoHeightPx, 24) { name = "RT_SurveyPhoto" };
            photo.Create();
        }
        var prev = RenderTexture.active;
        RenderTexture.active = mosaic;
        GL.Clear(true, true, new Color(0.12f, 0.12f, 0.13f));
        RenderTexture.active = prev;

        PhotosTaken = 0; lineIdx = -1; photoIdx = 0; done = false;
        for (int i = 0; i < Gcps.Count; i++) { var g = Gcps[i]; g.EstSum = Vector3.zero; g.Seen = 0; Gcps[i] = g; }
        float ang = (float)rng.NextDouble() * Mathf.PI * 2f;
        bias = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * gpsBias;
        StartExport();
        return Plan.Waypoints();
    }

    void LateUpdate()
    {
        if (Plan == null || done || drone == null) return;
        if (!drone.AutoMode) { if (PhotosTaken > 0 || lineIdx >= 0) Finish(); return; }
        if (drone.Autopilot.State != DroneState.Patrol) { if (drone.Autopilot.State == DroneState.Return && PhotosTaken > 0) Finish(); return; }
        // 경유점 2개 = 줄 하나 (시작, 끝). 끝으로 가는 중(홀수 번호)에만 찍음
        int wi = drone.Autopilot.Index;
        if (wi % 2 == 0) return;
        int li = wi / 2;
        if (li >= Plan.Lines.Count) return;
        if (li != lineIdx) { lineIdx = li; photoIdx = 0; }
        var line = Plan.Lines[li];
        if (photoIdx >= line.Photos) return;
        var p = drone.transform.position;
        var target = line.Photo(photoIdx);
        if (Vector3.Dot(p - target, line.Dir) >= 0f)
        {
            Capture();
            photoIdx++;
        }
    }

    void Finish()
    {
        done = true;
        if (poseCsv != null && ExportFolder != null) WriteExportFiles();
    }

    // ---------------- 촬영 · 투영 ----------------
    void Capture()
    {
        var cam = drone.GimbalCamera;
        if (cam == null || mosaic == null) return;
        var prevTarget = cam.targetTexture;
        cam.targetTexture = photo;
        cam.Render();

        // GPS 위치 오차: 비행 전체 치우침 + 이번 사진 흔들림 (수평만)
        var j = (float)rng.NextDouble() * Mathf.PI * 2f;
        var noise = bias + new Vector3(Mathf.Cos(j), 0f, Mathf.Sin(j)) * gpsJitter * (float)rng.NextDouble();

        // 붙일 부분 (사진 가운데): 다음 사진·다음 줄과 겹치는 만큼 빼고 15 % 여유
        float fy = Mathf.Min(1f, (1f - Plan.FrontOverlap) * 1.15f);
        float fx = Mathf.Min(1f, (1f - Plan.SideOverlap) * 1.15f);
        if (photoIdx == 0 || photoIdx == Plan.Lines[lineIdx].Photos - 1) fy = Mathf.Min(1f, fy * 2.2f);   // 줄 양 끝 사진은 바깥쪽까지
        if (lineIdx == 0 || lineIdx == Plan.Lines.Count - 1) fx = Mathf.Min(1f, fx * 2.2f);              // 첫·끝 줄은 구역 가장자리까지
        float u0 = 0.5f - fx / 2f, u1 = 0.5f + fx / 2f, v0 = 0.5f - fy / 2f, v1 = 0.5f + fy / 2f;
        var uv = new[] { new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1) };
        var ground = new Vector3[4];
        bool ok = true;
        for (int i = 0; i < 4; i++) ok &= Project(cam, uv[i], out ground[i]);
        if (ok)
        {
            for (int i = 0; i < 4; i++) ground[i] += noise;
            DrawQuad(ground, uv);
        }

        // GCP 찾기: 사진 안에 보이고 가리는 것이 없으면, 그 픽셀을 같은 방식(오차 포함)으로 투영한 자리를 기록
        for (int g = 0; g < Gcps.Count; g++)
        {
            var gc = Gcps[g];
            var vp = cam.WorldToViewportPoint(gc.Pos);
            if (vp.z <= 0f || vp.x < u0 || vp.x > u1 || vp.y < v0 || vp.y > v1) continue;
            var from = cam.transform.position;
            var to = gc.Pos + Vector3.up * 0.05f;
            if (Physics.Raycast(from, (to - from).normalized, out var hit, Vector3.Distance(from, to) - 0.3f, ~0, QueryTriggerInteraction.Ignore)
                && !hit.transform.IsChildOf(drone.transform)) continue;   // 블록이 가림
            if (!Project(cam, new Vector2(vp.x, vp.y), out var est)) continue;
            gc.EstSum += est + noise; gc.Seen++;
            Gcps[g] = gc;
        }

        if (poseCsv != null) Export(cam, noise);
        cam.targetTexture = prevTarget;
        cam.ResetAspect();
        PhotosTaken++;
    }

    /// <summary>화면 좌표(0~1) 광선을 땅 평면 y = groundY에 맞힘</summary>
    bool Project(Camera cam, Vector2 viewport, out Vector3 hit)
    {
        var ray = cam.ViewportPointToRay(new Vector3(viewport.x, viewport.y, 0f));
        hit = default;
        if (ray.direction.y > -1e-4f) return false;
        float t = (groundY - ray.origin.y) / ray.direction.y;
        hit = ray.origin + ray.direction * t;
        return true;
    }

    /// <summary>땅 위 네 점(월드) → 모자이크 좌표(구역 x·z를 0~1로)에 사진 부분(uv)을 그림</summary>
    void DrawQuad(Vector3[] ground, Vector2[] uv)
    {
        if (blitMaterial == null) return;
        var prev = RenderTexture.active;
        RenderTexture.active = mosaic;
        GL.PushMatrix();
        GL.LoadOrtho();
        blitMaterial.mainTexture = photo;
        blitMaterial.SetPass(0);
        GL.Begin(GL.QUADS);
        for (int i = 0; i < 4; i++)
        {
            GL.TexCoord2(uv[i].x, uv[i].y);
            GL.Vertex3((ground[i].x - area.xMin) / area.width, (ground[i].z - area.yMin) / area.height, 0f);
        }
        GL.End();
        GL.PopMatrix();
        RenderTexture.active = prev;
    }

    // ---------------- 저장 (에디터 · PC 빌드) ----------------
    void StartExport()
    {
        poseCsv = null; ExportFolder = null;
#if !UNITY_WEBGL || UNITY_EDITOR
        if (!exportPhotos) return;
        ExportFolder = System.IO.Path.Combine(Application.dataPath, "..", "Captures", "Survey_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        System.IO.Directory.CreateDirectory(ExportFolder);
        poseCsv = new StringBuilder("image,x,y,z,yaw_deg,gimbal_pitch_deg,vfov_deg,gps_x,gps_z\n");
#endif
    }

    void Export(Camera cam, Vector3 noise)
    {
#if !UNITY_WEBGL || UNITY_EDITOR
        var prev = RenderTexture.active;
        RenderTexture.active = photo;
        var tex = new Texture2D(photo.width, photo.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, photo.width, photo.height), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        string file = $"IMG_{PhotosTaken + 1:0000}.png";
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(ExportFolder, file), tex.EncodeToPNG());
        Destroy(tex);
        var p = cam.transform.position;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        poseCsv.AppendLine(string.Format(ci, "{0},{1:F3},{2:F3},{3:F3},{4:F1},{5:F1},{6:F1},{7:F3},{8:F3}",
            file, p.x, p.y, p.z, cam.transform.eulerAngles.y, drone.GimbalPitch, cam.fieldOfView, p.x + noise.x, p.z + noise.z));
#endif
    }

    void WriteExportFiles()
    {
#if !UNITY_WEBGL || UNITY_EDITOR
        System.IO.File.WriteAllText(System.IO.Path.Combine(ExportFolder, "poses.csv"), poseCsv.ToString());
        var g = new StringBuilder("name,x,y,z\n");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var c in Gcps) g.AppendLine(string.Format(ci, "{0},{1:F3},{2:F3},{3:F3}", c.Name, c.Pos.x, c.Pos.y, c.Pos.z));
        System.IO.File.WriteAllText(System.IO.Path.Combine(ExportFolder, "gcp.csv"), g.ToString());
        Debug.Log($"Survey: 사진 {PhotosTaken}장 저장 → {ExportFolder}");
#endif
        poseCsv = null;
    }
}
