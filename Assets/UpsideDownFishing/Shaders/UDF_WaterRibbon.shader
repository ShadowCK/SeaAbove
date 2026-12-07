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
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                float t = _Time.y * _Flow;
                float across = abs(i.uv.y - 0.5) * 2.0;                       // 0 centre .. 1 edge
                // wobbly edge so it doesn't look like a flat strip
                float wob = sin(i.uv.x * 23.0 - t * 0.9) * 0.08 + sin(i.uv.x * 57.0 + t * 1.3) * 0.04;
                across = saturate(across + wob);
                float body = 1.0 - smoothstep(0.82, 1.0, across);
                float edge = smoothstep(0.5, 0.88, across) * body;
                float flow = sin(i.uv.x * 40.0 - t + sin(i.uv.y * 8.0 + t * 0.2) * 1.6) * 0.5 + 0.5;
                float streak = smoothstep(0.78, 1.0, flow) * (1.0 - across) * body;
                float hl = smoothstep(0.1, 0.0, abs(i.uv.y - 0.33)) * (0.55 + 0.45 * sin(i.uv.x * 18.0 - t * 0.7)) * body;
                // thins out toward the surface end and at the tail
                float ends = smoothstep(0.0, 0.12, i.uv.x) * smoothstep(1.0, 0.9, i.uv.x);

                half3 col = _BaseColor.rgb * 0.75 + edge * 0.6 + streak * 0.5 + hl * 1.1;
                half a = (body * 0.14 + edge * 0.5 + streak * 0.35 + hl * 0.65) * ends * i.color.a * _BaseColor.a;
                return half4(saturate(col), saturate(a));
            }
            ENDHLSL
        }
    }
    FallBack Off
}
