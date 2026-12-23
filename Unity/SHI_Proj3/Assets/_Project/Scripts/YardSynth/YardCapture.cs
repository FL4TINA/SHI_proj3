using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

/// <summary>
/// 한 장면을 두 번 찍는다.
///  1) RGB: 카메라로 보통 렌더 (조명·그림자·안개) + 약한 가우스 잡음 → PNG 8bit 3채널
///  2) 정답: 같은 카메라 행렬로 YardId 셰이더를 커맨드 버퍼에서 직접 그림 → 실수 렌더 텍스처
///     R = instance_id, G = 클래스. URP 중간 텍스처·후처리·sRGB 변환을 거치지 않으므로 값이 정확한 정수로 남는다
///
/// 마스크 배열은 PNG와 같은 순서(맨 위 행부터). blocks.csv 박스도 이 배열로 계산한다.
/// </summary>
public class YardCapture : System.IDisposable
{
    public const int W = YardSynthSpec.Width, H = YardSynthSpec.Height;
    static readonly int IdProp = Shader.PropertyToID("_YardId"), ClassProp = Shader.PropertyToID("_YardClass");

    readonly RenderTexture rgbRT, idRT;
    readonly Texture2D rgbTex, idTex;
    readonly Material idMat;
    readonly CommandBuffer cmd = new() { name = "YardIdPass" };

    public RenderTexture RgbTarget => rgbRT;

    public YardCapture(Shader idShader)
    {
        rgbRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4, name = "YardRgb" };
        idRT = new RenderTexture(W, H, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear) { antiAliasing = 1, filterMode = FilterMode.Point, name = "YardId" };
        rgbRT.Create();
        idRT.Create();
        rgbTex = new Texture2D(W, H, TextureFormat.RGB24, false);
        idTex = new Texture2D(W, H, TextureFormat.RGBAFloat, false, true);
        idMat = new Material(idShader);
        // 커맨드 버퍼에 직접 그릴 때는 역방향 Z(D3D 등)에 맞춰 깊이 비교를 Unity가 뒤집어 주지 않는다 → 직접 GEqual
        // (확인: reversed-Z에서 지우기 0 + GEqual만 블록·구역·도로가 모두 찍힘)
        idMat.SetFloat("_ZTest", (float)(SystemInfo.usesReversedZBuffer ? CompareFunction.GreaterEqual : CompareFunction.LessEqual));
    }

    /// <summary>RGB를 찍고 잡음을 더해 PNG 바이트로</summary>
    public byte[] RenderRgb(Camera cam, float noiseSigma, System.Random rng)
    {
        cam.targetTexture = rgbRT;
        cam.Render();
        var prev = RenderTexture.active;
        RenderTexture.active = rgbRT;
        rgbTex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
        RenderTexture.active = prev;

        var data = rgbTex.GetRawTextureData<byte>();
        if (noiseSigma > 0f)
        {
            // 픽셀마다 정규분포 잡음 (밝기 잡음 + 약한 색 잡음)
            for (int i = 0; i < data.Length; i += 3)
            {
                float lum = rng.Gauss() * noiseSigma;
                for (int c = 0; c < 3; c++)
                {
                    int v = data[i + c] + Mathf.RoundToInt(lum + rng.Gauss() * noiseSigma * 0.35f);
                    data[i + c] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
                }
            }
        }
        rgbTex.Apply(false);
        return rgbTex.EncodeToPNG();
    }

    /// <summary>정답 마스크. instance[i], semantic[i]: i = 행(위에서부터) × W + 열</summary>
    public void RenderLabels(Camera cam, List<YardTagged> tagged, ushort[] instance, byte[] semantic)
    {
        cmd.Clear();
        cmd.SetRenderTarget(idRT);
        // 깊이 지우기 값 = "가장 먼 곳". 역방향 Z에서는 0, 아니면 1
        cmd.ClearRenderTarget(true, true, Color.clear, SystemInfo.usesReversedZBuffer ? 0f : 1f);
        cmd.SetViewProjectionMatrices(cam.worldToCameraMatrix, GL.GetGPUProjectionMatrix(cam.projectionMatrix, true));
        foreach (var t in tagged)
        {
            if (t.RgbOnly || t.Renderer == null || !t.Renderer.enabled || !t.Renderer.gameObject.activeInHierarchy) continue;
            cmd.SetGlobalFloat(IdProp, t.InstanceId);
            cmd.SetGlobalFloat(ClassProp, t.Class);
            var mf = t.Renderer.GetComponent<MeshFilter>();   // ?. 금지: Unity 객체는 == null로 검사
            int subs = mf != null && mf.sharedMesh != null ? mf.sharedMesh.subMeshCount : 1;
            for (int s = 0; s < subs; s++) cmd.DrawRenderer(t.Renderer, idMat, s, 0);
        }
        Graphics.ExecuteCommandBuffer(cmd);

        var prev = RenderTexture.active;
        RenderTexture.active = idRT;
        idTex.ReadPixels(new Rect(0, 0, W, H), 0, 0, false);
        RenderTexture.active = prev;

        // D3D: 커맨드 버퍼 + GetGPUProjectionMatrix(…, true)로 그린 텍스처는 읽으면 0행이 맨 위다 (Python 검사가 구역 위치로 매번 확인)
        var px = idTex.GetRawTextureData<Color>();
        for (int i = 0; i < px.Length; i++)
        {
            Color c = px[i];
            instance[i] = (ushort)Mathf.Clamp(Mathf.RoundToInt(c.r), 0, 65535);
            semantic[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(c.g), 0, 255);
        }
    }

    // EncodeArrayToPNG는 배열 0행을 그림 맨 아래로 쓴다 (텍스처 순서) → 위아래를 뒤집어 넘긴다
    public static byte[] EncodeInstance(ushort[] instance) =>
        ImageConversion.EncodeArrayToPNG(FlipRows(instance), GraphicsFormat.R16_UNorm, W, H);

    public static byte[] EncodeSemantic(byte[] semantic) =>
        ImageConversion.EncodeArrayToPNG(FlipRows(semantic), GraphicsFormat.R8_UNorm, W, H);

    static T[] FlipRows<T>(T[] a)
    {
        var o = new T[a.Length];
        for (int y = 0; y < H; y++) System.Array.Copy(a, y * W, o, (H - 1 - y) * W, W);
        return o;
    }

    public void Dispose()
    {
        if (rgbRT != null) { rgbRT.Release(); Object.Destroy(rgbRT); }
        if (idRT != null) { idRT.Release(); Object.Destroy(idRT); }
        if (rgbTex != null) Object.Destroy(rgbTex);
        if (idTex != null) Object.Destroy(idTex);
        if (idMat != null) Object.Destroy(idMat);
        cmd.Release();
    }
}
