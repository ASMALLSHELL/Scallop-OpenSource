Shader "Unity2DGems/2D/Character Ground Shadow"
{
    Properties
    {
        [PerRendererData] _MainTex ("Character Frame", 2D) = "white" {}
        [PerRendererData] _CharacterShadowFoot ("World Foot (X, Y), Ground Z, Source Alpha", Vector) = (0, 0, 0, 1)
        _ShadowAlpha ("Shadow Opacity", Range(0, 1)) = 0.84
        _LateralScale ("Lateral Footprint Width", Range(0.3, 1.5)) = 0.83
        _IndoorSunTransmit ("External Sun Transmission", Range(0, 1)) = 1.0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

        Pass
        {
            Tags { "LightMode" = "Universal2D" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
            #include "SunVisibility25D.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            float4 _CharacterShadowFoot;
            float4 _GemShadowSun;   // (worldOffsetX, worldOffsetY, strength, _)
            half4 _GemShadowTint;   // (rgb, mixStrength)
            half _ShadowAlpha;
            float _LateralScale;
            half _IndoorSunTransmit;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                SetUpSpriteInstanceProperties();

                float3 p = TransformObjectToWorld(UnityFlipSprite(v.positionOS, unity_SpriteProps.xy));
                float2 relative = p.xy - _CharacterShadowFoot.xy;
                float2 across = float2(_GemShadowSun.y, -_GemShadowSun.x) / max(0.0001, length(_GemShadowSun.xy));
                if (across.x < 0.0) across = -across;

                float2 ground = _CharacterShadowFoot.xy + across * (_LateralScale * relative.x) + _GemShadowSun.xy * relative.y;
                o.positionCS = TransformWorldToHClip(float3(ground, _CharacterShadowFoot.z));
                o.uv = v.uv;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half alpha = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a;
                float3 foot = float3(_CharacterShadowFoot.xy, _CharacterShadowFoot.z);
                // Fade cleanly to zero when the character steps inside an occluding building/tree shadow.
                half rawVis = EvaluateSunVisibility25D(foot);
                half shadeThreshold = 1.0h - (half)_GemSunShadowSun.w;
                half unoccluded = _GemSunShadowSun.w > 0.001
                    ? saturate((rawVis - shadeThreshold) / max(0.001h, (half)_GemSunShadowSun.w))
                    : 1.0h;
                half direct = unoccluded * saturate(_IndoorSunTransmit);
                half3 tint = lerp(half3(0.045h, 0.060h, 0.100h), _GemShadowTint.rgb, _GemShadowTint.a);
                return half4(tint, alpha * direct * (half)_GemShadowSun.z * (half)_CharacterShadowFoot.w * _ShadowAlpha);
            }
            ENDHLSL
        }
    }
}
