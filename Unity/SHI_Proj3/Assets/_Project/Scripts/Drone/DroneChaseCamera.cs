using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 메인 카메라가 드론을 3인칭으로 따라간다: 기수 뒤 distance, 위 height. 마우스 왼쪽 드래그로 드론 둘레를 돌려 볼 수 있고
/// (손을 떼면 천천히 뒤로 돌아옴), 오른쪽 드래그·휠은 짐벌이 쓴다. 다른 움직임이 끝난 뒤 따라가도록 LateUpdate
/// </summary>
public class DroneChaseCamera : MonoBehaviour
{
    [SerializeField] Transform target;
    [SerializeField] float distance = 7f, height = 2.6f, lookHeight = 0.4f;
    [SerializeField] float followSharpness = 6f;
    [SerializeField] float dragSensitivity = 0.25f;
    [SerializeField] float recenterSpeed = 30f;   // 도/초

    float yawOffset, pitchOffset;

    public Transform Target { get => target; set => target = value; }

    public void SnapToTarget()
    {
        if (target == null) return;
        transform.position = Desired();
        transform.LookAt(target.position + Vector3.up * lookHeight);
    }

    Vector3 Desired()
    {
        var rot = Quaternion.Euler(pitchOffset, target.eulerAngles.y + yawOffset, 0f);
        return target.position + Vector3.up * height + rot * Vector3.back * distance;
    }

    void LateUpdate()
    {
        if (target == null) return;
        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.isPressed)
        {
            var d = mouse.delta.ReadValue() * dragSensitivity;
            yawOffset += d.x;
            pitchOffset = Mathf.Clamp(pitchOffset - d.y, -15f, 60f);
        }
        else
        {
            yawOffset = Mathf.MoveTowardsAngle(yawOffset, 0f, recenterSpeed * Time.deltaTime);
            pitchOffset = Mathf.MoveTowards(pitchOffset, 0f, recenterSpeed * Time.deltaTime);
        }
        float k = 1f - Mathf.Exp(-followSharpness * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, Desired(), k);
        var look = Quaternion.LookRotation(target.position + Vector3.up * lookHeight - transform.position);
        transform.rotation = Quaternion.Slerp(transform.rotation, look, k * 1.5f);
    }
}
