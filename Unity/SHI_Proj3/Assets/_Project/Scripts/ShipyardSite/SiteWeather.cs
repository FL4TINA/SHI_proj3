using UnityEngine;

/// <summary>
/// 가상 조선소 날씨 (2026-12-13): 맑음 / 흐림 / 비 / 안개 / 눈을 해·하늘·주변광·안개·빗줄기·눈송이로 보여 준다. ShipyardSiteHud의 날씨 버튼이 바꾼다.
/// 달력 모드(기본): 시뮬레이션 1일차 = startDate, 하루가 바뀔 때마다 그 날짜의 거제 실제 기록(SiteWeatherRecord)으로 날씨가 바뀐다.
/// 기록 밖 날짜는 기록의 그 달 비율로 뽑는다 (날짜로 seed → 같은 날짜는 늘 같은 날씨).
/// 비·눈 오는 날(마스터 명세 10장: 비 · 눈을 합친 일강수 1 mm 이상, 달력 기록이 이 기준)은 이송 · 야외 작업 정지 (ShipyardSim.WorkStop), 공장 안은 계속. 강풍 규칙 없음. 숫자(빛 세기·안개 농도)는 눈으로 맞춘 값. 장면에 따로 놓지 않아도 HUD가 붙인다
/// </summary>
public class SiteWeather : MonoBehaviour
{
    public enum Kind { Clear, Overcast, Rain, Fog, Snow }
    public static readonly string[] Names = { "맑음", "흐림", "비", "안개", "눈" };
    public static bool StopsWork(Kind k) => k == Kind.Rain || k == Kind.Snow;

    [Tooltip("시뮬레이션 1일차 날짜 (yyyy-MM-dd). 기본 2024-06-18: 기록상 맑은 날로 시작해 6/22부터 장마 비")]
    [SerializeField] string startDate = "2024-06-18";

    static Kind current = Kind.Clear;   // 다시 시작(장면 다시 읽기)해도 유지
    static bool calendar = true;
    public Kind Current => current;
    public bool Calendar => calendar;

    /// <summary>계획(생산 일정)이 정한 1일차 날짜로 바꿈 (예: 2023-01-01)</summary>
    public void UseStartDate(string date) { if (!string.IsNullOrEmpty(date) && System.DateTime.TryParse(date, out _)) { startDate = date; lastDay = -1; } }

    public System.DateTime StartDate => System.DateTime.TryParse(startDate, out var d) ? d.Date : new System.DateTime(2024, 6, 18);
    /// <summary>시뮬레이션 몇째 날 (0 = 1일차). 시뮬레이션은 08:00에 시작</summary>
    public int DayIndex => sim != null ? Mathf.FloorToInt((sim.SimTime + 8f * 3600f) / 86400f) : 0;
    public System.DateTime Today => StartDate.AddDays(DayIndex);

    Light sun;
    float sunIntensity, sunShadow;
    Color sunColor;
    Camera[] cams;
    CameraClearFlags[] camFlags;
    Color[] camBg;
    UnityEngine.Rendering.AmbientMode ambMode;
    Color ambColor;
    ParticleSystem rain, snow;
    ShipyardSim sim;
    int lastDay = -1;

    struct Look { public float sun, shadow, fog; public Color sunCol, amb, tint, fogCol; }

    static Look Of(Kind k) => k switch
    {
        Kind.Overcast => new Look { sun = 0.35f, shadow = 0.25f, fog = 0.0012f, sunCol = new(0.92f, 0.94f, 0.97f),
                                    amb = new(0.62f, 0.64f, 0.67f), tint = new(0.62f, 0.64f, 0.66f), fogCol = new(0.68f, 0.70f, 0.72f) },
        Kind.Rain => new Look { sun = 0.2f, shadow = 0.1f, fog = 0.0025f, sunCol = new(0.85f, 0.88f, 0.93f),
                                amb = new(0.47f, 0.50f, 0.54f), tint = new(0.48f, 0.5f, 0.53f), fogCol = new(0.5f, 0.53f, 0.56f) },
        Kind.Snow => new Look { sun = 0.45f, shadow = 0.25f, fog = 0.003f, sunCol = new(0.95f, 0.97f, 1f),
                                amb = new(0.74f, 0.76f, 0.8f), tint = new(0.8f, 0.82f, 0.86f), fogCol = new(0.83f, 0.85f, 0.88f) },
        Kind.Fog => new Look { sun = 0.3f, shadow = 0.15f, fog = 0.006f, sunCol = new(0.95f, 0.95f, 0.95f),
                               amb = new(0.72f, 0.73f, 0.74f), tint = new(0.78f, 0.79f, 0.8f), fogCol = new(0.8f, 0.81f, 0.82f) },
        _ => default,
    };

