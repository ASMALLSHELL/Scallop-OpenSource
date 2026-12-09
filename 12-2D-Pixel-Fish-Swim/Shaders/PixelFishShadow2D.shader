Shader "Unity2DGems/2D/Pixel Fish Shadow"
{
    Properties
    {
        [NoScaleOffset] _FishAtlas("Fish Silhouettes Atlas", 2D) = "black" {}
        _FishAtlasGrid("Atlas Grid (Cols, Rows, TexW, TexH)", Vector) = (8, 4, 128, 64)
        _FishTilePixels("Pixels Per Tile", Float) = 16
        _InlandShallowTint("Inland Shallow Tint", Color) = (0.024, 0.064, 0.072, 1)
        _InlandDeepTint("Inland Deep Tint", Color) = (0.018, 0.048, 0.058, 1)
        _SeaShallowTint("Sea Shallow Tint", Color) = (0.026, 0.112, 0.142, 1)
        _SeaDeepTint("Sea Deep Tint", Color) = (0.016, 0.058, 0.096, 1)
        [HideInInspector] _UseWaterField("Use Water Field Mask", Float) = 0
        [NoScaleOffset] _WaterFieldTex("Water Field (R=Mask, G=ShoreDist, B=Coast, A=Lake)", 2D) = "white" {}
        [HideInInspector] _WaterGridOriginSize("Water Grid (OriginX, OriginY, SizeX, SizeY)", Vector) = (0, 0, 1, 1)
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off ZWrite Off

        Pass
        {
            Tags { "LightMode"="Universal2D" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_FishAtlas); SAMPLER(sampler_FishAtlas);
            TEXTURE2D(_WaterFieldTex); SAMPLER(sampler_WaterFieldTex);

            float4 _FishAtlasGrid; // (cols, rows, texW, texH)
            float _FishTilePixels;
            float _FishTime;
            float _UseWaterField;
            float4 _WaterGridOriginSize;
            half4 _InlandShallowTint;
            half4 _InlandDeepTint;
            half4 _SeaShallowTint;
            half4 _SeaDeepTint;

            struct Attributes
            {
                float3 positionOS : POSITION;
                half4 color : COLOR;
                float3 uv : TEXCOORD0;
                float4 warpAndTile : TEXCOORD1;
                float4 anim : TEXCOORD2;
                float4 look : TEXCOORD3;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 uv : TEXCOORD1;
                float4 warpAndTile : TEXCOORD2;
                float4 anim : TEXCOORD3;
                float4 look : TEXCOORD4;
                half4 color : COLOR;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.uv = input.uv;
                output.warpAndTile = input.warpAndTile;
                output.anim = input.anim;
                output.look = input.look;
                output.color = input.color;
                return output;
            }

            float SampleTilePoint(float2 source, float2 tile)
            {
                if (any(source < 0) || any(source >= 1)) return 0;
                float tp = max(1.0, _FishTilePixels);
                float2 texSize = max(_FishAtlasGrid.zw, float2(tp, tp));
                float2 pixel = min(floor(source * tp), tp - 1.0);
                float2 atlasUV = (tile * tp + pixel + 0.5) / texSize;
                return SAMPLE_TEXTURE2D(_FishAtlas, sampler_FishAtlas, atlasUV).a;
            }

            // Smoothly filtered bilinear sampling strictly clamped inside one species tile (zero neighbor-species bleed).
            float SampleTileSoft(float2 source, float2 tile, float softness)
            {
                float tp = max(1.0, _FishTilePixels);
                float pad = 1.0 / tp;
                if (any(source < -pad) || any(source > 1.0 + pad)) return 0;

                float2 texSize = max(_FishAtlasGrid.zw, float2(tp, tp));
                float2 p = source * tp - 0.5;
                float2 p0 = floor(p);
                float2 f = p - p0;

                float a00 = (p0.x >= 0 && p0.x < tp && p0.y >= 0 && p0.y < tp)
                    ? SAMPLE_TEXTURE2D(_FishAtlas, sampler_FishAtlas, (tile * tp + p0 + 0.5) / texSize).a : 0;
                float a10 = (p0.x + 1 >= 0 && p0.x + 1 < tp && p0.y >= 0 && p0.y < tp)
                    ? SAMPLE_TEXTURE2D(_FishAtlas, sampler_FishAtlas, (tile * tp + p0 + float2(1, 0) + 0.5) / texSize).a : 0;
                float a01 = (p0.x >= 0 && p0.x < tp && p0.y + 1 >= 0 && p0.y + 1 < tp)
                    ? SAMPLE_TEXTURE2D(_FishAtlas, sampler_FishAtlas, (tile * tp + p0 + float2(0, 1) + 0.5) / texSize).a : 0;
                float a11 = (p0.x + 1 >= 0 && p0.x + 1 < tp && p0.y + 1 >= 0 && p0.y + 1 < tp)
                    ? SAMPLE_TEXTURE2D(_FishAtlas, sampler_FishAtlas, (tile * tp + p0 + float2(1, 1) + 0.5) / texSize).a : 0;

                float b = lerp(lerp(a00, a10, f.x), lerp(a01, a11, f.x), f.y);
                return smoothstep(max(0.18, 0.40 - softness), min(0.86, 0.60 + softness), b);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float waterMask = 1.0;
                float shoreDepth = 2.5;
                float coast = 0.0;
                float isLake = 1.0;

                if (_UseWaterField > 0.5)
                {
                    float2 fieldUV = (input.positionWS.xy - _WaterGridOriginSize.xy) / _WaterGridOriginSize.zw;
                    if (any(fieldUV < 0) || any(fieldUV > 1)) clip(-1);
                    float4 field = SAMPLE_TEXTURE2D(_WaterFieldTex, sampler_WaterFieldTex, fieldUV);
                    waterMask = field.r;
                    shoreDepth = field.g * 31.875;
                    coast = field.b;
                    isLake = field.a;
                    clip(waterMask - 0.001);
                }

                float2 tile = round(input.warpAndTile.zw);
                float2 dorsalAxis = input.warpAndTile.xy;

                // Legacy 1D rail showcase path (anim.w < 0.5): 4-frame tail twitch + point-sampled flat silhouette.
                if (input.anim.w < 0.5)
                {
                    float2 legacySrc = input.uv.xy - dorsalAxis * (input.anim.y * saturate(1.0 - input.uv.z * 2.5));
                    float legacyAlpha = SampleTilePoint(legacySrc, tile) * input.color.a * waterMask;
                    clip(legacyAlpha - 0.001);
                    return half4(_InlandDeepTint.rgb, legacyAlpha);
                }

                float bodyU = saturate(input.uv.z);
                float s = 1.0 - bodyU; // 0 = nose, 1 = tail tip
                float envExp = max(0.8, input.look.w);
                float waveK = max(1.0, input.anim.w);

                // Travelling carangiform/anguilliform S-wave + curved turning C-bend along the spine.
                float swimWave = input.anim.y * pow(s, envExp) * sin(input.anim.x - waveK * s);
                float turnCurve = input.anim.z * (2.2 * (s - 0.45) * (s - 0.45) - 0.28);
                float bendScalar = swimWave + turnCurve;

                // Subtle water-surface refraction shimmer scaled by water calmness and dive depth.
                float fishDepth = saturate(input.look.y);
                float topDown = saturate(input.look.x);
                float refractAmp = lerp(0.020, 0.009, isLake) * (0.55 + 0.45 * fishDepth);
                float2 headAxis = float2(-dorsalAxis.y, dorsalAxis.x);
                float2 wp = input.positionWS.xy;
                float refractLong = sin(wp.y * 11.5 + _FishTime * 2.0 + wp.x * 2.1) * refractAmp;
                float refractLat = cos(wp.x * 9.8 - _FishTime * 1.65 + wp.y * 1.9) * refractAmp * (1.0 - topDown);

                float2 sourceBaseA = input.uv.xy - dorsalAxis * bendScalar;
                float2 sourceA = sourceBaseA + headAxis * refractLong + dorsalAxis * refractLat;
                float softness = lerp(0.04, 0.12, fishDepth);
                float bodyA = SampleTileSoft(sourceA, tile, softness);

                // Seamlessly symmetrize into a sleek top-down silhouette when turning through straight North/South.
                float bodyAlpha = bodyA;
                float2 sourceB = sourceA;
                if (topDown > 0.001)
                {
                    float signedLat = input.look.z;
                    float2 sourceBaseB = sourceBaseA - dorsalAxis * (2.0 * (signedLat - bendScalar));
                    sourceB = sourceBaseB + headAxis * refractLong - dorsalAxis * refractLat;
                    float bodyB = SampleTileSoft(sourceB, tile, softness);
                    float symCore = saturate(0.62 * (bodyA + bodyB) - 0.14);
                    bodyAlpha = lerp(bodyA, symCore, topDown);
                }

                // Thin tail & outer fin margins are slightly more translucent underwater than the dense torso.
                bodyAlpha *= lerp(0.84, 1.0, smoothstep(0.0, 0.38, bodyU));

                // Subtle projected shadow on the shallow lakebed/sand underneath for 3D underwater depth.
                float shallowBed = smoothstep(0.12, 1.0, shoreDepth) * exp(-shoreDepth / 5.2);
                float bedAlpha = 0.0;
                if (shallowBed > 0.02)
                {
                    float bedDu = input.color.r - 0.5;
                    float bedDv = input.color.g - 0.5;
                    float2 bedOffA = headAxis * bedDu + dorsalAxis * bedDv;
                    float bA = SampleTileSoft(sourceA - bedOffA, tile, softness + 0.16);
                    float bVal = bA;
                    if (topDown > 0.001)
                    {
                        float2 bedOffB = headAxis * bedDu - dorsalAxis * bedDv;
                        float bB = SampleTileSoft(sourceB - bedOffB, tile, softness + 0.16);
                        bVal = lerp(bA, 0.5 * (bA + bB), topDown);
                    }
                    bedAlpha = bVal * shallowBed * lerp(0.24, 0.08, fishDepth) * (1.0 - bodyAlpha * 0.7);
                }

                float combined = saturate(bodyAlpha + bedAlpha);
                float alpha = combined * input.color.a * waterMask;
                alpha *= lerp(0.75, 1.0, smoothstep(0.05, 0.45, shoreDepth));
                clip(alpha - 0.001);

                float deepSea = smoothstep(1.6, 8.5, shoreDepth);
                float3 inlandTint = lerp(_InlandShallowTint.rgb, _InlandDeepTint.rgb, fishDepth);
                float3 seaTint = lerp(_SeaShallowTint.rgb, _SeaDeepTint.rgb, saturate(deepSea * 0.65 + fishDepth * 0.35));
                float3 rgb = lerp(inlandTint, seaTint, coast * (1.0 - isLake));
                float bedWeight = bedAlpha / max(0.0001, combined);
                rgb = lerp(rgb, rgb * 0.85, bedWeight * 0.5);

                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
