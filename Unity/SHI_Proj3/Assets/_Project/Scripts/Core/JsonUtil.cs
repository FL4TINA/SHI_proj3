using UnityEngine;

/// <summary>
/// JsonUtility 보조. JsonUtility는 최상위가 배열인 JSON( [ {...}, {...} ] )을 못 읽는다.
/// items.json, slotting.json, packing.json 이 모두 배열로 시작하므로 여기서 감싸서 읽는다.
/// </summary>
public static class JsonUtil
{
    [System.Serializable]
    class Wrapper<T>
    {
        public T[] items;   // 아래에서 감쌀 때 쓰는 키 "items"와 이름이 같아야 한다
    }

    /// <summary>"[ {...}, {...} ]" 형태의 문자열 → T[]</summary>
    public static T[] FromJsonArray<T>(string json)
    {
        // [ ... ]  →  { "items": [ ... ] }   ( {{ }} 는 보간 문자열에서 중괄호 글자 하나 )
        string wrapped = $"{{\"items\":{json}}}";
        var wrapper = JsonUtility.FromJson<Wrapper<T>>(wrapped);
        return wrapper?.items ?? new T[0];
    }
}
