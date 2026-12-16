// Shared "inside the upside-down sea" lighting: Beer-Lambert absorption over the view path
// through the water, projected caustics, and the sea's own light (which enters through the
// surface at the BOTTOM of the sea, i.e. it shines upward from the room side).
// Globals are set by CeilingWater.Build(); _UDF_WaterOn = 0 disables everything.
#ifndef UDF_UNDERWATER_INCLUDED
#define UDF_UNDERWATER_INCLUDED

float  _UDF_WaterOn;
float  _UDF_SurfaceY;
float  _UDF_SeaDepth;
float4 _UDF_DeepWater;      // rgb
float4 _UDF_Absorption;     // rgb, 1/m
float4 _UDF_SeaLightDir;    // xyz = direction TO the light (points down, toward the surface)
float4 _UDF_SeaLightColor;
// Real room lighting from PICO light estimation (RoomLight.cs): rgb = tint * exposure, a = 1 once set.
// Unset globals read as 0, so a = 0 means "no estimate yet" and leaves colours untouched.
float4 _UDF_RoomLight;
// 1 once RoomLight has a real room cubemap from light estimation (bound as the environment reflection,
// unity_SpecCube0); 0 = fall back to a flat room colour.
float  _UDF_RoomEnvOn;

// Matches virtual surfaces to how bright / warm the real room is; amount 0..1.
half3 UDF_RoomTint(half3 col, half amount)
{
    half3 k = _UDF_RoomLight.a > 0.5 ? (half3)_UDF_RoomLight.rgb : half3(1, 1, 1);
    return col * lerp(half3(1, 1, 1), k, amount);
}

float2 udf_hash22(float2 p)
{
    float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.xx + p3.yz) * p3.zy);
}

half udf_causticLayer(float2 p, float t)
{
    float2 g = floor(p);
    half2 f = (half2)frac(p);
    half d1Sq = 64.0h, d2Sq = 64.0h;
    [unroll] for (int y = -1; y <= 1; y++)
    [unroll] for (int x = -1; x <= 1; x++)
    {
        float2 ofs = float2(x, y);
        half2 r = 0.5h + 0.45h * (half2)sin(t + 6.2831 * udf_hash22(g + ofs));
        half2 diff = (half2)ofs + r - f;
        half dSq = dot(diff, diff);
        if (dSq < d1Sq) { d2Sq = d1Sq; d1Sq = dSq; } else if (dSq < d2Sq) d2Sq = dSq;
    }
    return sqrt(d2Sq) - sqrt(d1Sq);
}

// 0..~1.5 bright caustic network, projected along the light onto world xz
half UDF_Caustics(float3 positionWS, float scale)
{
    float t = _Time.y;
    float2 p = positionWS.xz * scale;
    half a = udf_causticLayer(p + float2(t * 0.11, t * 0.07), t * 0.9);
    half b = udf_causticLayer(p * 1.37 + float2(-t * 0.08, t * 0.12) + 4.3, t * 1.1 + 2.0);
    half ca = saturate(1.0h - smoothstep(0.0h, 0.18h, a));
    half cb = saturate(1.0h - smoothstep(0.0h, 0.22h, b));
    return ca * ca * 0.6h + cb * cb * 0.4h + ca * cb * 0.8h;
}

// One-layer version (half the cost) for large screen areas such as walls and the floor.
float UDF_Caustics1(float3 positionWS, float scale)
{
    float t = _Time.y;
    float2 p = positionWS.xz * scale;
    float a = udf_causticLayer(p + float2(t * 0.11, t * 0.07), t * 0.9);
    float ca = saturate(1.0 - smoothstep(0.0, 0.2, a));
    return ca * ca * 1.1;
}

// Length of the view ray inside the water (the camera is always below the surface).
float UDF_WaterPath(float3 positionWS, float3 cam)
{
    float3 ray = positionWS - cam;
    if (positionWS.y <= _UDF_SurfaceY || ray.y <= 1e-4) return 0.0;
    float tEnter = saturate((_UDF_SurfaceY - cam.y) / ray.y);
    return length(ray) * (1.0 - tEnter);
}

float UDF_WaterPath(float3 positionWS)
{
    return UDF_WaterPath(positionWS, GetCameraPositionWS());
}

