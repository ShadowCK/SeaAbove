// Water inside the room aquarium (a box, origin at the bottom centre, size _Size; its "top"
// face is the water surface - mount the object upside down for an anti-gravity tank).
// The view ray's path through the box is computed analytically per pixel (slab test), so the
// water gets bluer/denser where you look through more of it — no depth texture needed.
// Top face: rippling surface with fresnel sky reflection + lamp glints. Sides: absorption tint,
// faint caustic shimmer and a bright meniscus line at the waterline.
Shader "UDF/TankWater"
{
    Properties
    {
        _Size ("Box Size (m)", Vector) = (0.7, 0.36, 0.38, 0)
        _ShallowColor ("Shallow Colour", Color) = (0.42, 0.9, 0.95, 1)
        _DeepColor ("Deep Colour", Color) = (0.05, 0.45, 0.68, 1)
        _Absorb ("Absorption (1/m)", Float) = 2.2
        _MinAlpha ("Min Alpha", Range(0,1)) = 0.08
        _MaxAlpha ("Max Alpha", Range(0,1)) = 0.72
        _SkyColor ("Reflected Sky", Color) = (0.85, 0.97, 1, 1)
        _Ripple ("Ripple Strength", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+10" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "UDF_Underwater.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Size;
                half4 _ShallowColor, _DeepColor, _SkyColor;
                half _Absorb, _MinAlpha, _MaxAlpha, _Ripple;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalOS : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.positionOS = v.positionOS.xyz;
                o.normalOS = v.normalOS;
                return o;
            }

            // gentle sum-of-sines height field on the top surface, returns d(h)/dx, d(h)/dz
            half2 RippleSlope(float2 p, float t)
            {
                half2 g = 0.0h;
                const half2 d1 = half2(0.8h, 0.6h), d2 = half2(-0.5h, 0.86h), d3 = half2(0.1h, -1.0h);
                g += d1 * ((half)cos(dot(p, float2(0.8, 0.6)) * 38.0 + t * 2.6) * 0.06h);
                g += d2 * ((half)cos(dot(p, float2(-0.5, 0.86)) * 55.0 + t * 3.4) * 0.045h);
                g += d3 * ((half)cos(dot(p, float2(0.1, -1.0)) * 81.0 + t * 4.3) * 0.03h);
                return g * _Ripple;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 camWS = GetCameraPositionWS();
                float3 camOS = TransformWorldToObject(camWS);
                float3 ro = camOS;
                float3 toPosOS = i.positionOS - camOS;
                float tHere = length(toPosOS);
                float3 rd = toPosOS / max(tHere, 1e-5);
                float3 bmin = float3(-_Size.x * 0.5, 0.0, -_Size.z * 0.5);
                float3 bmax = float3(_Size.x * 0.5, _Size.y, _Size.z * 0.5);
                float3 inv = 1.0 / (rd + (abs(rd) < 1e-5) * 1e-5);
                float3 t0 = (bmin - ro) * inv, t1 = (bmax - ro) * inv;
                float3 tmax3 = max(t0, t1);
                float tFar = min(min(tmax3.x, tmax3.y), tmax3.z);
                float thickness = max(0.0, tFar - tHere);

                // exit point height: looking down through the water reaches the deep bottom
                float exitY = ro.y + rd.y * tFar;
                float invSizeY = 1.0 / max(_Size.y, 0.01);
                half deep = (half)(saturate(1.0 - exitY * invSizeY) * 0.5 + saturate(thickness * 1.2) * 0.5);
                half3 col = lerp(_ShallowColor.rgb, _DeepColor.rgb, deep);
                half alpha = lerp(_MinAlpha, _MaxAlpha, 1.0h - exp(-_Absorb * (half)thickness));

                float t = _Time.y;
                half3 V = (half3)normalize(camWS - i.positionWS);
                if (i.normalOS.y > 0.5)
                {
                    // surface seen from above: ripples, fresnel sky, lamp glints
                    half2 s = RippleSlope(i.positionOS.xz, t);
                    // in world space: the box may be mounted upside down (anti-gravity tank),
                    // then this "top" face is the downward-facing surface seen from below
                    half3 n = (half3)normalize(TransformObjectToWorldDir(float3(-s.x, 1.0, -s.y)));
                    half f1 = 1.0h - saturate(dot(n, V));
                    half f2 = f1 * f1;
                    half fres = (f2 * f2) * 0.9h + 0.04h;
                    col = lerp(col, _SkyColor.rgb, fres);
                    half3 L = (half3)normalize(TransformObjectToWorldDir(float3(0.2, 1.0, 0.1)));
                    half spec = (half)pow(max((float)dot(reflect(-L, n), V), 1e-4), 180.0) * 1.6h;
                    col += spec;
                    alpha = saturate(max(alpha, 0.3h) + fres * 0.5h + spec);
                }
                else
                {
                    // sides: caustic shimmer (dimmer lower down) + bright meniscus line
                    half h01 = (half)saturate(i.positionOS.y * invSizeY);
                    half c = UDF_Caustics(i.positionWS * float3(1.4, 1.0, 1.4) + float3(0.0, 0.0, i.positionWS.y * 0.6), 3.0);
                    col += c * 0.12h * h01;
                    half men = (half)smoothstep(_Size.y - 0.012, _Size.y - 0.002, i.positionOS.y);
                    col = lerp(col, half3(0.92h, 1.0h, 1.0h), men * 0.75h);
                    alpha = max(alpha, men * 0.8h);
                    half f1 = 1.0h - saturate(abs(dot((half3)normalize(TransformObjectToWorldDir(i.normalOS)), V)));
                    half fres = f1 * f1 * f1;
                    alpha = saturate(alpha + fres * 0.15h);
                }
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
