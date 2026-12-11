// 적치장 합성 데이터용 정답 마스크 셰이더 (YardCapture가 커맨드 버퍼로 직접 그린다).
// R = 블록 instance_id, G = 의미 분할 클래스 (0 ~ 4). 조명·안개·후처리 없음, 실수(float) 렌더 텍스처에 그대로 기록.
// _YardId, _YardClass는 머티리얼 값이 아니라 전역 값: 그리기마다 커맨드 버퍼가 SetGlobalFloat로 바꾼다.
Shader "Hidden/YardSynth/Id"
{
    Properties
    {
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4   // YardCapture가 플랫폼에 맞춰 정한다
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Id"
            Cull Off
            ZWrite On
            ZTest [_ZTest]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            float _YardId;
            float _YardClass;

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
                return o;
            }

            float4 frag(Varyings i) : SV_Target
            {
                return float4(_YardId, _YardClass, 0, 1);
            }
            ENDHLSL
        }
    }
}
