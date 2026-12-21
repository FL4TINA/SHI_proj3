// 드론뷰(직교 카메라) 이미지를 PNG로 찍는다.
// 카메라는 적치장 위에서 수직으로 아래를 보게 둘 것: Rotation (90, 0, 0), Projection = Orthographic.
// 이렇게 두면 이미지 위쪽 = 월드 +Z, 오른쪽 = 월드 +X (서버의 좌표 변환이 이 가정을 씀).
using UnityEngine;

namespace Tetris.Api
{
    [RequireComponent(typeof(Camera))]
    public class DroneCapture : MonoBehaviour
    {
        [Tooltip("모델 입력 해상도. 학습 데이터와 같은 크기로 맞추는 것이 좋음")]
        public int width = 1024;
        public int height = 768;

        Camera cam;

        public struct View
        {
            public float widthM, heightM, centerX, centerZ;
        }

        void Awake()
        {
            cam = GetComponent<Camera>();
            if (!cam.orthographic) Debug.LogWarning("[DroneCapture] 카메라가 Orthographic 이 아닙니다");
        }

        /// <summary>이 이미지가 덮는 실제 범위(m)와 중심 좌표</summary>
        public View CurrentView()
        {
            float h = cam.orthographicSize * 2f;
            float w = h * width / height;
            var p = cam.transform.position;
            return new View { widthM = w, heightM = h, centerX = p.x, centerZ = p.z };
        }

        public byte[] CapturePng()
        {
            var rt = RenderTexture.GetTemporary(width, height, 24);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;
            float prevAspect = cam.aspect;

            cam.targetTexture = rt;
            cam.aspect = (float)width / height;
            cam.Render();

            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();

            cam.targetTexture = prevTarget;
            cam.aspect = prevAspect;
            RenderTexture.active = prevActive;
            RenderTexture.ReleaseTemporary(rt);

            var png = tex.EncodeToPNG();
            Destroy(tex);
            return png;
        }
    }
}
