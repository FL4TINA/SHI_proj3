using UnityEngine;

/// <summary>분류함: 운송 방식별 롤테이너 또는 거부함. 안쪽 공간에 택배 중심이 들어 있으면 담긴 것</summary>
public class SortBin : MonoBehaviour
{
    public bool reject;
    public ShipMode ship;
    public Vector3 innerCenter, innerSize;               // 자기 좌표 m

    public string Title => reject ? "거부함" : ParcelCase.ShipName(ship);
    public ShipMode? Mode => reject ? null : ship;

    public bool Contains(Vector3 world)
    {
        Vector3 p = transform.InverseTransformPoint(world) - innerCenter;
        return Mathf.Abs(p.x) <= innerSize.x / 2f && Mathf.Abs(p.y) <= innerSize.y / 2f && Mathf.Abs(p.z) <= innerSize.z / 2f;
    }
}
