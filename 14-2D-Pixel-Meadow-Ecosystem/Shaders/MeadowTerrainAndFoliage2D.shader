Shader "Unity2DGems/2D/Meadow Terrain & Foliage"
{
    Properties
    {
        [PerRendererData] _MainTex ("Diffuse", 2D) = "white" {}
        [PerRendererData] _NormalMap ("Normal Map", 2D) = "bump" {}
        [Toggle] _SampleGroundWarmth ("Sample Ground Blue-Channel Warmth", Float) = 1.0
        _SpriteCellPixels ("Sprite Sheet Cell Size (px)", Float) = 16.0
        _NormalStrength ("Normal Strength", Range(0, 2)) = 0.75
        _SunGain ("Sun Gain", Range(0, 2)) = 1.0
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
            #include "MeadowSurface2D.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_NormalMap);
            SAMPLER(sampler_NormalMap);
            float4 _MainTex_TexelSize;

            float4 _MeadowSunDirection;
            half4 _MeadowSunRadiance;
            half4 _MeadowAmbientColor;
            half4 _Color;
            half4 _RendererColor;
            float _SampleGroundWarmth;
            float _SpriteCellPixels;
            half _NormalStrength;
            half _SunGain;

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
                float3 meadowGrid : TEXCOORD2;
                half3 normalWS : TEXCOORD3;
                half3 tangentWS : TEXCOORD4;
                half3 bitangentWS : TEXCOORD5;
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
                float alphaEnc = v.color.a;
                o.meadowGrid = ComputeMeadowSpriteGrid(o.positionWS, alphaEnc);
                BendGroundFoliage2D(o.positionWS, alphaEnc);

                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = v.uv;
                o.normalWS = -GetViewForwardDir();
                o.tangentWS = TransformObjectToWorldDir(v.tangent.xyz) * unity_SpriteProps.x;
                o.bitangentWS = cross(o.normalWS, o.tangentWS) * v.tangent.w * unity_SpriteProps.y;

                o.color = half4(v.color.rgb, (half)alphaEnc) * _Color * _RendererColor * unity_SpriteColor;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half4 albedo = half4(tex.rgb, tex.a) * half4(i.color.rgb, i.color.a);
                clip(albedo.a - 0.01h);

                if (i.meadowGrid.z > 0.5)
                {
                    albedo.rgb = EvaluateMeadowSpriteAlbedo(albedo.rgb, i.uv, i.meadowGrid, _MainTex_TexelSize, _SpriteCellPixels);
                }
                else if (_SampleGroundWarmth > 0.5 && albedo.g > max(albedo.r, albedo.b) * 0.92h)
                {
                    albedo.rgb = (half3)MeadowGrassAlbedo(albedo.rgb, WorldToMeadowGrid(i.positionWS), _MeadowGrassWarmth);
                }

                half3 normalTS = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, i.uv));
                normalTS = normalize(half3(normalTS.xy * _NormalStrength, max(normalTS.z, 0.001h)));
                half3 normalWS = normalize(i.tangentWS * normalTS.x + i.bitangentWS * normalTS.y + i.normalWS * normalTS.z);

                half hasSun = dot(_MeadowSunDirection.xyz, _MeadowSunDirection.xyz) > 0.001 ? 1.0h : 0.0h;
                half3 sunDir = hasSun > 0.5h ? normalize((half3)_MeadowSunDirection.xyz) : half3(-0.35h, 0.55h, 0.75h);
                half3 sunCol = hasSun > 0.5h ? _MeadowSunRadiance.rgb : half3(0.42h, 0.40h, 0.36h);
                half3 ambCol = hasSun > 0.5h ? _MeadowAmbientColor.rgb : half3(0.62h, 0.65h, 0.68h);

                half ndl = saturate(dot(normalWS, sunDir));
                half3 lit = albedo.rgb * (ambCol + sunCol * (ndl * _SunGain));
                return half4(lit, albedo.a);
            }
            ENDHLSL
        }
    }
}
