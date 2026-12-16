// Dancing light from the ceiling sea projected onto the REAL walls (MR passthrough).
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
        _Floor ("Floor / furniture-top mode (uv = world xz, vertex red = metres below the water / 4)", Float) = 0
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
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "UDF_Underwater.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Intensity, _Falloff, _Scale, _Glow, _AlphaWrite, _Floor;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half depthBelow : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert (Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                o.depthBelow = v.color.r * 4.0;
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float t = _Time.y;
                UNITY_BRANCH if (_Floor > 0.5)   // uniform branch: derivatives inside are safe
                {
                    // the floor and furniture tops far below the sea: broad, soft, dim patches of light
                    float2 q = i.uv;
                    q += 0.09 * float2(sin(q.y * 7.0 + t * 1.3), sin(q.x * 6.0 - t * 1.1));
                    float2 dq = abs(ddx(q)) + abs(ddy(q));
                    float fc = smoothstep(0.2, 1.1, UDF_Caustics1(float3(q.x, 0, q.y), _Scale));
                    fc = lerp(0.2, fc, smoothstep(0.4, 0.12, max(dq.x, dq.y) * _Scale * 6.0));
                    float flum = fc * _Intensity * exp(-i.depthBelow / max(_Falloff, 0.01)) * _UDF_WaterOn;
                    half3 fcol = UDF_RoomTint(_Color.rgb * flum, 0.5);
                    return half4(fcol, saturate(flum * _AlphaWrite));
                }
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
                // anti-aliasing: walls are mostly seen at grazing angles, where the thin lines shimmer;
                // fade toward the mean brightness once a line is narrower than ~2 pixels
                half aaFade = (half)smoothstep(0.4, 0.12, fp * _Scale * 6.0);
                half c = 0.2h;
                UNITY_BRANCH if (aaFade > 0.001h)
                {
                    half rawC = (half)UDF_Caustics1(float3(p.x, 0.0, p.y), _Scale);   // one layer: walls cover a lot of screen
                    rawC = smoothstep(lerp(0.35h, 0.1h, sharp), lerp(1.3h, 0.9h, sharp), rawC);
                    c = lerp(0.2h, rawC, aaFade);
                }
                half glow = (half)_Glow * fade;
                half lum = (c * (half)_Intensity * (0.45h + 0.55h * sharp) + glow) * fade;
                return half4(UDF_RoomTint(_Color.rgb * lum, 0.5), saturate(lum * (half)_AlphaWrite));
            }
            ENDHLSL
        }
    }
    FallBack Off
}
