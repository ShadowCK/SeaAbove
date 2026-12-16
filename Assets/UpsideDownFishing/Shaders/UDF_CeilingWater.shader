// The inverted water surface that replaces the real ceiling, seen from below.
// Tropical semi-realistic water: natural moving slopes and view-dependent reflections,
// with an art-directed aqua palette, restrained focusing light and a clean foam rim.
//
//   * 5 peaked travelling waves (exp-sine) displace the tessellated surface; the same height
//     gradients are interpolated from vertices; two mip-filtered slope samples add fine normals.
//   * Rim lip: within _RimWidth of the wall the surface bulges down by up to _RimDrop.
//     uv.y = metres to the wall, uv2.xy = unit direction toward the nearest wall.
//   * Schlick Fresnel, continuous glints and existing room reflections when available.
//   * Damped ring-wave packets (bobber splash, fish jumps) perturb the per-pixel normal.
Shader "UDF/CeilingWater"
{
    Properties
    {
        [HideInInspector] _LightShaftOrigin ("Light Shaft Origin", Vector) = (0,0,0,0)
        [Header(Colour)]
        _WaterTint ("Transmission Tint", Color) = (0.14,0.65,0.72,0.24)
        _DeepTint ("Grazing / Deep Tint", Color) = (0.035,0.38,0.60,0.70)
        _ReflectColor ("Reflection Colour", Color) = (0.72,0.88,0.94,1)
        _ScatterColor ("Light Colour", Color) = (0.55,0.90,0.86,1)
        _FoamTint ("Foam Colour", Color) = (0.92,0.98,0.97,0.78)

        [Header(Waves)]
        _WaveHeight ("Wave Height (m)", Float) = 0.075
        _WaveLength ("Main Wavelength (m)", Float) = 2.2
        _WaveDir ("Main Direction (deg)", Float) = 25
        _Choppiness ("Crest Sharpness", Range(0.5,3)) = 1.35
        _WaveTimeScale ("Wave Speed Multiplier", Float) = 0.70
        _DetailStrength ("Capillary Normal Strength", Range(0,2)) = 0.52
        [NoScaleOffset] _RippleTex ("Fine Slopes (RG), Broad Line Distance (B)", 2D) = "gray" {}

        [Header(Light)]
        _CausticNet ("Stylized Wave Lines", Range(0,3)) = 0.95
        _NetScale ("Wave Detail Tile Scale", Float) = 0.80
        _Sparkle ("Crest Glint Variation", Range(0,3)) = 0.25
        _EnvironmentReflection ("Room Reflection Amount", Range(0,1)) = 0.45
        _SpecDir ("Glint Light Dir (to light)", Vector) = (0.35,-1,0.25,0)
        _Gloss ("Glint Sharpness", Float) = 520
        _SpecIntensity ("Glint Intensity", Float) = 0.38
        _ScatterIntensity ("Crest Scatter", Float) = 0.55
        _SunDir ("Sea-side Light Dir (to light)", Vector) = (-0.2,1,0.3,0)

        [Header(Rim and Foam)]
        _RimDrop ("Rim Lip Drop (m)", Float) = 0.045
        _RimWidth ("Rim Lip Width (m)", Float) = 0.28
        _FoamBand ("Foam Width (m)", Float) = 0.075
        _EdgeAlphaFade ("Edge Fade (m)", Float) = 0.015
        _RippleHeight ("Ripple Height (m)", Float) = 0.005
        _RippleSpeed ("Ripple Speed (m/s)", Float) = 0.55
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+10" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "UDF_Underwater.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _WaterTint, _DeepTint, _ReflectColor, _ScatterColor, _FoamTint;
                float _WaveHeight, _WaveLength, _WaveDir, _Choppiness, _WaveTimeScale, _DetailStrength;
                float _CausticNet, _NetScale, _Sparkle, _EnvironmentReflection;
                float4 _SpecDir, _SunDir;
                float _Gloss, _SpecIntensity, _ScatterIntensity;
                float _RimDrop, _RimWidth, _FoamBand, _EdgeAlphaFade, _RippleHeight, _RippleSpeed;
                float4 _LightShaftOrigin;
            CBUFFER_END
            TEXTURE2D(_RippleTex);
            SAMPLER(sampler_RippleTex);
            float _UDF_RoomEnvOn; // Published by the existing RoomLight system; zero without a real estimate.
            float4 _UDF_Ripples[4];   // xyz = world pos, w = start time (global, set by CeilingWater)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float2 wallDir : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half2 heightAndShaft : TEXCOORD2;
                half2 wallDir : TEXCOORD3;
                half2 waveGrad : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            static const float kGravity = 9.81;

            float2 Rot2D(float2 d0, float c, float s)
            {
                return float2(d0.x * c - d0.y * s, d0.x * s + d0.y * c);
            }

            void AddWave(float2 xz, float2 dir, float k, float w, float amp, float t, inout float h, inout float2 grad)
            {
                float ph = k * dot(dir, xz) - w * t;
                float s, c;
                sincos(ph, s, c);
                float e = exp(_Choppiness * (s - 1.0));
                h += amp * e;
                grad += (amp * _Choppiness * k * c) * e * dir;
            }

            void Waves(float2 xz, float2 d0, float k0, float w0, float t, out float h, out float2 grad)
            {
                h = 0.0;
                grad = 0.0;
                float A = _WaveHeight;
                AddWave(xz, d0,                                     k0,             w0,             A,        t, h, grad);
                AddWave(xz, Rot2D(d0,  0.78801075,  0.61566148),      k0 * 1.6393443, w0 * 1.2803688, A * 0.55, t, h, grad);
                AddWave(xz, Rot2D(d0,  0.68199836, -0.73135370),      k0 * 2.3255814, w0 * 1.5249857, A * 0.38, t, h, grad);
                AddWave(xz, Rot2D(d0, -0.19080900,  0.98162718),      k0 * 3.4482759, w0 * 1.8569534, A * 0.22, t, h, grad);
                AddWave(xz, Rot2D(d0, -0.88294759, -0.46947156),      k0 * 5.2631579, w0 * 2.2941573, A * 0.13, t, h, grad);
            }

            half2 RipplesGrad(float2 xz, float t)
            {
                half2 grad = 0.0h;
                [unroll] for (int i = 0; i < 4; i++)
                {
                    float age = t - _UDF_Ripples[i].w;
                    if (age > 0.0 && age < 3.0)
                    {
                        float2 dv = xz - _UDF_Ripples[i].xz;
                        float d = length(dv) + 1e-4;
                        float x = d - age * _RippleSpeed;
                        if (abs(x) < 0.45)
                        {
                            float env = exp(-x * x * 60.0) * exp(-age * 1.3) / (1.0 + d * 4.0);
                            float k = 55.0;
                            float s, c;
                            sincos(x * k, s, c);
                            grad += (half2)((_RippleHeight * env * (k * c - 120.0 * x * s)) * (dv / d));
                        }
                    }
                }
                return grad;
            }

            // rounded lip: drop * (1 - e/w)^2 near the wall, with slow rolling swell along it
            float RimHeight(float edge, float2 xz, float t, out float dHdEdge)
            {
                float w = max(_RimWidth, 0.01);
                float u = saturate(1.0 - edge / w);
                if (u <= 0.0) { dHdEdge = 0.0; return 0.0; }
                float swell = 1.0 + 0.22 * sin(dot(xz, float2(4.1, 3.3)) + t * 1.7) * sin(dot(xz, float2(-2.3, 5.2)) - t * 1.1);
                dHdEdge = -2.0 * _RimDrop * swell * u / w;
                return _RimDrop * swell * u * u;
            }

            Varyings vert (Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 ws = TransformObjectToWorld(v.positionOS.xyz);
                float t = _Time.y;
                float r = radians(_WaveDir);
                float ds, dc;
                sincos(r, ds, dc);
                float2 d0 = float2(dc, ds);
                float k0 = 6.2831853 / max(_WaveLength, 1e-4);
                float w0 = sqrt(kGravity * k0) * _WaveTimeScale;
                float h;
                float2 grad;
                Waves(ws.xz, d0, k0, w0, t, h, grad);
                float pin = smoothstep(0.0, 0.2, v.uv.y);
                float dR;
                float rim = RimHeight(v.uv.y, ws.xz, t, dR);
                float disp = (h - _WaveHeight * 0.5) * pin + rim;
                ws.y -= disp;                                   // toward the viewer = down
                o.positionWS = ws;
                o.positionCS = TransformWorldToHClip(ws);
                o.uv = v.uv;
                float2 shaftDelta = ws.xz - _LightShaftOrigin.xy;
                half shaft = (half)saturate(1.0 - dot(shaftDelta, shaftDelta) * _LightShaftOrigin.z);
                o.heightAndShaft = half2((h - _WaveHeight * 0.5) * pin, shaft * shaft * _LightShaftOrigin.w);
                o.wallDir = (half2)v.wallDir;
                o.waveGrad = (half2)grad;
                return o;
            }

            half hash12(float2 p) { float3 p3 = frac(float3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return (half)frac((p3.x + p3.y) * p3.z); }
            half vnoise(float2 p)
            {
                float2 i = floor(p);
                half2 f = (half2)frac(p);
                half2 u = f * f * (3.0h - 2.0h * f);
                return lerp(lerp(hash12(i), hash12(i + float2(1, 0)), u.x), lerp(hash12(i + float2(0, 1)), hash12(i + 1), u.x), u.y);
            }

            // Anti-aliasing: fp = metres of surface covered by one pixel. A pattern with f cycles per metre
            // aliases once fp * f approaches 0.5 (Nyquist), which on a ceiling seen at 1-3 m and at grazing
            // angles turns fine detail into heavy stereo flicker. Each fine term fades out (to its average)
            // before it gets there.
            half AAFade(float cyclesPerMetre, float fp) { return (half)smoothstep(0.4, 0.12, fp * cyclesPerMetre); }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float t = _Time.y;
                float2 xz = i.positionWS.xz;
                float edge = i.uv.y;
                half pin = (half)smoothstep(0.0, 0.2, edge);
                float2 dxz = abs(ddx(xz)) + abs(ddy(xz));
                float fp = max(max(dxz.x, dxz.y), 1e-5);

                // Large waves are shared with vertex displacement, rather than evaluated per pixel.
                half2 g = i.waveGrad;
                half ripAA = AAFade(9.0, fp);
                if (ripAA > 0.001h)
                {
                    g += RipplesGrad(xz, t) * ripAA;
                }
                g *= pin;
                // The existing CPU-generated slope texture has mipmaps: fine ripples soften at
                // grazing angles instead of turning into stereo shimmer. Reuse the same samples
                // for stylized lines: B holds a much broader field, independent of the RG fine slopes.
                // Bend both with the actual swell so light lines help reveal the moving geometry.
                float2 detailUV = (xz + (float2)i.waveGrad * 0.25) * max(_NetScale, 0.05);
                half3 sampleA = SAMPLE_TEXTURE2D(_RippleTex, sampler_RippleTex, detailUV + t * float2(0.032, -0.021)).rgb;
                half2 capA = sampleA.rg * 2.0h - 1.0h;
                float2 crossUV = Rot2D(detailUV, 0.68199836, -0.73135370) * 0.73;
                half3 sampleB = SAMPLE_TEXTURE2D(_RippleTex, sampler_RippleTex, crossUV + t * float2(-0.024, 0.030) + 0.37).rgb;
                half2 capB = sampleB.rg * 2.0h - 1.0h;
                half2 capBWorld = (half2)Rot2D((float2)capB, 0.68199836, 0.73135370);
                g += (capA + capBWorld * 0.55h) * ((half)_DetailStrength * 0.13h) * pin;
                float dR;
                float rim = RimHeight(edge, xz, t, dR);
                if (rim > 0.0)
                {
                    half2 wd = i.wallDir;
                    if (dot(wd, wd) > 0.01h) g += normalize(wd) * (half)(-dR);  // edge shrinks toward the wall
                }

                half3 N = normalize(half3(-g.x, -1.0h, -g.y));
                half3 V = (half3)normalize(GetCameraPositionWS() - i.positionWS);
                if (dot(N, V) < 0.0h) N = -N;
                half NdotV = saturate(dot(N, V));
                half grazing = 1.0h - NdotV;
                half g2 = grazing * grazing;
                half fresnel = 0.02h + 0.98h * (g2 * g2 * grazing);

                // ---- transmission: bright azure, deeper blue at grazing angles
                half trough = saturate(0.5h - i.heightAndShaft.x / (half)max(_WaveHeight * 2.0, 1e-4));
                half depthTint = saturate(smoothstep(0.15h, 0.9h, grazing) * 0.85h + trough * 0.26h);
                half3 trans = lerp(_WaterTint.rgb, _DeepTint.rgb, depthTint);
                half swellShade = clamp(1.0h + dot(i.waveGrad, half2(0.8h, 0.6h)) * 2.0h, 0.78h, 1.22h);
                trans *= swellShade;

                // Broad, sparse stylized lines stay readable from the player's standing height.
                half aaA = max(fwidth(sampleA.b) * 1.5h, 0.006h);
                half aaB = max(fwidth(sampleB.b) * 1.5h, 0.006h);
                half lineA = 1.0h - smoothstep(0.04h - aaA, 0.12h + aaA, sampleA.b);
                half lineB = 1.0h - smoothstep(0.04h - aaB, 0.12h + aaB, sampleB.b);
                half net = saturate(lineA * 0.65h + lineB * 0.45h);
                half shaftEntry = i.heightAndShaft.y * (0.23h + net * 0.78h);
                trans += _ScatterColor.rgb * (net * (half)_CausticNet * 0.48h + shaftEntry) * (1.0h - grazing * 0.4h);

                // ---- light through thin crests
                half3 Ls = (half3)normalize(_SunDir.xyz);
                half crest = saturate(i.heightAndShaft.x / (half)max(_WaveHeight, 1e-4) + 0.4h);
                half backL = saturate(dot(V, -Ls) * 0.5h + 0.5h);
                trans += _ScatterColor.rgb * (backL * backL * backL) * crest * (half)(_ScatterIntensity * 0.35);

                // ---- reflection + glint
                half3 R = reflect(-V, N);
                half3 refl = _ReflectColor.rgb * lerp(0.7h, 1.0h, saturate(-R.y));
                // RoomLight already supplies the real room's cubemap. No extra camera or render pass.
                UNITY_BRANCH if (_UDF_RoomEnvOn > 0.001 && _EnvironmentReflection > 0.001)
                {
                    half4 encoded = SAMPLE_TEXTURECUBE_LOD(unity_SpecCube0, samplerunity_SpecCube0, R, 2.0);
                    half3 environment = min(DecodeHDREnvironment(encoded, unity_SpecCube0_HDR), 1.6h);
                    refl = lerp(refl, environment, (half)saturate(_UDF_RoomEnvOn * _EnvironmentReflection));
                }
                half3 Lg = (half3)normalize(_SpecDir.xyz);
                half3 dN = abs(ddx(N)) + abs(ddy(N));
                float nVar = dot((float3)dN, (float3)dN);
                float safeGloss = max(_Gloss, 1e-4);
                float gloss = safeGloss / (1.0 + safeGloss * nVar);     // Toksvig-style: wider, dimmer glint
                float ndh = max((float)dot(N, normalize(Lg + V)), 1e-4);
                float fineGlint = pow(ndh, gloss) * sqrt(gloss / safeGloss);
                float softGlint = pow(ndh, max(8.0, gloss * 0.08)) * 0.07;
                half spec = (half)min((fineGlint + softGlint) * _SpecIntensity, 0.65);
                spec *= 1.0h + net * (half)_Sparkle * 0.25h;

                half3 col = lerp(trans, refl, fresnel) + spec;
                half a = lerp(_WaterTint.a, _DeepTint.a, smoothstep(0.1h, 0.9h, grazing));
                a = max(a, fresnel);
                a = saturate(a + spec * 0.2h + net * (half)_CausticNet * 0.045h);
                a = lerp(a, max(a, 0.65h), saturate(net * (half)_CausticNet * 0.60h));

                // ---- foam: rolling bands along the lip, broken by noise, plus fresh splashes
                float rippleRing = 0.0;
                [unroll] for (int k = 0; k < 4; k++)
                {
                    float age = t - _UDF_Ripples[k].w;
                    if (age > 0.0 && age < 1.0)
                    {
                        float2 dv = xz - _UDF_Ripples[k].xz;
                        float dSq = dot(dv, dv);
                        float maxR = age * _RippleSpeed + 0.15;
                        if (dSq < maxR * maxR)
                        {
                            float d = sqrt(dSq);
                            float x = (d - age * _RippleSpeed) * 45.0;
                            float ring = exp(-x * x) * 0.6 + exp(-dSq * 900.0) * (1.0 - age);
                            rippleRing += ring * (1.0 - age);
                        }
                    }
                }

                half foam = 0.0h;
                bool nearEdge = edge < max(_FoamBand * 1.45, 0.036);
                UNITY_BRANCH if (nearEdge || rippleRing > 0.001)
                {
                    half n1 = vnoise(xz * 14.0 + t * 0.35);
                    half n2Fade = AAFade(41.0, fp);
                    half n2 = n2Fade > 0.001h ? lerp(0.5h, vnoise(xz * 41.0 - t * 0.6), n2Fade) : 0.5h;
                    half foamNoise = n1 * 0.65h + n2 * 0.35h;
                    if (nearEdge)
                    {
                        float band = _FoamBand * (0.55 + 0.9 * (float)n1);
                        half rolling = 0.5h + 0.5h * (half)sin(edge * 55.0 - t * 2.6 + (float)n1 * 6.0) * AAFade(8.8, fp);
                        foam = (half)smoothstep(band, band * 0.2, edge) * smoothstep(0.3h, 0.6h, foamNoise + 0.2h * rolling);
                        foam = max(foam, (half)smoothstep(0.022, 0.0, edge) * 0.55h);   // a thin meniscus, not a white outline
                    }
                    if (rippleRing > 0.001)
                    {
                        foam = saturate(foam + (half)rippleRing * smoothstep(0.4h, 0.7h, foamNoise) * 0.5h);
                    }
                }

                // the lip catches light: brighter, more opaque
                if (rim > 0.0)
                {
                    half lip = (half)saturate(rim / max(_RimDrop, 1e-4));
                    col += _ScatterColor.rgb * lip * 0.25h;
                    a = lerp(a, 0.95h, lip * 0.5h);
                }
                if (foam > 0.0h)
                {
                    half fMask = foam * _FoamTint.a;
                    col = lerp(col, _FoamTint.rgb, fMask);
                    a = lerp(a, 1.0h, fMask);
                }

                a *= (half)smoothstep(0.0, _EdgeAlphaFade, edge);
                return half4(col, saturate(a));
            }
            ENDHLSL
        }
    }
    FallBack Off
}
