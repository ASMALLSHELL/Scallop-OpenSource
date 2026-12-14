Shader "Unity2DGems/2D/Sprite Lit Occlusion"
{
    Properties
    {
        [PerRendererData] _MainTex ("Diffuse", 2D) = "white" {}
        [PerRendererData] _NormalMap ("Normal Map", 2D) = "bump" {}
        [PerRendererData] _GemReceiverPlane ("Receiver Plane (XY Up, -BaseY, MaxH)", Vector) = (0, 0, 0, 0)
        [PerRendererData] _GemReceiverLift ("Receiver Lift", Float) = 0
        _NormalStrength ("Normal Strength", Range(0, 2)) = 0.85
        _MacroBaseNormal ("Macro Surface Normal", Vector) = (0, 0, 1, 0)
        _SunGain ("Sun Gain", Range(0, 2)) = 1.0
        _AmbientShadeStrength ("Shadow Contrast", Range(0, 1)) = 0.55
        [HideInInspector] _Color ("Tint", Color) = (1, 1, 1, 1)
        [HideInInspector] _RendererColor ("Renderer Color", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite Off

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
            TEXTURE2D(_NormalMap);
            SAMPLER(sampler_NormalMap);

            float4 _GemSunDirection;
            half4 _GemSunRadiance;
            half4 _GemAmbientColor;
            half4 _Color;
            half4 _RendererColor;
            half _NormalStrength;
            half4 _MacroBaseNormal;
            half _SunGain;
            half _AmbientShadeStrength;

            struct Attributes
            {
                float3 positionOS : POSITION;
                float4 tangent : TANGENT;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half3 tangentWS : TEXCOORD3;
                half3 bitangentWS : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                SetUpSpriteInstanceProperties();

                v.positionOS = UnityFlipSprite(v.positionOS, unity_SpriteProps.xy);
                o.positionWS = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = v.uv;
                o.normalWS = -GetViewForwardDir();
                o.tangentWS = TransformObjectToWorldDir(v.tangent.xyz);
                o.bitangentWS = cross(o.normalWS, o.tangentWS) * v.tangent.w;
                o.color = v.color * _Color * _RendererColor * unity_SpriteColor;
                return o;
            }

            half3 RotateNormalAroundMacro(half3 detail, half3 macro, half strength)
            {
                detail = normalize(half3(detail.xy * strength, max(detail.z, 0.001h)));
                half3 basis = normalize(macro);
                half3 helper = abs(basis.y) < 0.999h ? half3(0.0h, 1.0h, 0.0h) : half3(0.0h, 0.0h, 1.0h);
                half3 right = normalize(cross(helper, basis));
                half3 up = cross(basis, right);
                return normalize(right * detail.x + up * detail.y + basis * detail.z);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half4 main = i.color * SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                if (main.a <= 0.001h) discard;

                half3 detailTS = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, i.uv));
                half3 normalTS = RotateNormalAroundMacro(detailTS, _MacroBaseNormal.xyz, _NormalStrength);
                half3 normalWS = normalize(i.tangentWS * normalTS.x + i.bitangentWS * normalTS.y + i.normalWS * normalTS.z);

                float sunLen = length(_GemSunDirection.xyz);
                half3 sunDir = sunLen > 0.001 ? (half3)(_GemSunDirection.xyz / sunLen) : half3(0.0h, 0.0h, 1.0h);
                half facing = saturate(dot(normalWS, sunDir));
                half visibility = EvaluateSunVisibility25D(i.positionWS, _GemReceiverLift);

                half3 ambient = _GemAmbientColor.rgb;
                half3 shadedAmbient = ambient * (1.0h - _AmbientShadeStrength * (1.0h - visibility));
                half3 direct = _GemSunRadiance.rgb * (_SunGain * facing * visibility);

                half3 lit = main.rgb * (shadedAmbient + direct);
                return half4(max(0.0h, lit), main.a);
            }
            ENDHLSL
        }
    }
}
