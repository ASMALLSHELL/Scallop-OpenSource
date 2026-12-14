#ifndef UNITY2DGEMS_SUN_VISIBILITY_25D_INCLUDED
#define UNITY2DGEMS_SUN_VISIBILITY_25D_INCLUDED

TEXTURE2D(_GemSunShadowMap);
SAMPLER(sampler_GemSunShadowMap);

// World bounds of the cached RHalf occlusion texture: (minX, minY, 1/width, 1/height).
float4 _GemSunShadowBounds;
// Sun shadow sweep vector & filtering params: (offsetXPerHeight, offsetYPerHeight, depthBias, strength).
float4 _GemSunShadowSun;
// Height axis projection & texture resolution: (upX/scale, upY/scale, texWidth, texHeight).
float4 _GemSunHeightAxis;

// Per-receiver affine physical height plane set via MaterialPropertyBlock:
// height = clamp(dot(world.xy, _GemReceiverPlane.xy) + _GemReceiverPlane.z + lift, 0, max(0, _GemReceiverPlane.w)).
// Defaults to (0,0,0,0) for flat ground receivers (height = 0).
float4 _GemReceiverPlane;
float _GemReceiverLift;

/// Returns 1 when directly sunlit, 0 when shaded by a taller blocker along the sun ray.
/// Shorter structures can never cast shadows upward onto taller roofs or eaves.
half EvaluateSunVisibility25D(float3 world, float receiverLift = 0.0)
{
    if (_GemSunShadowSun.w <= 0.001) return 1.0h;

    float height = clamp(
        dot(world.xy, _GemReceiverPlane.xy) + _GemReceiverPlane.z + receiverLift,
        0.0,
        max(0.0, _GemReceiverPlane.w)
    );
    float2 projected = world.xy + (_GemSunShadowSun.xy - _GemSunHeightAxis.xy) * height;
    float2 uv = (projected - _GemSunShadowBounds.xy) * _GemSunShadowBounds.zw;
    if (any(uv < 0.0) || any(uv > 1.0)) return 1.0h;

    float bias = height <= 0.001 ? min(_GemSunShadowSun.z, 0.001) : _GemSunShadowSun.z;
    float threshold = height + max(0.0001, bias);

    half occluded;
    if (_GemSunHeightAxis.z > 1.5 && _GemSunHeightAxis.w > 1.5)
    {
        float2 texSize = _GemSunHeightAxis.zw;
        float2 invTexSize = 1.0 / texSize;
        float2 coord = uv * texSize - 0.5;
        float2 baseTexel = floor(coord);
        float2 fracPart = coord - baseTexel;
        float2 uv00 = (baseTexel + 0.5) * invTexSize;

        half s00 = step(threshold, SAMPLE_TEXTURE2D_LOD(_GemSunShadowMap, sampler_GemSunShadowMap, uv00, 0).r);
        half s10 = step(threshold, SAMPLE_TEXTURE2D_LOD(_GemSunShadowMap, sampler_GemSunShadowMap, uv00 + float2(invTexSize.x, 0.0), 0).r);
        half s01 = step(threshold, SAMPLE_TEXTURE2D_LOD(_GemSunShadowMap, sampler_GemSunShadowMap, uv00 + float2(0.0, invTexSize.y), 0).r);
        half s11 = step(threshold, SAMPLE_TEXTURE2D_LOD(_GemSunShadowMap, sampler_GemSunShadowMap, uv00 + invTexSize, 0).r);
        occluded = lerp(lerp(s00, s10, (half)fracPart.x), lerp(s01, s11, (half)fracPart.x), (half)fracPart.y);
    }
    else
    {
        float blocker = SAMPLE_TEXTURE2D_LOD(_GemSunShadowMap, sampler_GemSunShadowMap, uv, 0).r;
        occluded = step(threshold, blocker);
    }

    return 1.0h - occluded * (half)_GemSunShadowSun.w;
}

#endif
