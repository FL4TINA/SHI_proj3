using UnityEngine;

/// <summary>
/// AGV가 들어 올릴 수 있는 선반 표시 + 선반마다 다른 치수.
/// pivot은 선반 바닥 중심(바닥 y = 0)이어야 한다.
/// </summary>
public class CarriableShelf : MonoBehaviour
{
    [Tooltip("pivot(바닥)에서 AGV 리프트가 닿는 선반 아랫면까지 높이 (m)")]
    [SerializeField] float undersideY = 0.33f;

    [Tooltip("바닥 면적 x, z (m). Gizmo 표시용")]
    [SerializeField] Vector2 footprint = new(0.9f, 0.9f);

    public float UndersideY => undersideY;

    /// <summary>코드로 만든 선반에 치수를 넣는다 (StorageController가 RackSpec에서)</summary>
    public void Init(float undersideYm, Vector2 footprintM) { undersideY = undersideYm; footprint = footprintM; }

    // 선택했을 때 리프트 접촉면을 하늘색 판으로 표시
    void OnDrawGizmosSelected()
    {
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireCube(new Vector3(0f, undersideY, 0f), new Vector3(footprint.x, 0.001f, footprint.y));
    }
}
