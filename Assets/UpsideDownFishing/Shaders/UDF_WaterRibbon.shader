// A stream of water trailing a fish that leaps out of the sea (camera-facing ribbon).
// uv.x runs along the ribbon (0 = the hole in the surface, 1 = the fish's tail), uv.y across it.
// Reads as a clear tube of water: faint aqua body, bright refracting edges, a specular
// highlight line and streaks flowing along it. Vertex alpha fades / breaks it up.
Shader "UDF/WaterRibbon"
{
    Properties
    {
        _BaseColor ("Water Tint", Color) = (0.55, 0.9, 1, 1)
        _Flow ("Flow Speed", Float) = 9
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+10" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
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

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float _Flow;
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

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float t = _Time.y * _Flow;
                half across = abs((half)i.uv.y - 0.5h) * 2.0h;                       // 0 centre .. 1 edge
                // wobbly edge so it doesn't look like a flat strip
                half wob = (half)sin(i.uv.x * 23.0 - t * 0.9) * 0.08h + (half)sin(i.uv.x * 57.0 + t * 1.3) * 0.04h;
                across = saturate(across + wob);
                half body = 1.0h - smoothstep(0.82h, 1.0h, across);
                half edge = smoothstep(0.5h, 0.88h, across) * body;
                half flow = (half)sin(i.uv.x * 40.0 - t + sin(i.uv.y * 8.0 + t * 0.2) * 1.6) * 0.5h + 0.5h;
                half streak = smoothstep(0.78h, 1.0h, flow) * (1.0h - across) * body;
                half hl = smoothstep(0.1h, 0.0h, abs((half)i.uv.y - 0.33h)) * (0.55h + 0.45h * (half)sin(i.uv.x * 18.0 - t * 0.7)) * body;
                // thins out toward the surface end and at the tail
                half ends = smoothstep(0.0h, 0.12h, (half)i.uv.x) * smoothstep(1.0h, 0.9h, (half)i.uv.x);

                half3 col = _BaseColor.rgb * 0.75h + edge * 0.6h + streak * 0.5h + hl * 1.1h;
                half a = (body * 0.14h + edge * 0.5h + streak * 0.35h + hl * 0.65h) * ends * i.color.a * _BaseColor.a;
                return half4(saturate(col), saturate(a));
            }
            ENDHLSL
        }
    }
    FallBack Off
}
