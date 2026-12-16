// The inverted water surface that replaces the real ceiling, seen from below.
// Target look: a sunlit tropical shallow sea — bright azure, a sharp bright refraction network,
// sparkles, and a thick glossy lip that sags down along the walls with crashing foam.
//
//   * 5 peaked travelling waves (exp-sine) displace the tessellated surface; the same height
//     field gives exact per-pixel normals. Capillary octaves add only to the normal.
//   * Rim lip: within _RimWidth of the wall the surface bulges down by up to _RimDrop.
//     uv.y = metres to the wall, uv2.xy = unit direction toward the nearest wall.
//   * Schlick Fresnel, bright sunlit refraction network (UDF_Caustics), sparkles.
//   * Damped ring-wave packets (bobber splash, fish jumps) perturb the per-pixel normal.
Shader "UDF/CeilingWater"
{
    Properties
    {
        [Header(Colour)]
        _WaterTint ("Transmission Tint", Color) = (0.30,0.80,0.98,0.32)
        _DeepTint ("Grazing / Deep Tint", Color) = (0.06,0.46,0.80,0.86)
        _ReflectColor ("Reflection Colour", Color) = (0.86,0.95,1,1)
        _ScatterColor ("Light Colour", Color) = (0.75,1,1,1)
        _FoamTint ("Foam Colour", Color) = (0.97,1,1,0.95)

        [Header(Waves)]
        _WaveHeight ("Wave Height (m)", Float) = 0.022
        _WaveLength ("Main Wavelength (m)", Float) = 1.6
        _WaveDir ("Main Direction (deg)", Float) = 25
        _Choppiness ("Crest Sharpness", Range(0.5,3)) = 1.6
        _WaveTimeScale ("Wave Speed Multiplier", Float) = 0.8
        _DetailStrength ("Capillary Normal Strength", Range(0,2)) = 0.6
        [NoScaleOffset] _RippleTex ("Capillary Ripples (tileable slope map, set by CeilingWater)", 2D) = "gray" {}

        [Header(Light)]
        _CausticNet ("Sunlit Refraction Network", Range(0,3)) = 0.85
        _NetScale ("Network Scale", Float) = 1.6
        _Sparkle ("Sparkles", Range(0,3)) = 0.9
        _SpecDir ("Glint Light Dir (to light)", Vector) = (0.35,-1,0.25,0)
        _Gloss ("Glint Sharpness", Float) = 900
        _SpecIntensity ("Glint Intensity", Float) = 0.5
        _ScatterIntensity ("Crest Scatter", Float) = 0.9
        _SunDir ("Sea-side Light Dir (to light)", Vector) = (-0.2,1,0.3,0)

        [Header(Rim and Foam)]
        _RimDrop ("Rim Lip Drop (m)", Float) = 0.07
        _RimWidth ("Rim Lip Width (m)", Float) = 0.38
        _FoamBand ("Foam Width (m)", Float) = 0.16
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
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/EntityLighting.hlsl"
            #include "UDF_Underwater.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _WaterTint, _DeepTint, _ReflectColor, _ScatterColor, _FoamTint;
                float _WaveHeight, _WaveLength, _WaveDir, _Choppiness, _WaveTimeScale, _DetailStrength;
                float _CausticNet, _NetScale, _Sparkle;
                float4 _SpecDir, _SunDir;
                float _Gloss, _SpecIntensity, _ScatterIntensity;
                float _RimDrop, _RimWidth, _FoamBand, _EdgeAlphaFade, _RippleHeight, _RippleSpeed;
            CBUFFER_END
            float4 _UDF_Ripples[4];   // xyz = world pos, w = start time (global, set by CeilingWater)
            TEXTURE2D(_RippleTex); SAMPLER(sampler_RippleTex);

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
                half height : TEXCOORD2;
                half2 wallDir : TEXCOORD3;
                float4 waveBase : TEXCOORD4;   // xy = Dir(_WaveDir), z = k0, w = w0 (constant per draw)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            static const float kGravity = 9.81;

            float2 Rot2D(float2 d0, float c, float s)
            {
                return float2(d0.x * c - d0.y * s, d0.x * s + d0.y * c);
            }

            void AddWaveH(float2 xz, float2 dir, float k, float w, float amp, float t, inout float h)
            {
                float ph = k * dot(dir, xz) - w * t;
                h += amp * exp(_Choppiness * (sin(ph) - 1.0));
            }

            void AddWaveGrad(float2 xz, float2 dir, float k, float w, float amp, float t, inout half2 grad)
            {
                float ph = k * dot(dir, xz) - w * t;
                float s, c;
                sincos(ph, s, c);
                half e = (half)exp(_Choppiness * (s - 1.0));
                grad += (half)(amp * _Choppiness * k * c) * e * (half2)dir;
            }

            float WavesHeight(float2 xz, float2 d0, float k0, float w0, float t)
            {
                float h = 0.0, A = _WaveHeight;
                AddWaveH(xz, d0,                                       k0,             w0,             A,        t, h);
                AddWaveH(xz, Rot2D(d0,  0.78801075,  0.61566148),      k0 * 1.6393443, w0 * 1.2803688, A * 0.55, t, h);
                AddWaveH(xz, Rot2D(d0,  0.68199836, -0.73135370),      k0 * 2.3255814, w0 * 1.5249857, A * 0.38, t, h);
                AddWaveH(xz, Rot2D(d0, -0.19080900,  0.98162718),      k0 * 3.4482759, w0 * 1.8569534, A * 0.22, t, h);
                AddWaveH(xz, Rot2D(d0, -0.88294759, -0.46947156),      k0 * 5.2631579, w0 * 2.2941573, A * 0.13, t, h);
                AddWaveH(xz, Rot2D(d0,  0.97814760,  0.20791169),      k0 * 0.4166667, w0 * 0.6454972, A * 0.8,  t, h);   // slow swell: the whole sea breathes
                // (CeilingWater.SurfaceYAt mirrors these waves on the CPU so the bobber rides them)
                return h;
            }

            half2 WavesGrad(float2 xz, float2 d0, float k0, float w0, float t)
            {
                half2 grad = 0.0h;
                float A = _WaveHeight;
                AddWaveGrad(xz, d0,                                    k0,             w0,             A,        t, grad);
                AddWaveGrad(xz, Rot2D(d0,  0.78801075,  0.61566148),   k0 * 1.6393443, w0 * 1.2803688, A * 0.55, t, grad);
                AddWaveGrad(xz, Rot2D(d0,  0.68199836, -0.73135370),   k0 * 2.3255814, w0 * 1.5249857, A * 0.38, t, grad);
                AddWaveGrad(xz, Rot2D(d0, -0.19080900,  0.98162718),   k0 * 3.4482759, w0 * 1.8569534, A * 0.22, t, grad);
                AddWaveGrad(xz, Rot2D(d0, -0.88294759, -0.46947156),   k0 * 5.2631579, w0 * 2.2941573, A * 0.13, t, grad);
                AddWaveGrad(xz, Rot2D(d0,  0.97814760,  0.20791169),   k0 * 0.4166667, w0 * 0.6454972, A * 0.8,  t, grad);
                return grad;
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
                float h = WavesHeight(ws.xz, d0, k0, w0, t);
                float pin = smoothstep(0.0, 0.2, v.uv.y);
                float dR;
                float rim = RimHeight(v.uv.y, ws.xz, t, dR);
                float disp = (h - _WaveHeight * 0.5) * pin + rim;
                ws.y -= disp;                                   // toward the viewer = down
                o.positionWS = ws;
                o.positionCS = TransformWorldToHClip(ws);
                o.uv = v.uv;
                o.height = (half)((h - _WaveHeight * 0.5) * pin);
                o.wallDir = (half2)v.wallDir;
                o.waveBase = float4(d0, k0, w0);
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
            half AAFade(float cyclesPerMetre, float fp) { return (half)smoothstep(0.45, 0.2, fp * cyclesPerMetre); }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float t = _Time.y;
                float2 xz = i.positionWS.xz;
                float edge = i.uv.y;
                half pin = (half)smoothstep(0.0, 0.2, edge);
                float2 dxz = abs(ddx(xz)) + abs(ddy(xz));
                float fp = max(max(dxz.x, dxz.y), 1e-5);

                // ---- normal: waves + ripples + capillaries + the rim lip
                float2 d0 = i.waveBase.xy;
                half2 g = WavesGrad(xz, d0, i.waveBase.z, i.waveBase.w, t);
                half ripAA = AAFade(9.0, fp);
                if (ripAA > 0.001h)
                {
                    g += RipplesGrad(xz, t) * ripAA;
                }
                g *= pin;
                half2 gw = g;   // big waves + splash rings only
                // capillary ripples: two scales of a baked, mip-mapped slope map drifting in different
                // directions, nudged by the big waves. Mip + anisotropic filtering keep them crisp up close
                // and correctly smoothed far away / at grazing angles (no shimmer, no blur cut-off).
                //
                // One coherent surface, not layers sliding over each other: both scales are turned so the
                // map's prevailing ripple direction lines up with the main wave direction, and instead of
                // scrolling as a whole they travel a little way down-wind and cross-fade between two phases
                // (flow-map technique), so the ripples appear to form, run and fade in place.
                float th = radians(_WaveDir) - 0.5;                 // 0.5 rad = the map's prevailing direction
                float cs, sn;
                sincos(th, sn, cs);
                float2 xr = float2(xz.x * cs + xz.y * sn, -xz.x * sn + xz.y * cs);   // world -> map frame
                float ph0 = frac(t * 0.35), ph1 = frac(t * 0.35 + 0.5);
                half blend = (half)abs(1.0 - 2.0 * ph0);            // 1 when phase 0 resets, 0 at its middle
                float2 run = float2(0.88, 0.48);                    // down-wind in the map frame
                float2 uvA = xr / 0.75 + (float2)gw * 0.04;
                float2 uvB = xr / 0.31 + (float2)gw * 0.03;
                half2 rA = lerp(SAMPLE_TEXTURE2D(_RippleTex, sampler_RippleTex, uvA + run * (ph0 * 0.35)).rg,
                                SAMPLE_TEXTURE2D(_RippleTex, sampler_RippleTex, uvA + run * (ph1 * 0.35) + 0.37).rg, blend) * 2.0h - 1.0h;
                half2 rB = lerp(SAMPLE_TEXTURE2D(_RippleTex, sampler_RippleTex, uvB + run * (ph0 * 0.5) + 0.61).rg,
                                SAMPLE_TEXTURE2D(_RippleTex, sampler_RippleTex, uvB + run * (ph1 * 0.5) + 0.19).rg, blend) * 2.0h - 1.0h;
                half2 r = (rA * 0.11h + rB * 0.07h) * 1.25h;        // (cross-fading lowers contrast a little)
                g += (half)_DetailStrength * half2(r.x * cs - r.y * sn, r.x * sn + r.y * cs);   // map -> world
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

                // The player stands on the AIR side of this surface (the room), looking into the sea: like looking
                // down into a pool, upside down. So: see-through overhead, the sea's blue deepening toward grazing
                // angles, and a reflection of the ROOM that takes over toward grazing angles. There is no caustic
                // net on a real surface (caustics live on things under the water: fish, kelp, walls, floor).

                // ---- into the sea: bright azure overhead, deeper blue at grazing angles; troughs a little darker,
                // crests a little brighter (the light crosses less water there)
                half3 trans = lerp(_WaterTint.rgb, _DeepTint.rgb, smoothstep(0.15h, 0.9h, grazing));
                half crest = saturate(i.height / (half)max(_WaveHeight, 1e-4) + 0.4h);
                trans *= lerp(0.86h, 1.1h, crest);
                // slopes facing the sea light glow, the others dim. This is what makes the surface texture
                // visible from below: the big waves give a broad undulation, the capillary ripples (full slope g)
                // a fine pattern of bright and dark facets, like light refracted through a rippled surface.
                half3 Ls = (half3)normalize(_SunDir.xyz);
                half2 ld = Ls.xz / max(length(Ls.xz), 1e-3h);
                half2 gRip = g - gw;
                half net = (half)_CausticNet;
                trans *= 1.0h + clamp(dot(gw, ld) * 2.5h, -0.15h, 0.2h) * net
                              + clamp(dot(gRip, ld) * 3.5h + dot(gRip, half2(-ld.y, ld.x)) * 1.2h, -0.22h, 0.28h) * net;

                // ---- sparkles: tiny bright glints where capillaries face the viewer
                half spFade = AAFade(70.0, fp) * (half)_Sparkle;
                UNITY_BRANCH if (spFade > 0.001h)
                {
                    half sp = vnoise(xz * 70.0 + (float2)g * 40.0 + t * 1.5) * vnoise(xz * 53.0 - t * 1.1);
                    trans += _ScatterColor.rgb * smoothstep(0.55h, 0.85h, sp) * spFade;
                }

                // ---- light through thin crests
                half backL = saturate(dot(V, -Ls) * 0.5h + 0.5h);
                trans += _ScatterColor.rgb * (backL * backL * backL) * crest * (half)(_ScatterIntensity * 0.35);
                trans = UDF_RoomTint(trans, 0.6h);

                // ---- reflection of the real room: PICO light estimation's environment cubemap (unity_SpecCube0, see
                // RoomLight.cs). A blurred mip bent by the waves reads as a rippled reflection, and the room's lamps
                // (HDR-bright texels) turn into glints sliding over the wave facets. No estimate: a warm grey room.
                float3 R = reflect(-(float3)V, (float3)N);
                half3 env = DecodeHDREnvironment(SAMPLE_TEXTURECUBE_LOD(unity_SpecCube0, samplerunity_SpecCube0, R, 2.5), unity_SpecCube0_HDR);
                half3 refl = lerp(UDF_RoomTint(half3(0.5h, 0.47h, 0.43h), 1.0h), env, (half)_UDF_RoomEnvOn);
                half3 lampGlint = max(refl - 0.9h, 0.0h) * (fresnel * 0.8h + 0.12h);
                half3 Lg = (half3)normalize(_SpecDir.xyz);
                half3 dN = abs(ddx(N)) + abs(ddy(N));
                float nVar = dot((float3)dN, (float3)dN);
                float safeGloss = max(_Gloss, 1e-4);
                float gloss = safeGloss / (1.0 + safeGloss * nVar);     // Toksvig-style: wider, dimmer glint
                half spec = (half)min(pow(max((float)dot(N, normalize(Lg + V)), 1e-4), gloss) * _SpecIntensity * sqrt(gloss / safeGloss), 0.8);

                // (a little reflection even straight overhead: the room and its lamps, broken up by the ripples)
                half3 col = lerp(trans, refl, saturate(fresnel + 0.05h)) + spec + lampGlint;
                half a = lerp(_WaterTint.a, _DeepTint.a, smoothstep(0.1h, 0.9h, grazing));
                a = max(a, fresnel);
                a = saturate(a + spec * 0.3h + dot(lampGlint, half3(0.3h, 0.59h, 0.11h)) * 0.5h);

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
                        foam = max(foam, (half)smoothstep(0.012, 0.0, edge) * 0.3h);   // faint meniscus line
                    }
                    if (rippleRing > 0.001)
                    {
                        foam = saturate(foam + (half)rippleRing * smoothstep(0.4h, 0.7h, foamNoise) * 0.5h);
                    }
                }

                // (no extra brightness on the lip: a bright, thick edge made the sea read as a glass slab)
                if (foam > 0.0h)
                {
                    half fMask = foam * _FoamTint.a;
                    col = lerp(col, UDF_RoomTint(_FoamTint.rgb, 0.6h), fMask);
                    a = lerp(a, 0.85h, fMask);
                }

                a *= (half)smoothstep(0.0, _EdgeAlphaFade, edge);
                return half4(col, saturate(a));
            }
            ENDHLSL
        }
    }
    FallBack Off
}
