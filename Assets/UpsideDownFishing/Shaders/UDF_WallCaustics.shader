// Dancing light from the ceiling sea over the room in MR passthrough.
// We cannot relight the real room, but we can add light over it: additive caustic network,
// brightest just under the water and fading with distance below it.
// uv.x = metres along the wall, uv.y = metres below the water surface.
// Writes alpha as well as colour so it reads correctly whether the passthrough compositor
// treats the eye buffer as premultiplied or straight alpha.
Shader "UDF/WallCaustics"
{
    Properties
    {
        _Color ("Light Colour", Color) = (0.72,0.95,1,1)
        _Intensity ("Intensity", Float) = 0.6
        _Falloff ("Falloff (m)", Float) = 0.45
        _Scale ("Pattern Scale", Float) = 3.2
        _Glow ("Soft Glow Band", Float) = 0.08
        _AlphaWrite ("Alpha Contribution", Range(0,1)) = 0.5
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+5" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One One, One One
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _FLOOR_SPOT _SEA_SHAFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "UDF_Underwater.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Intensity, _Falloff, _Scale, _Glow, _AlphaWrite;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                #if defined(_SEA_SHAFT) || defined(_FLOOR_SPOT)
                    half4 color : COLOR;
                #endif
                #if !defined(_SEA_SHAFT)
                    float2 uv : TEXCOORD0;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                #if defined(_SEA_SHAFT)
                    half weight : TEXCOORD0;
                #else
                    float2 uv : TEXCOORD0;
                #endif
                #if defined(_FLOOR_SPOT)
                    float2 floorXZ : TEXCOORD1;
                    half spotStrength : TEXCOORD2;
                #endif
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert (Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                #if defined(_SEA_SHAFT)
                    o.weight = v.color.a;
                #else
                    o.uv = v.uv;
                #endif
                #if defined(_FLOOR_SPOT)
                    o.floorXZ = TransformObjectToWorld(v.positionOS.xyz).xz;
                    o.spotStrength = v.color.a;
                #endif
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                #if defined(_SEA_SHAFT)
                    half light = i.weight * _Color.a * _UDF_WaterOn;
                    return half4(_Color.rgb * light, saturate(light * (half)_AlphaWrite));
                #elif defined(_FLOOR_SPOT)
                    half weight = 1.0h - smoothstep(0.05h, 1.0h, (half)dot(i.uv, i.uv));
                    half pattern = saturate(UDF_Caustics(float3(i.floorXZ.x, 0.0, i.floorXZ.y), _Scale));
                    half light = weight * i.spotStrength * (_Glow + pattern * _Intensity) * _UDF_WaterOn;
                    return half4(_Color.rgb * light, saturate(light * (half)_AlphaWrite));
                #else
                float t = _Time.y;
                float d = max(i.uv.y, 0.0);
                // wobbling, rounded light patches (not hard Voronoi lines): the network is
                // domain-warped and softened, crisp right under the water, diffuse lower down
                float2 p = float2(i.uv.x, d * 0.7);
                p += 0.09 * float2(sin(p.y * 7.0 + t * 1.3), sin(p.x * 6.0 - t * 1.1));
                // compute screen-space derivatives BEFORE any divergent branch (2x2 quad safety)
                float2 duv = abs(ddx(p)) + abs(ddy(p));
                float fp = max(duv.x, duv.y);

                half fade = (half)(exp(-d / max(_Falloff, 0.01)) * smoothstep(0.0, 0.05, d) * _UDF_WaterOn);
                if (fade <= 0.002h) return 0;

                half sharp = (half)exp(-d * 4.0);
                half aaFade = (half)smoothstep(0.4, 0.12, fp * _Scale * 6.0);
                half c = 0.2h;
                UNITY_BRANCH if (aaFade > 0.001h)
                {
                    half rawC = UDF_Caustics(float3(p.x, 0.0, p.y), _Scale);
                    rawC = smoothstep(lerp(0.35h, 0.1h, sharp), lerp(1.3h, 0.9h, sharp), rawC);
                    c = lerp(0.2h, rawC, aaFade);
                }
                half glow = (half)_Glow * fade;
                half lum = (c * (half)_Intensity * (0.45h + 0.55h * sharp) + glow) * fade;
                return half4(_Color.rgb * lum, saturate(lum * (half)_AlphaWrite));
                #endif
            }
            ENDHLSL
        }
    }
    FallBack Off
}
