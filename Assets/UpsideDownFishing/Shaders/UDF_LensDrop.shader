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
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            // Signed distance to a teardrop: circle of radius 1 at the origin joined by tangent lines to
            // a small round tip (radius r2) at height h (an "uneven capsule").
            float sdTeardrop(float2 p, float h, float r2)
            {
                p.x = abs(p.x);
                float b = (1.0 - r2) / h;
                float a = sqrt(1.0 - b * b);
                float k = dot(p, float2(-b, a));
                if (k < 0.0) return length(p) - 1.0;
                if (k > a * h) return length(p - float2(0.0, h)) - r2;
                return dot(p, float2(a, b)) - 1.0;
            }

            half4 frag (Varyings i) : SV_Target
            {
                float dr = max(i.color.r, 0.05);
                // drop: a teardrop filling the bottom dr of the quad. Units: the round part has radius 1,
                // the bottom sits at y = -1, the tip at y = 1.9 (+0.08 rounding); 3.05 units over dr.
                float2 p = float2((i.uv.x - 0.5) / 0.46, i.uv.y / dr * 3.05 - 1.0);
                float d = 1.0 + sdTeardrop(p, 1.9, 0.08);   // 1 on the outline, like length(p) for a circle
                half body = smoothstep(1.0, 0.88, d);
                half edge = smoothstep(0.5, 0.95, d) * body;                                        // refracting rim
                half crescent = smoothstep(0.2, 0.9, -p.y) * smoothstep(0.4, 0.85, d) * body;      // light focused at the bottom
                half hl = smoothstep(0.26, 0.07, length(p - float2(-0.28, 0.42)));                  // specular
                half hl2 = smoothstep(0.12, 0.03, length(p - float2(0.3, -0.35))) * 0.6;

                // trail: a thin wet streak above the drop, narrowing and fading toward where it started
                float start = dr * 0.86;   // from inside the tip up
                float above = saturate((i.uv.y - start) / max(1.0 - start, 1e-3));
                float tw = lerp(0.11, 0.05, above);
                float dx = abs(i.uv.x - 0.5);
                half trailBody = smoothstep(tw, tw * 0.5, dx);
                half trailEdge = smoothstep(tw * 0.35, tw * 0.75, dx) * trailBody;
                half trail = trailBody * (1.0 - above * 0.85) * smoothstep(start, start + 0.12 * (1.0 - start), i.uv.y) * i.color.g;

                half3 col = lerp(half3(0.05, 0.12, 0.16), _Tint.rgb, 0.45 + 0.55 * (1.0 - edge));
                col = lerp(col, half3(1, 1, 1), saturate(crescent * 0.85 + hl + hl2 + trailEdge * trail * 0.6));
                half a = body * 0.16 + edge * 0.55 + crescent * 0.5 + hl * 1.0 + hl2 * 0.85
                       + trail * (0.12 + trailEdge * 0.25);
                return half4(col, saturate(a) * i.color.a);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
