using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 꺾은 컨베이어 위로 물건 옮기기 (순수 C#, MonoBehaviour가 매 프레임 Step을 부른다).
/// 물건마다 경로 위 거리 s(앞 끝 기준이 아니라 물건 중심)를 갖고 일정 속도로 나아간다.
/// 맨 앞 물건은 StopAt에서 서고, 뒤 물건은 앞 물건과 Gap만큼 띄워 줄을 선다 (벨트는 계속 돌고 물건만 미끄러지는 셈).
/// 방향: 물건의 로컬 z가 진행 방향. 코너에서는 꺾이는 점을 지날 때 방향이 바로 바뀐다.
/// </summary>
public class ConveyorLine
{
    class Entry
    {
        public Transform T;
        public float S;        // 경로 위 중심 거리 m
        public float Half;     // 진행 방향 반 길이 m
        public float Height;   // 물건 높이 m (벨트 위에 올리기)
        public object Tag;
    }

    readonly Vector3[] pts;
    readonly float[] cum;   // 각 점까지 누적 거리
    readonly List<Entry> items = new();

    public float Length { get; }
    public float Speed { get; set; }
    public float Gap { get; set; }
    /// <summary>맨 앞 물건 앞 끝이 설 자리 (경로 위 거리 m)</summary>
    public float StopAt { get; set; }
    public float BeltY { get; set; } = CenterLayout.BeltTopY;
    public int Count => items.Count;

    public ConveyorLine(Vector3[] points, float speed, float gap)
    {
        pts = points;
        cum = new float[points.Length];
        for (int i = 1; i < points.Length; i++) cum[i] = cum[i - 1] + Vector3.Distance(Flat(points[i - 1]), Flat(points[i]));
        Length = cum[points.Length - 1];
        Speed = speed;
        Gap = gap;
        StopAt = Length;
    }

    /// <summary>경로 위 거리 s의 점과 그곳 진행 방향 (바닥 높이 0)</summary>
    public (Vector3 pos, Vector3 dir) Evaluate(float s)
    {
        s = Mathf.Clamp(s, 0f, Length);
        for (int i = 1; i < pts.Length; i++)
        {
            if (s > cum[i] && i < pts.Length - 1) continue;
            Vector3 a = Flat(pts[i - 1]), b = Flat(pts[i]);
            float seg = cum[i] - cum[i - 1];
            Vector3 dir = seg > 1e-5f ? (b - a) / seg : Vector3.forward;
            return (a + dir * (s - cum[i - 1]), dir);
        }
        return (Flat(pts[0]), Vector3.forward);
    }

    /// <summary>월드 점에서 가장 가까운 경로 위 거리 (검수 아치 위치 같은 것)</summary>
    public float Project(Vector3 p)
    {
        p = Flat(p);
        float best = 0f, bestSq = float.MaxValue;
        for (int i = 1; i < pts.Length; i++)
        {
            Vector3 a = Flat(pts[i - 1]), b = Flat(pts[i]);
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            float sq = (a + ab * t - p).sqrMagnitude;
            if (sq < bestSq) { bestSq = sq; best = cum[i - 1] + t * (cum[i] - cum[i - 1]); }
        }
        return best;
    }

    /// <summary>시작 끝에 halfLength만큼 자리가 비었나</summary>
    public bool CanAdd(float halfLength)
    {
        if (items.Count == 0) return true;
        Entry last = items[items.Count - 1];
        return last.S - last.Half - Gap >= 2f * halfLength;
    }

    /// <summary>시작 끝에 올린다. size = (폭, 높이, 진행 방향 길이) m</summary>
    public void Add(Transform t, Vector3 size, object tag = null)
    {
        var e = new Entry { T = t, S = size.z / 2f, Half = size.z / 2f, Height = size.y, Tag = tag };
        items.Add(e);
        Place(e);
    }

    /// <summary>
    /// 경로 중간 s(물건 중심)에 옆에서 끼울 수 있나 (냉동 컨베이어 합류). 그 자리 뒤(s가 작은 쪽)에 물건이 없어야 줄 순서가 지켜지고,
    /// 앞 물건과는 Gap 이상 떨어져야 한다
    /// </summary>
    public bool CanInsert(float s, float halfLength)
    {
        foreach (var e in items)
        {
            if (e.S <= s || e.S - e.Half < s + halfLength + Gap) return false;   // 뒤에 있거나 앞 물건이 너무 가까움
        }
        return true;
    }

    /// <summary>경로 중간 s에 끼운다 (CanInsert가 참일 때만: 맨 뒤 물건이 된다)</summary>
    public void Insert(Transform t, Vector3 size, float s, object tag = null)
    {
        var e = new Entry { T = t, S = s, Half = size.z / 2f, Height = size.y, Tag = tag };
        items.Add(e);
        Place(e);
    }

    /// <summary>경로 위 s의 물건 중심 월드 위치 (높이 height 물건)</summary>
    public Vector3 PositionAt(float s, float height) => Evaluate(s).pos + Vector3.up * (BeltY + height / 2f);

    /// <summary>onMove(물건, 이전 s, 새 s): 검수 아치를 지났는지 볼 때</summary>
    public void Step(float dt, Action<Transform, float, float> onMove = null)
    {
        for (int i = 0; i < items.Count; i++)
        {
            Entry e = items[i];
            float limit = i == 0 ? StopAt - e.Half : items[i - 1].S - items[i - 1].Half - Gap - e.Half;
            float s = Mathf.Max(e.S, Mathf.Min(e.S + Speed * dt, limit));
            if (s != e.S)
            {
                float old = e.S;
                e.S = s;
                onMove?.Invoke(e.T, old, s);
            }
            Place(e);
        }
    }

    /// <summary>맨 앞 물건이 StopAt에 닿아 서 있나</summary>
    public bool FrontArrived => items.Count > 0 && items[0].S >= StopAt - items[0].Half - 1e-3f;

    public object FrontTag => items.Count > 0 ? items[0].Tag : null;

    /// <summary>맨 앞 물건을 벨트에서 뺀다 (토트로 옮길 때)</summary>
    public Transform TakeFront()
    {
        if (items.Count == 0) return null;
        Transform t = items[0].T;
        items.RemoveAt(0);
        return t;
    }

    /// <summary>줄 중간의 물건 하나를 뺀다 (분기 컨베이어로 옮겨 탈 때). 뒤 물건들은 다음 Step부터 앞으로 당겨진다</summary>
    public bool Remove(Transform t) => items.RemoveAll(e => e.T == t) > 0;

    /// <summary>파괴된 물건 정리</summary>
    public void Prune() => items.RemoveAll(e => e.T == null);

    void Place(Entry e)
    {
        if (e.T == null) return;
        var (pos, dir) = Evaluate(e.S);
        e.T.SetPositionAndRotation(pos + Vector3.up * (BeltY + e.Height / 2f), Quaternion.LookRotation(dir));
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}
