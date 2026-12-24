using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 택배 검사 게임 자동 점검. 규칙: 여러 날 · 여러 시드의 문제와 채점. Play: 택배를 실제로 집어 저울에 올리고, 도장 찍고, 들고 가서 분류함에 넣는다.
/// 켜 둔 에디터에서 돌고, 끝나면 Play만 멈춘다. 사진은 Captures/parcel
/// </summary>
public static class ParcelGameTest
{
    [MenuItem("SHI/Parcel Game/2 Self Test (rules)")]
    public static void Rules()
    {
        string dir = Application.streamingAssetsPath + "/mock/";
        var items = JsonUtil.FromJsonArray<ItemDto>(File.ReadAllText(dir + "items.json")).Where(i => !i.IsOutbound).ToArray();
        var boxes = JsonUtility.FromJson<BoxSizesDto>(File.ReadAllText(dir + "box_sizes.json")).boxes;
        int total = 0, bad = 0, lowBad = 0, dimBad = 0;
        for (int day = 1; day <= 6; day++)
            for (int s = 1; s <= 40; s++)
            {
                var d = ParcelDay.Generate(items, boxes, day, s);
                if (s == 1) Check(ParcelDay.Generate(items, boxes, day, s).Cases.Select(c => c.LabelKg).SequenceEqual(d.Cases.Select(c => c.LabelKg)), "같은 시드 = 같은 문제");
                foreach (var r in d.Rules) Check(d.Cases.Any(c => d.Broken(c).Contains(r)), $"{day}일째에 {r} 위반 있음");
                Check(d.Cases.Any(c => d.Broken(c).Count == 0), "승인할 택배 있음");
                foreach (var c in d.Cases)
                {
                    total++;
                    bool no = d.Broken(c).Count > 0;
                    if (no) bad++;
                    if (d.Broken(c).Contains(ParcelRule.Dims)) { dimBad++; if (c.Confidence < ItemDto.LowConfidenceThreshold) lowBad++; }
                    ParcelDay.Outcome J(Stamp st, ShipMode? b, bool rej) => d.Judge(c, st, b, rej).outcome;
                    var wrongShip = (ShipMode)(((int)c.Ship + 1) % 3);
                    Check(J(no ? Stamp.Rejected : Stamp.Approved, no ? null : c.Ship, no) == ParcelDay.Outcome.Correct, "정답 처리");
                    Check(J(no ? Stamp.Approved : Stamp.Rejected, no ? c.Ship : null, !no) != ParcelDay.Outcome.Correct, "반대로 하면 틀림");
                    Check(J(Stamp.Approved, wrongShip, false) != ParcelDay.Outcome.Correct, "다른 운송 방식");
                    Check(J(Stamp.None, c.Ship, false) == ParcelDay.Outcome.Left && J(Stamp.Approved, null, false) == ParcelDay.Outcome.Left, "안 끝낸 택배");
                }
            }
        Debug.Log($"[ParcelTest] 규칙 통과: 6일 × 40판, 택배 {total}개 중 거부 {bad / (float)total:P0}, 치수 오류 {dimBad}개 중 확신도 낮음 {lowBad}개");
    }

    static void Check(bool ok, string what) { if (!ok) throw new Exception("[ParcelTest] 실패: " + what); }

    // ───────────── Play ─────────────

    static IEnumerator run;
    static double next, limit;
    static string last;

