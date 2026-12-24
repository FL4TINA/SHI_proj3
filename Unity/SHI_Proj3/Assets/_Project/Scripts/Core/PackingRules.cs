using System.Collections.Generic;

/// <summary>포장 규칙 (cm, 순수 계산): 물품 1 ~ 2개가 상자에 들어가는가. 물품은 90° 단위로만 돌린다</summary>
public static class PackingRules
{
    static readonly int[][] Orders = { new[] { 0, 1, 2 }, new[] { 0, 2, 1 }, new[] { 1, 0, 2 }, new[] { 1, 2, 0 }, new[] { 2, 0, 1 }, new[] { 2, 1, 0 } };

    public static bool Fits(float[] item, float[] box)
    {
        foreach (var o in Orders)
            if (item[o[0]] <= box[0] && item[o[1]] <= box[1] && item[o[2]] <= box[2]) return true;
        return false;
    }

    /// <summary>
    /// 두 물품: 직육면체 둘이 겹치지 않으려면 x · y · z 중 한 축에서는 나란히 있어야 한다.
    /// → 돌린 방향 6 × 6가지마다 "한 축은 길이 합, 나머지 두 축은 큰 쪽"이 상자 안에 드는지 본다 (빠짐없는 판정)
    /// </summary>
    public static bool Fits(float[] a, float[] b, float[] box)
    {
        foreach (var p in Orders)
            foreach (var q in Orders)
                for (int axis = 0; axis < 3; axis++)
                {
                    bool ok = true;
                    for (int k = 0; k < 3 && ok; k++)
                    {
                        float x = a[p[k]], y = b[q[k]];
                        ok = (k == axis ? x + y : x > y ? x : y) <= box[k];
                    }
                    if (ok) return true;
                }
        return false;
    }

    public static bool Fits(IReadOnlyList<float[]> items, float[] box) =>
        items.Count == 1 ? Fits(items[0], box) : items.Count == 2 && Fits(items[0], items[1], box);
}