// Applies absorption + in-scattering. Returns col unchanged above the water / when disabled.
half3 UDF_ApplyWaterFog(half3 col, float3 positionWS, float3 cam)
{
    if (_UDF_WaterOn <= 0.001 || positionWS.y <= _UDF_SurfaceY) return col;
    float path = UDF_WaterPath(positionWS, cam) * _UDF_WaterOn;
    half3 T = exp((half3)(-_UDF_Absorption.xyz * path));
    return col * T + (half3)_UDF_DeepWater.rgb * (1.0h - T);
}

half3 UDF_ApplyWaterFog(half3 col, float3 positionWS)
{
    return UDF_ApplyWaterFog(col, positionWS, GetCameraPositionWS());
}

// Lighting for a surface inside the sea: wrapped light from the surface side + caustics +
// blue ambient that darkens with depth.
half3 UDF_SeaLighting(half3 albedo, half3 n, float3 positionWS, half smoothness, half causticStrength, half3 V)
{
    half3 L = (half3)normalize(_UDF_SeaLightDir.xyz);
    half nDotL = dot(n, L);
    half ndl = saturate(nDotL * 0.6h + 0.4h);                         // soft wrap
    half depth01 = (half)saturate((positionWS.y - _UDF_SurfaceY) / max(_UDF_SeaDepth, 0.01));
    half cMask = saturate(nDotL + 0.3h) * lerp(1.0h, 0.35h, depth01) * causticStrength;
    half c = 0.0h;
    UNITY_BRANCH if (cMask > 0.001h)
    {
        c = UDF_Caustics(positionWS, 3.2) * cMask;
    }
    half3 lightCol = (half3)_UDF_SeaLightColor.rgb * lerp(1.0h, 0.55h, depth01);
    half3 ambient = lerp(half3(0.36h, 0.62h, 0.72h), half3(0.18h, 0.38h, 0.52h), depth01);
    half3 col = albedo * (ambient + lightCol * (ndl * 0.8h + c));

    half3 H = normalize(L + V);
    half spec = pow(max(dot(n, H), 1e-4h), lerp(8.0h, 128.0h, smoothness)) * smoothness * 0.35h;
    col += lightCol * spec;
    return col;
}

half3 UDF_SeaLighting(half3 albedo, float3 n, float3 positionWS, half smoothness, half causticStrength)
{
    half3 V = (half3)normalize(GetCameraPositionWS() - positionWS);
    return UDF_SeaLighting(albedo, (half3)n, positionWS, smoothness, causticStrength, V);
}

// Lighting inside the room aquarium: bright aqua ambient (the tank is shallow and lit), a
// warm-white key light and caustics. upSign = +1: lamp straight above the tank (normal tank);
// -1: the light enters through the downward-facing water surface (upside-down tank).
half3 UDF_TankLighting(half3 albedo, half3 n, float3 positionWS, half smoothness, half causticStrength, half upSign, half3 V)
{
    half3 L = normalize(half3(0.2h, upSign, 0.1h));
    half nDotL = dot(n, L);
    half ndl = saturate(nDotL * 0.55h + 0.45h);
    half cMask = saturate(nDotL + 0.35h) * causticStrength;
    half c = 0.0h;
    UNITY_BRANCH if (cMask > 0.001h)
    {
        c = UDF_Caustics(positionWS * float3(1.6, 1.0, 1.6), 3.2) * cMask;
    }
    half3 lightCol = half3(1.0h, 0.97h, 0.9h);
    half3 ambient = half3(0.34h, 0.58h, 0.66h);
    half3 col = albedo * (ambient + lightCol * ndl * 0.75h + half3(0.8h, 0.95h, 1.0h) * c * 0.8h);
    half3 H = normalize(L + V);
    col += lightCol * pow(max(dot(n, H), 1e-4h), lerp(8.0h, 128.0h, smoothness)) * smoothness * 0.4h;
    return col;
}

half3 UDF_TankLighting(half3 albedo, float3 n, float3 positionWS, half smoothness, half causticStrength, float upSign)
{
    half3 V = (half3)normalize(GetCameraPositionWS() - positionWS);
    return UDF_TankLighting(albedo, (half3)n, positionWS, smoothness, causticStrength, (half)upSign, V);
}

#endif
