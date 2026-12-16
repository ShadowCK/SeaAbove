// Opaque surfaces living inside the upside-down sea: scanned rocks/corals (albedo + normal
// map) and procedural kelp (vertex colour, double-sided, current sway).
// Lighting/fog/caustics come from UDF_Underwater.hlsl so everything in the sea matches.
Shader "UDF/Underwater"
{
    Properties
    {
        _BaseMap ("Albedo", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1,1,1,1)
        [NoScaleOffset] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Float) = 1
        _Smoothness ("Wetness", Range(0,1)) = 0.35
        _Caustics ("Caustic Strength", Range(0,2)) = 1
        _UseVertexColor ("Use Vertex Colour", Range(0,1)) = 0
        _Translucency ("Translucency (thin blades)", Range(0,1)) = 0
        _Sway ("Sway Amount (m at uv.y=1)", Float) = 0
        _SwayFreq ("Sway Speed", Float) = 1.3
        _Emission ("Emission", Color) = (0,0,0,0)
        _RimLight ("Rim Light", Range(0,1)) = 0
        _SwimAmp ("Swim Amplitude", Float) = 0
        _SwimFreq ("Swim Frequency (per m)", Float) = 18
        _SwimSpeed ("Swim Speed", Float) = 8
        _SwimPhase ("Swim Phase", Float) = 0
        _HeadZ ("Head Z (no wiggle in front)", Float) = 0.05
        _Bend ("Body Bend (curvature 1/m, + = toward +X)", Float) = 0
        _Roll ("Body Roll (radians, around +Z)", Float) = 0
        _Wet ("Wet / out of the water (leaping fish)", Range(0,1)) = 0
        _TankLit ("Aquarium Lighting (0 sea, 1 lamp above, 2 upside-down tank lit from below)", Range(0,2)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "UDF_Underwater.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _BumpScale, _Smoothness, _Caustics, _UseVertexColor, _Translucency;
                float _Sway, _SwayFreq, _Cull;
                half4 _Emission;
                half _RimLight, _TankLit, _Wet;
                float _SwimAmp, _SwimFreq, _SwimSpeed, _SwimPhase, _HeadZ, _Bend, _Roll;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float4 tangentWS : TEXCOORD3;
                float3 positionOS : TEXCOORD4;
                half4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p = v.positionOS.xyz;
                if (_SwimAmp > 0)
                {
                    // body wave grows toward the tail (head is +Z)
                    float tail = saturate((_HeadZ - p.z) * 4.0);
                    p.x += sin(_Time.y * _SwimSpeed + _SwimPhase - p.z * _SwimFreq) * _SwimAmp * tail;
                }
                // turning: the body curves into the turn and banks (both set per fish from its motion)
                float3 nOS = v.normalOS;
                float3 tOS = v.tangentOS.xyz;
                if (_Bend != 0 || _Roll != 0)
                {
                    float behind = max(0.0, _HeadZ - p.z);
                    p.x += 0.5 * _Bend * behind * behind;
                    float cr = cos(_Roll), sr = sin(_Roll);
                    p.xy = float2(p.x * cr - p.y * sr, p.x * sr + p.y * cr);
                    nOS.xy = float2(nOS.x * cr - nOS.y * sr, nOS.x * sr + nOS.y * cr);
                    tOS.xy = float2(tOS.x * cr - tOS.y * sr, tOS.x * sr + tOS.y * cr);
                }
                float3 ws = TransformObjectToWorld(p);
                if (_Sway > 0)
                {
                    // slow current + faster flutter, growing quadratically toward the free end
                    float w = v.uv.y * v.uv.y * _Sway;
                    float t = _Time.y * _SwayFreq;
                    float ph = dot(ws.xz, float2(1.3, 0.9));
                    ws.x += (sin(t + ph) * 0.8 + sin(t * 2.7 + ph * 2.1) * 0.25) * w;
                    ws.z += (cos(t * 0.8 + ph * 1.2) * 0.6 + sin(t * 3.1 + ph) * 0.2) * w;
                }
                o.positionWS = ws;
                o.positionCS = TransformWorldToHClip(ws);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.normalWS = TransformObjectToWorldNormal(nOS);
                o.tangentWS = float4(TransformObjectToWorldDir(tOS), v.tangentOS.w * GetOddNegativeScale());
                o.color = v.color;
                o.positionOS = v.positionOS.xyz;
                return o;
            }

            // A fish that has leapt out of the sea into the room: lit by the air (not the blue sea
            // light), skin glistening wet. Reflects the glowing sea overhead (Fresnel), sharp
            // highlights from the light coming through the water, a thin water film sliding over
            // the body and beaded droplets that sparkle.
            half3 WetSkin(half3 col, half3 albedo, half3 n, half3 V, float3 pOS)
            {
                half3 Lw = normalize(half3(0.25h, 1.0h, 0.15h));          // light through the sea above
                half3 airLit = albedo * (half3(0.5h, 0.53h, 0.56h) + half3(1.0h, 0.97h, 0.92h) * saturate(dot(n, Lw) * 0.6h + 0.4h) * 0.8h);
                col = lerp(col, airLit, _Wet * 0.65h);
                half lum = dot(col, half3(0.299h, 0.587h, 0.114h));
                col = lerp(col, lerp(lum.xxx, col, 1.3h) * 0.9h, _Wet);    // wet = deeper, more saturated

                half nv = saturate(dot(n, V));
                half3 R = reflect(-V, n);
                half3 seaSky = lerp(half3(0.5h, 0.55h, 0.6h), half3(0.6h, 0.95h, 1.0h) * 1.35h, smoothstep(-0.15h, 0.6h, R.y));
                half invNv = 1.0h - nv;
                half invNv2 = invNv * invNv;
                half F = 0.04h + 0.96h * (invNv2 * invNv2 * invNv);
                col = lerp(col, seaSky, F * 0.7h * _Wet);

                half nh = max(dot(n, normalize(Lw + V)), 1e-4h);
                half nh2 = nh * nh;
                half nh4 = nh2 * nh2;
                col += half3(1.0h, 0.98h, 0.92h) * ((half)pow((float)nh, 220.0) * 2.2h + (half)pow((float)nh, 36.0) * 0.22h) * _Wet;

                float t = _Time.y;
                half film = (half)sin(pOS.z * 55.0 + t * 7.0 + sin(pOS.x * 70.0 + pOS.y * 60.0) * 2.5);
                col += smoothstep(0.93h, 1.0h, film) * (1.0h - nv * 0.6h) * 0.35h * _Wet * half3(0.85h, 0.95h, 1.0h);

                float3 g = pOS * 140.0;
                float3 cell = floor(g);
                half2 h = (half2)udf_hash22(cell.xy + cell.z * 7.13);
                half3 f = (half3)frac(g) - 0.5h - half3(h - 0.5h, h.x - h.y) * 0.4h;
                half drop = smoothstep(0.3h, 0.05h, length(f)) * step(0.8h, h.x);
                col += drop * (0.55h + 0.45h * (half)sin(t * 9.0 + (float)h.y * 40.0)) * (0.3h + nh4 * 1.6h) * _Wet;
                return col;
            }

            half4 frag (Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half3 albedo = tex.rgb * _BaseColor.rgb * lerp(half3(1.0h, 1.0h, 1.0h), i.color.rgb, _UseVertexColor);

                half3 n = (half3)normalize(i.normalWS);
                half3 tng = (half3)i.tangentWS.xyz;
                if (dot(tng, tng) > 1e-4h)
                {
                    half3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv), _BumpScale);
                    tng = normalize(tng - n * dot(tng, n));
                    half3 b = cross(n, tng) * (i.tangentWS.w > 0 ? 1.0h : -1.0h);
                    n = normalize(tng * nTS.x + b * nTS.y + n * nTS.z);
                }
                if (!front) n = -n;

                float3 camWS = GetCameraPositionWS();
                half3 V = (half3)normalize(camWS - i.positionWS);

                // in the sea the light comes through the surface below; in the aquarium from the lamp above
                half tankUp = _TankLit > 1.5h ? -1.0h : 1.0h;
                half3 col = _TankLit > 0.5h ? UDF_TankLighting(albedo, n, i.positionWS, _Smoothness, _Caustics, tankUp, V)
                                            : UDF_SeaLighting(albedo, n, i.positionWS, _Smoothness, _Caustics, V);
                // thin blades let light through: the shaded side still glows with the blade colour
                if (_Translucency > 0.001h)
                {
                    half3 L = _TankLit > 0.5h ? half3(0.0h, tankUp, 0.0h) : (half3)normalize(_UDF_SeaLightDir.xyz);
                    col += albedo * (half3)_UDF_SeaLightColor.rgb * _Translucency * saturate(-dot(n, L) + 0.2h) * 0.6h;
                }
                if (_RimLight > 0.001h)
                {
                    half rimBase = 1.0h - saturate(dot(n, V));
                    col += _RimLight * (rimBase * rimBase * rimBase) * half3(0.8h, 0.95h, 1.0h);
                }
                UNITY_BRANCH if (_Wet > 0.001h) col = WetSkin(col, albedo, n, V, i.positionOS);
                col = UDF_RoomTint(col, 0.85h);   // glow (rarity emission) is not dimmed by the room
                col += _Emission.rgb;
                col = UDF_ApplyWaterFog(col, i.positionWS, camWS);
                return half4(col, 1.0h);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
