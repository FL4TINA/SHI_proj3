using UnityEngine;

/// <summary>장면에 놓인 택배 하나. 뿌리는 배율 1 (강체 · 충돌), 겉모습만 크기에 맞춰 늘인다</summary>
public class GameParcel : MonoBehaviour
{
    public ParcelCase Case { get; private set; }
    public Stamp Stamp { get; private set; }
    public Rigidbody Body { get; private set; }
    public BoxCollider Box { get; private set; }
    public Vector3 Size { get; private set; }            // m, 자기 축 기준
    public float? Weighed { get; set; }                  // 저울에 올려 본 값
    public readonly bool[] Measured = new bool[3];       // 줄자로 잰 축
    Transform mark;

    public static GameParcel Create(ParcelCase c, GameObject prefab, Transform parent, Vector3 at, float yaw)
    {
        var root = new GameObject(c.Id);
        root.transform.SetParent(parent, false);
        root.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f));
        var p = root.AddComponent<GameParcel>();
        p.Case = c;
        p.Size = Units.CmToM(BoxGeometry.SizeCm(c.TrueDims, 0));
        var visual = LoadingPlayer.FitToUnitBox(Instantiate(prefab));
        foreach (var col in visual.GetComponentsInChildren<Collider>()) { col.enabled = false; Destroy(col); }
        var scale = new GameObject("Visual").transform;
        scale.SetParent(root.transform, false);
        visual.SetParent(scale, false);
        scale.localScale = p.Size;
        p.Box = root.AddComponent<BoxCollider>();
        p.Box.size = p.Size;
        p.Body = root.AddComponent<Rigidbody>();
        p.Body.mass = Mathf.Max(1f, c.TrueKg);
        p.Body.maxAngularVelocity = 20f;
        p.Body.interpolation = RigidbodyInterpolation.Interpolate;
        p.Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        return p;
    }

    /// <summary>worldNormal 쪽 면에 도장. 다시 찍으면 바뀐다</summary>
    public void SetStamp(Stamp s, Vector3 worldNormal, Material m)
    {
        Stamp = s;
        if (mark != null) Destroy(mark.gameObject);
        Vector3 n = transform.InverseTransformDirection(worldNormal);
        int a = MainAxis(n);
        float side = Mathf.Sign(n[a]);
        Vector3 size = Vector3.one * Mathf.Min(0.12f, 0.6f * Mathf.Min(Size[(a + 1) % 3], Size[(a + 2) % 3]));
        size[a] = 0.004f;
        mark = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
        var col = mark.GetComponent<Collider>(); col.enabled = false; Destroy(col);
        mark.SetParent(transform, false);
        Vector3 at = Vector3.zero; at[a] = side * Size[a] / 2f;
        mark.localPosition = at; mark.localScale = size;
        mark.GetComponent<Renderer>().sharedMaterial = m;
    }

    /// <summary>면 위의 점에서 가장 가까운 모서리: 양 끝(월드)과 그 모서리가 놓인 축</summary>
    public (Vector3 a, Vector3 b, int axis) NearestEdge(Vector3 worldPoint, Vector3 worldNormal)
    {
        Vector3 p = transform.InverseTransformPoint(worldPoint), n = transform.InverseTransformDirection(worldNormal), h = Size / 2f;
        int f = MainAxis(n), u = (f + 1) % 3, v = (f + 2) % 3;
        if (h[v] - Mathf.Abs(p[v]) < h[u] - Mathf.Abs(p[u])) (u, v) = (v, u);   // u = 모서리에 더 가까운 축, 모서리는 v를 따라 뻗음
        Vector3 e = Vector3.zero;
        e[f] = Mathf.Sign(n[f]) * h[f];
        e[u] = (p[u] < 0f ? -1f : 1f) * h[u];
        Vector3 a = e, b = e;
        a[v] = -h[v]; b[v] = h[v];
        return (transform.TransformPoint(a), transform.TransformPoint(b), v);
    }

    public static int MainAxis(Vector3 v)
    {
        v = new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        return v.x >= v.y && v.x >= v.z ? 0 : v.y >= v.z ? 1 : 2;
    }
}
