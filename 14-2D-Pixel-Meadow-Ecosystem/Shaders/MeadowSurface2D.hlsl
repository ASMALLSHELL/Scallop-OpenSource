#ifndef UNITY2DGEMS_MEADOW_SURFACE_2D_INCLUDED
#define UNITY2DGEMS_MEADOW_SURFACE_2D_INCLUDED

TEXTURE2D(_MeadowOccupancyMap);
SAMPLER(sampler_MeadowOccupancyMap);

// (originX, originY, invGridWidth, invGridHeight)
float4 _MeadowGridParams;
// (time, amp, gust, enabled)
float4 _MeadowWind;
// (upX, upY, rightX, rightY) for ground foliage bending in tile world units
float4 _MeadowGroundWindBasis;
// (rain, time, seed, 0)
float4 _MeadowWeather;
float _MeadowGrassWarmth;
float _MeadowFoliageWarmth;

float MeadowSurfaceHash(int2 cell, uint salt)
{
    uint h = (uint)cell.x * 0x9E3779B1u ^ (uint)cell.y * 0x85EBCA77u ^ salt * 0xC2B2AE3Du;
    h ^= h >> 16;
    h *= 0x7FEB352Du;
    h ^= h >> 15;
    h *= 0x846CA68Bu;
    h ^= h >> 16;
    return (h & 0xFFFFFFu) / 16777216.0;
}

float3 MeadowLinearToColorSpace(float3 c)
{
    #ifndef UNITY_COLORSPACE_GAMMA
    return SRGBToLinear(c);
    #else
    return c;
    #endif
}

float2 WorldToMeadowGrid(float3 positionWS)
{
    return positionWS.xy - _MeadowGridParams.xy;
}

/// <summary>
/// Shifts lush vs dry grass patches gently toward warm yellow while preserving hand-painted highlight luminance.
/// Reads dry/warm weight from _MeadowOccupancyMap.b.
/// </summary>
float3 MeadowGrassAlbedo(float3 color, float2 gridPixel, float warmth)
{
    if (warmth <= 0.001 || _MeadowGridParams.z <= 0.0) return color;
    float2 uv = (gridPixel + 0.5) * _MeadowGridParams.zw;
    if (any(uv < 0.0) || any(uv > 1.0)) return color;

    float weight = SAMPLE_TEXTURE2D_LOD(_MeadowOccupancyMap, sampler_MeadowOccupancyMap, uv, 0).b * warmth;
    if (weight <= 0.004) return color;

    // Micro grain breaks smooth contour rings across 16px pixels without mutating tile luminance balance.
    float grain = MeadowSurfaceHash((int2)floor(gridPixel * 16.0), (uint)_MeadowWeather.z);
    weight = saturate(weight + (grain - 0.5) * 0.22 * weight * (1.0 - weight));

    #ifndef UNITY_COLORSPACE_GAMMA
    color = LinearToSRGB(color);
    #endif
    color += float3(34.0 * weight, -12.0 * weight * weight, -18.0 * weight) / 255.0;
    return MeadowLinearToColorSpace(saturate(color));
}

/// <summary>
/// Decodes pixel-snapped root height stored in vertex alpha bytes 1..128 (static tiles stay opaque 255)
/// so batched Tilemap grass tips sway smoothly along traveling forest gusts without tearing from roots.
/// </summary>
void BendGroundFoliage2D(inout float3 positionWS, inout float alpha)
{
    if (all(_MeadowGroundWindBasis.xy == 0.0) || alpha < 0.002 || alpha > 0.503)
        return;

    float root = (round(alpha * 255.0) - 1.0) / 16.0;
    alpha = 1.0;
    if (_MeadowWind.w < 0.5) return;

    float2 up = _MeadowGroundWindBasis.xy;
    float height = dot(positionWS.xy, up) - root;
    height -= 8.0 * floor((height + 2.0) / 8.0);
    float2 baseWS = positionWS.xy - height * up / max(1e-5, dot(up, up));
    float spatial = dot(baseWS, float2(0.25, 0.12));
    float t = _MeadowWind.x;
    float gust = 0.5 + 0.5 * sin(t * 0.51 - spatial);
    float phase = t * 1.04 - spatial + 0.24 * sin(dot(baseWS, float2(1.3, 1.7)));
    float sway = sin(phase) * lerp(0.13, 0.25, gust) + 0.038 * sin(2.7 * phase);
    float lean = clamp(sway * _MeadowWind.y + gust * gust * _MeadowWind.z * 0.09, -0.42, 0.42);
    positionWS.xy += _MeadowGroundWindBasis.zw * (height * lean);
}

float3 ComputeMeadowSpriteGrid(float3 positionWS, float alpha)
{
    if (_MeadowFoliageWarmth <= 0.0 || alpha < 0.002 || alpha > 0.503)
        return float3(0.0, 0.0, 0.0);
    return float3(WorldToMeadowGrid(positionWS), 1.0);
}

/// <summary>
/// Recover un-bent root tile coordinates from UV + world derivatives so mirrored or wind-swayed
/// foliage tufts always inherit the exact fertility hue directly underneath their roots.
/// </summary>
half3 EvaluateMeadowSpriteAlbedo(half3 pigment, float2 uv, float3 gridInfo, float4 texelSize, float cellPx)
{
    if (gridInfo.z < 0.5) return pigment;

    float2 sheetCell = uv * (texelSize.zw / max(1.0, cellPx));
    float orientation = dot(float2(ddx(gridInfo.x), ddy(gridInfo.x)), float2(ddx(uv.x), ddy(uv.x)));
    float2 offset = frac(sheetCell) - float2(0.5, 0.0);
    offset.x *= orientation < 0.0 ? -1.0 : 1.0;
    float2 rootPixel = (floor((gridInfo.xy - offset) * 16.0 + 0.5) + 0.5) / 16.0;

    // Preserve petal highlights (e.g. vivid yellows/whites/blues); shift green blades & shadowed stems.
    if (pigment.g <= max(pigment.r, pigment.b) ||
        (pigment.b > pigment.r && pigment.g > MeadowLinearToColorSpace(float3(0.55, 0.55, 0.55)).g))
        return pigment;

    return (half3)MeadowGrassAlbedo(pigment, rootPixel, _MeadowFoliageWarmth);
}

#endif