    void Awake()
    {
        sim = GetComponent<ShipyardSim>();
        sun = RenderSettings.sun;
        if (sun == null) foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None)) if (l.type == LightType.Directional) { sun = l; break; }
        if (sun != null) { sunIntensity = sun.intensity; sunShadow = sun.shadowStrength; sunColor = sun.color; }
        cams = FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        camFlags = new CameraClearFlags[cams.Length];
        camBg = new Color[cams.Length];
        for (int i = 0; i < cams.Length; i++) { camFlags[i] = cams[i].clearFlags; camBg[i] = cams[i].backgroundColor; }
        ambMode = RenderSettings.ambientMode;
        ambColor = RenderSettings.ambientLight;
        Apply(current);
    }

    void OnDestroy()
    {
        // 장면 설정을 원래대로: 에디터에서 Play를 끈 뒤 안개·주변광이 남지 않게
        RenderSettings.fog = false;
        RenderSettings.ambientMode = ambMode;
        RenderSettings.ambientLight = ambColor;
    }

    /// <summary>손으로 날씨를 바꿈 (HUD · W 키). 달력이 꺼지고 다음 실행에도 남음 → 실행 기록에 남기도록 알림</summary>
    public void Set(Kind k) { calendar = false; Apply(k); ManualSet?.Invoke(k); }
    public event System.Action<Kind> ManualSet;

    public void SetCalendar()
    {
        calendar = true;
        lastDay = -1;   // 바로 오늘 날씨로
    }

    // ── 달력: 날짜 → 날씨
    static float[][] monthShare;   // [달 1 ~ 12] → 맑음·흐림·비·눈 비율 (기록에서 셈)

    /// <summary>그 날짜의 날씨: 기록이 있으면 기록, 없으면 그 달 비율로 (날짜 seed)</summary>
    public static Kind DayWeather(System.DateTime d)
    {
        int i = (d.Date - SiteWeatherRecord.Start).Days;
        if (i >= 0 && i < SiteWeatherRecord.Codes.Length && SiteWeatherRecord.Codes[i] != '-') return FromCode(SiteWeatherRecord.Codes[i]);
        var share = MonthShare(d.Month);
        double u = new System.Random(d.Year * 1000 + d.DayOfYear).NextDouble(), acc = 0;
        Kind[] order = { Kind.Clear, Kind.Overcast, Kind.Rain, Kind.Snow };
        for (int k = 0; k < order.Length; k++) { acc += share[k]; if (u < acc) return order[k]; }
        return Kind.Clear;
    }

    /// <summary>그 날짜가 실제 기록인지 (아니면 비율로 뽑은 것)</summary>
    public static bool IsRecorded(System.DateTime d)
    {
        int i = (d.Date - SiteWeatherRecord.Start).Days;
        return i >= 0 && i < SiteWeatherRecord.Codes.Length && SiteWeatherRecord.Codes[i] != '-';
    }

    static Kind FromCode(char c) => c switch { 'O' => Kind.Overcast, 'R' => Kind.Rain, 'S' => Kind.Snow, _ => Kind.Clear };

    public static float[] MonthShare(int month)
    {
        if (monthShare == null)
        {
            monthShare = new float[13][];
            var n = new int[13, 4];
            var tot = new int[13];
            for (int i = 0; i < SiteWeatherRecord.Codes.Length; i++)
            {
                char c = SiteWeatherRecord.Codes[i];
                if (c == '-') continue;
                int m = SiteWeatherRecord.Start.AddDays(i).Month;
                n[m, c switch { 'O' => 1, 'R' => 2, 'S' => 3, _ => 0 }]++;
                tot[m]++;
            }
            for (int m = 1; m <= 12; m++)
            {
                monthShare[m] = new float[4];
                for (int k = 0; k < 4; k++) monthShare[m][k] = tot[m] > 0 ? n[m, k] / (float)tot[m] : 0f;
            }
        }
        return monthShare[month];
    }

    /// <summary>
    /// 계절 이름 (거제·남부 평년 기준, 눈으로 정한 경계): 장마 6/19 ~ 7/26, 태풍 8월 ~ 9월, 겨울 12 ~ 2월(눈 가능).
    /// TODO(팀 확정): 해마다 장마 시작·끝이 다르므로 기상청 장마 자료가 있으면 연도별로 바꾼다
    /// </summary>
    public static string Season(System.DateTime d)
    {
        int md = d.Month * 100 + d.Day;
        if (md >= 619 && md <= 726) return "장마";
        if (d.Month == 8 || d.Month == 9) return "태풍철";
        if (d.Month == 12 || d.Month <= 2) return "겨울 (눈 가능)";
        if (d.Month <= 5) return "봄";
        if (d.Month <= 7) return "여름";
        return "가을";
    }

    void Update()
    {
        if (rain != null && rain.isPlaying) FollowCamera(rain);
        if (snow != null && snow.isPlaying) FollowCamera(snow);
        SyncDay();
    }

    /// <summary>
    /// 날짜가 바뀌었으면 그날 날씨로 (실측 달력). 시뮬레이션 걸음마다 ShipyardSim.Tick이 부름 (2026-12-16 Round2:
    /// 프레임마다만 보면 비 정지 시작이 프레임 시간에 따라 한 걸음씩 밀려 같은 시드도 결과가 달라졌음)
    /// </summary>
    public void SyncDay()
    {
        if (!calendar || sim == null || !sim.Ready) return;
        int day = DayIndex;
        if (day == lastDay) return;
        lastDay = day;
        Apply(DayWeather(Today));
    }

    void Apply(Kind k)
    {
        current = k;
        if (k == Kind.Clear)
        {
            if (sun != null) { sun.intensity = sunIntensity; sun.shadowStrength = sunShadow; sun.color = sunColor; }
            for (int i = 0; i < cams.Length; i++) if (cams[i] != null) { cams[i].clearFlags = camFlags[i]; cams[i].backgroundColor = camBg[i]; }
            RenderSettings.fog = false;
            RenderSettings.ambientMode = ambMode;
            RenderSettings.ambientLight = ambColor;
        }
        else
        {
            var l = Of(k);
            if (sun != null) { sun.intensity = sunIntensity * l.sun; sun.shadowStrength = l.shadow; sun.color = l.sunCol; }
            // 하늘: 구름 낀 회색 한 색 (절차 하늘을 흐리게 칠하면 노을처럼 붉어져서 쓰지 않음)
            for (int i = 0; i < cams.Length; i++)
                if (cams[i] != null) { cams[i].clearFlags = CameraClearFlags.SolidColor; cams[i].backgroundColor = l.fogCol; }   // 지평선이 안개와 이어지게
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = l.amb;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = l.fog;
            RenderSettings.fogColor = l.fogCol;
        }
        SetRain(k == Kind.Rain);
        SetSnow(k == Kind.Snow);
    }

    // ── 빗줄기: 카메라 위를 따라다니는 파티클 (길게 늘인 선). 오빗으로 멀리서 볼 때도 보이게 넓게
    void SetRain(bool on)
    {
        if (on && rain == null) rain = MakeRain();
        if (rain == null) return;
        if (on) { FollowCamera(rain); rain.Play(); }
        else rain.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    void SetSnow(bool on)
    {
        if (on && snow == null) snow = MakeSnow();
        if (snow == null) return;
        if (on) { FollowCamera(snow); snow.Play(); }
        else snow.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    static void FollowCamera(ParticleSystem ps)
    {
        var cam = Camera.main;
        if (cam == null) return;
        Vector3 p = cam.transform.position + cam.transform.forward * 40f;
        ps.transform.position = new Vector3(p.x, cam.transform.position.y + 30f, p.z);
    }

    // 눈송이: 천천히 떨어지는 흰 점 (빗줄기와 같은 틀, 속도·크기·모양만 다름)
    ParticleSystem MakeSnow()
    {
        var ps = MakeRain("Snow");
        var main = ps.main;
        main.startLifetime = 14f;
        main.startSpeed = 4.5f;
        main.startSize = 0.3f;
        main.maxParticles = 40000;
        main.startColor = new Color(1f, 1f, 1f, 0.9f);
        var em = ps.emission;
        em.rateOverTime = 2500f;
        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.8f;
        noise.frequency = 0.3f;
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.maxParticleSize = 0.006f;   // 카메라 바로 앞 눈송이가 화면을 가리지 않게 (화면 대비 크기)
        r.sharedMaterial.color = new Color(1f, 1f, 1f, 0.9f);
        if (r.sharedMaterial.HasProperty("_BaseColor")) r.sharedMaterial.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.9f));
        return ps;
    }

    ParticleSystem MakeRain(string name = "Rain")
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // 방출 방향 = 아래
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = true;
        main.startLifetime = 1.6f;
        main.startSpeed = 40f;
        main.startSize = 0.06f;
        main.startColor = new Color(0.8f, 0.85f, 0.9f, 0.45f);
        main.maxParticles = 12000;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.useUnscaledTime = false;
        var em = ps.emission;
        em.rateOverTime = 6000f;
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Box;
        sh.scale = new Vector3(160f, 160f, 1f);
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.06f;
        r.lengthScale = 1f;
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        var mat = new Material(shader != null ? shader : Shader.Find("Sprites/Default")) { hideFlags = HideFlags.DontSave };
        mat.color = new Color(0.8f, 0.85f, 0.9f, 0.45f);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.8f, 0.85f, 0.9f, 0.45f));
        if (mat.HasProperty("_Surface")) { mat.SetFloat("_Surface", 1f); mat.SetOverrideTag("RenderType", "Transparent"); mat.renderQueue = 3000;
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha); mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f); mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); }
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return ps;
    }
}
