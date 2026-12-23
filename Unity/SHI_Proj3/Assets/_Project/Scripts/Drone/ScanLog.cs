using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>점검 대상이 스스로 이름·설명을 알려 줄 때 (예: 조선소 블록 SiteBlockInfo = 블록 번호·칸·크기 코드)</summary>
public interface IInspectable
{
    string InspectName { get; }
    string InspectDetail { get; }
}

/// <summary>
/// 라이다 스캔 기록 (순수 C#). 대상마다 마지막으로 맞은 거리·위치·시각과 맞은 횟수를 모은다.
/// 화면에는 최근에 맞은 순서로 몇 개만 보여 준다 (YardLidarScanner → DroneHud)
/// </summary>
public class ScanLog
{
    public struct Entry
    {
        public string Name, Detail;
        public float Distance;
        public Vector3 Point;
        public float FirstSeen, LastSeen;
        public int Hits;
    }

    readonly Dictionary<string, Entry> map = new();
    public int UniqueCount => map.Count;
    public int TotalHits { get; private set; }

    public void Record(string name, string detail, float distance, Vector3 point, float time)
    {
        TotalHits++;
        if (map.TryGetValue(name, out var e))
        {
            e.Distance = distance; e.Point = point; e.LastSeen = time; e.Hits++; e.Detail = detail;
        }
        else e = new Entry { Name = name, Detail = detail, Distance = distance, Point = point, FirstSeen = time, LastSeen = time, Hits = 1 };
        map[name] = e;
    }

    public List<Entry> Recent(int count) => map.Values.OrderByDescending(e => e.LastSeen).Take(count).ToList();

    public bool Contains(string name) => map.ContainsKey(name);

    public void Clear() { map.Clear(); TotalHits = 0; }
}