    [MenuItem("SHI/Parcel Game/3 Self Test (play)")]
    public static void Play()
    {
        if (EditorApplication.isPlaying || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EditorSceneManager.OpenScene(ParcelGameSetup.ScenePath);
        run = Steps(); next = 0; limit = EditorApplication.timeSinceStartup + 100; last = "시작";
        EditorApplication.update -= Tick; EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();   // 이 프로젝트는 Play에서 도메인을 다시 읽지 않으므로 이어진다
    }

    static void Tick()
    {
        try
        {
            double now = EditorApplication.timeSinceStartup;
            if (now > limit) throw new Exception($"[ParcelTest] 시간 초과 ({last})");
            if (!EditorApplication.isPlaying || now < next) return;
            if (!run.MoveNext()) { End(); return; }
            next = now + (run.Current is double s ? s / Time.timeScale : 0.0);
        }
        catch (Exception e) { Debug.LogException(e); End(); }
    }

    static void End() { EditorApplication.update -= Tick; Time.timeScale = 1f; if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode(); }

    static ParcelGame g;

    static IEnumerator Steps()
    {
        while ((g = UnityEngine.Object.FindAnyObjectByType<ParcelGame>()) == null || g.Now == ParcelGame.Phase.Loading) { if (g != null && g.Error != null) throw new Exception(g.Error); yield return null; }
        g.Restart(7);
        yield return 0.5;
        Shot("0title"); yield return 0.5;
        g.Begin(); Cursor.lockState = CursorLockMode.None; Time.timeScale = 2f; yield return 1.5;
        foreach (var p in g.Parcels) Check(p.transform.position.y is > 0f and < 0.5f && p.Body.linearVelocity.magnitude < 0.2f, $"{p.name} 바닥에 놓임 (높이 {p.transform.position.y:0.00})");
        Shot("1work"); yield return 0.5;

        int n = 0;
        foreach (var p in g.Parcels.ToArray())
        {
            last = p.name;
            Vector3 at = p.transform.position;
            Stand(at + new Vector3(0f, 0f, -1.1f), at); yield return 0.1;
            // 화면 가운데 광선이 실제로 이 택배에 닿는지
            Check(Physics.Raycast(g.Cam.transform.position, g.Cam.transform.forward, out var hit, 2.6f, Physics.DefaultRaycastLayers) && hit.collider.GetComponentInParent<GameParcel>() == p, $"{p.name} 조준 (닿은 것 {(hit.collider != null ? hit.collider.name : "없음")}, 눈 {g.Cam.transform.position}, 방향 {g.Cam.transform.forward}, 택배 {at})");
            g.Grab(p); yield return 0.6;
            Check(g.Held == p && Vector3.Distance(p.transform.position, g.Cam.transform.position) < 1.7f, $"{p.name} 손에 들림");
            if (n == 0)
            {
                g.Turn(Vector3.right, 90f); yield return 0.6;
                Shot("2held"); yield return 0.5;
            }
            // 저울에 올리기: 받침 앞에 서서 위에서 놓는다
            for (var c = Carry(g.ScaleTop + Vector3.up * (p.Box.bounds.extents.y + 0.06f), 1.1f); c.MoveNext();) yield return c.Current;
            g.Release(); yield return 1.0;
            Check(g.OnScale == p && p.Weighed == p.Case.TrueKg, $"{p.name} 저울 (위치 {p.transform.position})");
            // 줄자로 세 변 (윗면 두 모서리 + 옆면 모서리)
            var top = p.Box.bounds;
            foreach (var (pt, nm) in Faces(p)) g.Measure(p, pt, nm);
            Check(p.Measured.All(m => m), $"{p.name} 세 변을 다 잼");
            var tape = Enumerable.Range(0, 3).Select(a => ParcelGame.TapeCm(p, a)).OrderByDescending(v => v).ToArray();
            Check(tape.Zip(p.Case.TrueDims, (a, b) => Mathf.Abs(a - b)).All(e => e <= 0.26f), $"{p.name} 줄자 값 = 실제 치수");
            bool no = g.Today.Broken(p.Case).Count > 0;
            if (n == 0) { Stand(g.ScaleTop + new Vector3(0f, 0f, -1.1f), p.transform.position); yield return 0.2; Shot("3scale"); yield return 0.5; }
            g.Grab(p); yield return 0.5;
            g.Press(no ? Stamp.Rejected : Stamp.Approved, p, Vector3.up);
            // 분류함 앞에 서서 안쪽 위에서 놓는다. 여러 개가 들어가므로 좌우로 나눠서
            var bin = g.Bins.First(b => no ? b.reject : !b.reject && b.ship == p.Case.Ship);
            int inside = g.Parcels.Count(q => g.BinOf(q) == bin);
            float high = g.Parcels.Where(q => g.BinOf(q) == bin).Select(q => q.Box.bounds.max.y).DefaultIfEmpty(0.2f).Max();
            Vector3 bc = bin.transform.TransformPoint(bin.innerCenter);
            for (var c = Carry(new Vector3(bc.x + (inside % 2 == 0 ? -0.2f : 0.2f), Mathf.Max(high + p.Box.bounds.extents.y + 0.05f, bin.reject ? 0.95f : 0.45f), bc.z), 1.05f); c.MoveNext();) yield return c.Current;
            g.Release(); yield return 1.0;
            Check(g.BinOf(p) == bin, $"{p.name} {bin.Title}에 들어감 (위치 {p.transform.position})");
            n++;
        }
        last = "정산";
        Stand(new Vector3(5.2f, 0f, 3.2f), new Vector3(5.2f, 0.8f, 6.6f)); yield return 0.3;
        Shot("4bins"); yield return 0.5;
        g.AskDepart(); yield return 0.3;
        Check(g.Now == ParcelGame.Phase.Result, "모두 분류하면 바로 출발");
        foreach (var r in g.Report) Check(r.outcome == ParcelDay.Outcome.Correct, $"{r.parcel.name} {r.why}");
        Shot("5result"); yield return 0.5;
        // 다음 날: 기준이 늘고, 아무것도 안 하면 모두 "못 끝냄"
        g.Load(2); yield return 0.3;
        Check(g.Today.Rules.Count == 4 && g.Parcels.Count == 10, "2일째");
        Shot("6day2"); yield return 0.5;
        g.Begin(); yield return 0.3; g.AskDepart(); yield return 0.1;
        Check(g.Now == ParcelGame.Phase.Work, "남은 택배가 있으면 한 번 더 물어봄");
        g.AskDepart(); yield return 0.3;
        Check(g.Report.All(r => r.outcome == ParcelDay.Outcome.Left), "안 한 택배");
        Shot("7left"); yield return 0.5;
        Debug.Log($"[ParcelTest] Play 통과: 택배 {n}개를 집어서 저울 · 줄자 · 도장 · 분류까지 모두 정답");
    }

    /// <summary>든 택배의 중심이 goal에 오도록 goal 앞(-z)에 서서 바라본다</summary>
    static IEnumerator Carry(Vector3 goal, float back)
    {
        // 걷는 속도로, 택배를 가슴 높이에 들고: 뒤로 물러남 → 옆으로 → 정면으로 다가섬
        const float Aisle = 3.9f;
        Vector3 to = new(goal.x, 0f, goal.z - back);
        foreach (var stop in new[] { new Vector3(g.Player.transform.position.x, 0f, Aisle), new Vector3(goal.x, 0f, Aisle), to })
        {
            Vector3 from = g.Player.transform.position; from.y = 0f;
            float t0 = Time.time, time = Mathf.Max(0.05f, Vector3.Distance(from, stop) / 3.8f);
            for (float t = 0f; t < 1f;)
            {
                t = Mathf.Min(1f, (Time.time - t0) / time);
                Vector3 at = Vector3.Lerp(from, stop, t);
                Stand(at, at + new Vector3(0f, 1.35f, 1f));
                yield return null;
            }
        }
        // 그 자리에 선 채 목표를 바라보고 휠로 밀어 넣는다
        Stand(to, goal);
        g.Push(Vector3.Distance(g.Cam.transform.position, goal));
        yield return 1.0;
    }

    static void Stand(Vector3 at, Vector3 look)
    {
        Cursor.lockState = CursorLockMode.None;   // 실제 마우스가 시선을 돌리지 않게
        at.y = 0f;
        g.MovePlayer(at, new Vector3(look.x, 0f, look.z));
        g.Cam.transform.parent.localRotation = Quaternion.identity;
        Vector3 d = look - g.Cam.transform.position;
        g.Cam.transform.parent.localRotation = Quaternion.Euler(-Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, 0f, 0f);
    }

    static (Vector3 point, Vector3 normal)[] Faces(GameParcel p)
    {
        Vector3 h = p.Size / 2f; var t = p.transform;
        return new[]
        {
            (t.TransformPoint(new Vector3(h.x * 0.9f, h.y, 0f)), t.up),        // z 방향 모서리
            (t.TransformPoint(new Vector3(0f, h.y, h.z * 0.95f)), t.up),       // x 방향 모서리
            (t.TransformPoint(new Vector3(h.x * 0.98f, 0f, -h.z)), -t.forward), // 세로 모서리
        };
    }

    static void Shot(string name)
    {
        string dir = Path.GetFullPath(Application.dataPath + "/../Captures/parcel");
        Directory.CreateDirectory(dir);
        ScreenCapture.CaptureScreenshot($"{dir}/{name}.png");
    }
}
