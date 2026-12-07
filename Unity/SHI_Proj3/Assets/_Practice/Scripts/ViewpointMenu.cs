using UnityEngine;

/// <summary>
/// 화면 왼쪽 위에 시점 버튼을 그린다 (연습용 IMGUI. 정식 UI는 P8에서 uGUI로).
/// 버튼을 누르면 오빗 모드로 바꾸고 해당 시점으로 FlyTo.
///
/// 시점 지정 방법:
///  A) Look At Target만 넣기 (가장 간단) — 그 오브젝트를 비스듬히 위에서 내려다보는 위치를 자동 계산
///     각도는 Auto Pitch/Auto Yaw(전체 공통), 거리는 시점별 Distance (0이면 Auto Distance)
///  B) Camera Marker도 넣기 — 카메라 위치를 직접 지정.
///     Scene 뷰를 원하는 화면으로 맞춘 뒤 마커 선택 → GameObject ▸ Align With View (Ctrl+Shift+F)
///     이때 Look At Target을 비우면 마커 시선이 바닥(y=0)과 만나는 점을 바라본다
///  C) 둘 다 비어 있으면 Camera Position / Look At 숫자 값 사용
/// </summary>
public class ViewpointMenu : MonoBehaviour
{
    [System.Serializable]
    public struct Viewpoint
    {
        public string label;

        [Tooltip("바라볼 오브젝트. 이것만 넣으면 비스듬히 위에서 보는 위치를 자동 계산")]
        public Transform lookAtTarget;
        [Tooltip("자동 계산 시 대상까지 거리 (m). 0이면 Auto Distance")]
        public float distance;
        [Tooltip("(선택) 카메라 위치를 직접 지정할 오브젝트. 넣으면 자동 계산 대신 이 위치 사용")]
        public Transform cameraMarker;

        [Header("Fallback (오브젝트가 비어 있을 때)")]
        public Vector3 cameraPosition;
        public Vector3 lookAt;
    }

    [SerializeField] OrbitCamera orbit;
    [SerializeField] CameraModeSwitcher switcher;
    [SerializeField] float flyDuration = 1.5f;

    [Header("Auto framing (Look At Target만 넣었을 때)")]
    [Tooltip("내려다보는 각도. 0 = 수평, 90 = 바로 위")]
    [SerializeField, Range(5f, 85f)] float autoPitch = 40f;
    [Tooltip("어느 쪽에서 볼지. 180 = 앞쪽(+z)에서 뒷벽(-z) 방향으로, 90 = 왼쪽(-x)에서, -90 = 오른쪽(+x)에서")]
    [SerializeField] float autoYaw = 180f;
    [SerializeField] float autoDistance = 10f;

    [Tooltip("마커가 바닥을 향하지 않을 때(수평 이상) 앞쪽 이 거리의 점을 바라본다")]
    [SerializeField] float fallbackLookDistance = 10f;

    // 기본값: CLAUDE.md "장면 레이아웃" 좌표(m). 작업장 앞쪽(+z)에서 비스듬히 내려다봄
    // 라벨은 영어: WebGL 빌드에는 시스템 폰트가 없어 IMGUI 기본 폰트로 한글이 □로 나온다 (한글 UI는 P8에서 폰트 에셋으로)
    [SerializeField] Viewpoint[] viewpoints =
    {
        new Viewpoint { label = "Overview",     cameraPosition = new Vector3(0f, 38f, 26f),     lookAt = new Vector3(0f, 0f, -6f) },
        new Viewpoint { label = "1 Inbound",    cameraPosition = new Vector3(-21f, 6f, 2f),     lookAt = new Vector3(-21f, 0f, -6f) },
        new Viewpoint { label = "4 Packing",    cameraPosition = new Vector3(12.4f, 6f, 0.6f),  lookAt = new Vector3(12.4f, 0f, -7.4f) },
        new Viewpoint { label = "6 Robot Cell", cameraPosition = new Vector3(22.5f, 7f, 1.5f),  lookAt = new Vector3(22.5f, 0f, -7.5f) },
    };

    void OnGUI()
    {
        UiFont.Apply();   // WebGL에서 한글이 보이도록 (UiFont 참고)
        GUILayout.BeginArea(new Rect(10, 10, 160, 400));

        foreach (var vp in viewpoints)
        {
            if (GUILayout.Button(vp.label, GUILayout.Height(30)))
                Go(vp);
        }

        GUILayout.Space(10);
        string modeLabel = switcher.Current == CameraModeSwitcher.Mode.Orbit ? "First-person (Tab)" : "Orbit (Tab)";
        if (GUILayout.Button(modeLabel, GUILayout.Height(30)))
            switcher.Toggle();

        GUILayout.EndArea();
    }

    void Go(Viewpoint vp)
    {
        if (switcher.Current != CameraModeSwitcher.Mode.Orbit)
            switcher.EnterOrbit();

        Resolve(vp, out Vector3 camPos, out Vector3 look);
        orbit.FlyTo(camPos, look, flyDuration);
    }

    /// <summary>오브젝트 → 숫자 순으로 실제 카메라 위치와 바라볼 점을 정한다. 버튼을 누르는 순간의 위치를 읽으므로 오브젝트를 움직이면 바로 반영된다</summary>
    void Resolve(Viewpoint vp, out Vector3 camPos, out Vector3 look)
    {
        // 바라볼 점
        if (vp.lookAtTarget != null)
            look = vp.lookAtTarget.position;
        else if (vp.cameraMarker != null)
            look = GroundPointAhead(vp.cameraMarker);
        else
            look = vp.lookAt;

        // 카메라 위치
        if (vp.cameraMarker != null)
            camPos = vp.cameraMarker.position;
        else if (vp.lookAtTarget != null)
            camPos = AutoFrame(look, vp.distance > 0f ? vp.distance : autoDistance);
        else
            camPos = vp.cameraPosition;
    }

    /// <summary>
    /// 대상 점을 autoPitch 각도로 내려다보는 카메라 위치.
    /// OrbitCamera.ApplyTransform과 같은 식: target − (방향 × 거리)
    /// </summary>
    Vector3 AutoFrame(Vector3 look, float dist)
    {
        Quaternion rotation = Quaternion.Euler(autoPitch, autoYaw, 0f);
        return look - rotation * Vector3.forward * dist;
    }

    /// <summary>마커의 시선(forward)이 바닥면 y=0과 만나는 점. 아래를 보지 않으면 앞쪽 일정 거리의 점</summary>
    Vector3 GroundPointAhead(Transform marker)
    {
        Vector3 origin = marker.position;
        Vector3 dir = marker.forward;

        // origin.y + dir.y * s = 0  →  s = -origin.y / dir.y  (아래를 볼 때만 dir.y < 0)
        if (dir.y < -0.01f && origin.y > 0f)
            return origin + dir * (-origin.y / dir.y);

        return origin + dir * fallbackLookDistance;
    }

    // Scene 뷰에 시점을 표시: 카메라 위치(구) → 바라보는 점(선)
    void OnDrawGizmos()
    {
        if (viewpoints == null) return;
        Gizmos.color = new Color(1f, 0.77f, 0f);   // 안전 노랑 #FFC400
        foreach (var vp in viewpoints)
        {
            Resolve(vp, out Vector3 camPos, out Vector3 look);
            Gizmos.DrawWireSphere(camPos, 0.4f);
            Gizmos.DrawLine(camPos, look);
            Gizmos.DrawWireCube(look, Vector3.one * 0.3f);
        }
    }
}
