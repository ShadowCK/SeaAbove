// A water drop sitting on the headset's "visor" (head-locked quad, drawn on top of everything).
// The drop sits at the bottom of the quad; the rest of the quad holds the wet trail it leaves
// while sliding down. Vertex colour: r = fraction of the quad height the drop takes,
// g = 1 when there is a trail, a = fade.
// Teardrop shaped: a round bottom tapering to a point at the top (where the trail continues).
// Looks like a lens of water: a tinted body, a dark refracting edge, a bright caustic crescent
// at the bottom, and a sharp specular highlight at the top-left.
// Alpha is written as well (One OneMinusSrcAlpha) so the drops survive the passthrough
// composition, which uses the eye buffer's alpha.
Shader "UDF/LensDrop"
{
    Properties
    {
        _Tint ("Water Tint", Color) = (0.75, 0.95, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+100" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert (Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                ZERO_INITIALIZE(Varyings, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            // Signed distance to a teardrop: circle of radius 1 at the origin joined by tangent lines to
            // a small round tip (radius r2 = 0.08) at height h = 1.9 (an "uneven capsule").
            // Precomputed constants: b = (1 - 0.08) / 1.9 = 0.48421053, a = sqrt(1 - b^2) = 0.87495152, a*h = 1.6624079.
            half sdTeardropConst(half2 p)
            {
                p.x = abs(p.x);
                const half b = 0.48421053h;
                const half a = 0.87495152h;
                half k = dot(p, half2(-b, a));
                if (k < 0.0h) return length(p) - 1.0h;
                if (k > 1.6624079h) return length(p - half2(0.0h, 1.9h)) - 0.08h;
                return dot(p, half2(a, b)) - 1.0h;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half dr = max(i.color.r, 0.05h);
                // drop: a teardrop filling the bottom dr of the quad. Units: the round part has radius 1,
                // the bottom sits at y = -1, the tip at y = 1.9 (+0.08 rounding); 3.05 units over dr.
                half2 p = half2(((half)i.uv.x - 0.5h) * 2.173913h, (half)i.uv.y / dr * 3.05h - 1.0h);
                half d = 1.0h + sdTeardropConst(p);   // 1 on the outline, like length(p) for a circle
                half body = smoothstep(1.0h, 0.88h, d);
                half edge = smoothstep(0.5h, 0.95h, d) * body;                                        // refracting rim
                half crescent = smoothstep(0.2h, 0.9h, -p.y) * smoothstep(0.4h, 0.85h, d) * body;     // light focused at the bottom
                half hl = smoothstep(0.26h, 0.07h, length(p - half2(-0.28h, 0.42h)));                 // specular
                half hl2 = smoothstep(0.12h, 0.03h, length(p - half2(0.3h, -0.35h))) * 0.6h;

                // trail: a thin wet streak above the drop, narrowing and fading toward where it started
                half trail = 0.0h;
                half trailEdge = 0.0h;
                if (i.color.g > 0.001h)
                {
                    half start = dr * 0.86h;   // from inside the tip up
                    half invSpan = 1.0h / max(1.0h - start, 1e-3h);
                    half above = saturate(((half)i.uv.y - start) * invSpan);
                    half tw = lerp(0.11h, 0.05h, above);
                    half dx = abs((half)i.uv.x - 0.5h);
                    half trailBody = smoothstep(tw, tw * 0.5h, dx);
                    trailEdge = smoothstep(tw * 0.35h, tw * 0.75h, dx) * trailBody;
                    trail = trailBody * (1.0h - above * 0.85h) * smoothstep(start, start + 0.12h * (1.0h - start), (half)i.uv.y) * i.color.g;
                }

                half3 col = lerp(half3(0.05h, 0.12h, 0.16h), _Tint.rgb, 0.45h + 0.55h * (1.0h - edge));
                col = lerp(col, half3(1.0h, 1.0h, 1.0h), saturate(crescent * 0.85h + hl + hl2 + trailEdge * trail * 0.6h));
                half a = body * 0.16h + edge * 0.55h + crescent * 0.5h + hl + hl2 * 0.85h
                       + trail * (0.12h + trailEdge * 0.25h);
                return half4(col, saturate(a) * i.color.a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
