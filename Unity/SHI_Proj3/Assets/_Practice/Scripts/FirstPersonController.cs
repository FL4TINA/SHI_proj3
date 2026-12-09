using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// 1인칭 이동: WASD + Shift 달리기, Space 점프, 마우스 시선, 클릭 시 커서 잠금 / Esc 해제.
/// 좌우 회전(yaw)은 이 오브젝트(몸체), 위아래 회전(pitch)은 cameraPivot만 돌린다.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class FirstPersonController : MonoBehaviour
{
    [Header("References")]
    [SerializeField] Transform cameraPivot;               // 눈높이 1.65 m 위치의 자식

    [Header("Movement (m/s)")]
    [SerializeField] float walkSpeed = 3.8f;
    [SerializeField] float runSpeed = 7.5f;
    [SerializeField] float gravity = -9.81f;
    [SerializeField] float jumpHeight = 1.0f;              // m (난간 1 m를 넘을 수 있는 정도)

    [Header("Look")]
    [SerializeField] float mouseSensitivity = 0.1f;        // 도 / 픽셀
    [SerializeField] float maxPitch = 80f;

    CharacterController controller;
    float pitch;              // 현재 위아래 각도 (누적)
    float verticalVelocity;   // 중력에 의한 y 속도

    void Awake()
    {
        controller = GetComponent<CharacterController>();
    }

    void Update()
    {
        // 키보드나 마우스가 없는 환경(일부 모바일 등)에서 null 에러 방지
        if (Keyboard.current == null || Mouse.current == null) return;

        HandleCursorLock();
        HandleLook();
        HandleMove();
    }

    void HandleCursorLock()
    {
        // UI(대시보드 버튼) 위 클릭은 시선 잠금으로 치지 않는다. EventSystem이 없는 씬에서는 항상 false
        bool overUi = UnityEngine.EventSystems.EventSystem.current != null
                      && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject();
        if (Mouse.current.leftButton.wasPressedThisFrame && !overUi)
        {
            Cursor.lockState = CursorLockMode.Locked;   // WebGL은 사용자 클릭 이후에만 잠김
            Cursor.visible = false;
        }

        // Esc 또는 마우스 휠 버튼: 커서를 보이게 (UI를 누를 수 있게). 다시 잠그려면 화면을 클릭
        if (Keyboard.current.escapeKey.wasPressedThisFrame || Mouse.current.middleButton.wasPressedThisFrame)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    void HandleLook()
    {
        // 잠겨 있지 않으면 시선을 돌리지 않는다 (UI 클릭 등과 충돌 방지)
        if (Cursor.lockState != CursorLockMode.Locked) return;

        // delta는 이미 "이번 프레임에 움직인 픽셀 수"라서 Time.deltaTime을 곱하지 않는다
        Vector2 delta = Mouse.current.delta.ReadValue() * mouseSensitivity;

        // 좌우: 몸체를 Y축으로
        transform.Rotate(0f, delta.x, 0f);

        // 위아래: 마우스를 올리면 delta.y가 +, X축 회전은 +가 아래 → 빼준다
        pitch = Mathf.Clamp(pitch - delta.y, -maxPitch, maxPitch);
        cameraPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
    }

    void HandleMove()
    {
        var kb = Keyboard.current;

        Vector2 input = Vector2.zero;
        if (kb.wKey.isPressed) input.y += 1f;
        if (kb.sKey.isPressed) input.y -= 1f;
        if (kb.dKey.isPressed) input.x += 1f;
        if (kb.aKey.isPressed) input.x -= 1f;

        // 몸체 기준 방향. 대각선이 √2배 빨라지지 않게 길이 1로 제한
        Vector3 move = transform.right * input.x + transform.forward * input.y;
        move = Vector3.ClampMagnitude(move, 1f);

        float speed = kb.leftShiftKey.isPressed ? runSpeed : walkSpeed;

        // 중력: 바닥에 있으면 살짝 눌러 붙이고(-2), 공중이면 가속
        if (controller.isGrounded && verticalVelocity < 0f)
            verticalVelocity = -2f;
        else
            verticalVelocity += gravity * Time.deltaTime;

        // 점프: 바닥에 있을 때만. 높이 h까지 오르는 처음 속도 v = √(2·g·h) (g는 양수로)
        if (controller.isGrounded && kb.spaceKey.wasPressedThisFrame)
            verticalVelocity = Mathf.Sqrt(2f * -gravity * jumpHeight);

        Vector3 velocity = move * speed + Vector3.up * verticalVelocity;
        controller.Move(velocity * Time.deltaTime);   // 벽 충돌은 CharacterController가 처리
    }
}
