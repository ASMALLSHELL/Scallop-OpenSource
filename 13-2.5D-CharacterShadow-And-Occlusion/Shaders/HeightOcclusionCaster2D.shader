Shader "Unity2DGems/2D/Height Occlusion Caster"
{
    Properties
    {
        [PerRendererData] _MainTex ("Caster Alpha", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            Blend One One
            BlendOp Max

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _OcclusionBounds;
            float4 _OcclusionSun;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float height : TEXCOORD1;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                // Vertex XY sits on the ground plane; Z stores physical elevation above ground.
                float2 projected = v.positionOS.xy + _OcclusionSun.xy * v.positionOS.z;
                float2 clipXY = (projected - _OcclusionBounds.xy) * _OcclusionBounds.zw * 2.0 - 1.0;
                #if UNITY_UV_STARTS_AT_TOP
                clipXY.y = -clipXY.y;
                #endif
                o.positionCS = float4(clipXY, 0.0, 1.0);
                o.uv = v.uv;
                o.height = v.positionOS.z;
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a - 0.5);
                return float4(max(0.0, i.height), 0.0, 0.0, 1.0);
            }
            ENDHLSL
        }
    }
}
