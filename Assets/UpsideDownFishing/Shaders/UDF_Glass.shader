// Aquarium glass panels. Nearly clear face-on, brighter and more reflective at grazing angles
// (fresnel), a fake room/window reflection streak from the reflected view direction, and a
// bright polished edge where uv approaches the panel border. Both sides are drawn.
Shader "UDF/Glass"
{
    Properties
    {
        _Tint ("Tint", Color) = (0.78, 0.95, 1, 1)
        _BaseAlpha ("Face-on Alpha", Range(0,1)) = 0.05
        _FresnelAlpha ("Grazing Alpha", Range(0,1)) = 0.45
        _EdgeWidth ("Edge Width (uv)", Range(0,0.2)) = 0.02
        _Streaks ("Reflection Streaks", Range(0,1)) = 0.35
        _Highlight ("Highlight (0..1)", Range(0,1)) = 0
        _HighlightColor ("Highlight Colour", Color) = (1, 0.82, 0.3, 1)
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+12" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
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
                half4 _Tint, _HighlightColor;
                half _BaseAlpha, _FresnelAlpha, _EdgeWidth, _Streaks, _Highlight;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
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
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                return o;
            }

            half4 frag (Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half3 n = (half3)normalize(i.normalWS) * (front ? 1.0h : -1.0h);
                half3 V = (half3)normalize(GetCameraPositionWS() - i.positionWS);
                half ndv = saturate(dot(n, V));
                half f1 = 1.0h - ndv;
                half f2 = f1 * f1;
                half fres = f2 * f2;

                // fake environment: two soft "window" streaks + brighter upper hemisphere
                half3 R = reflect(-V, n);
                half streak = smoothstep(0.08h, 0.0h, abs(frac(R.x * 1.3h + R.z * 0.7h + 0.15h) - 0.5h) - 0.32h)
                            + 0.6h * smoothstep(0.04h, 0.0h, abs(frac(R.x * 2.1h - R.z * 0.4h + 0.6h) - 0.5h) - 0.44h);
                streak *= saturate(R.y * 1.5h + 0.6h) * _Streaks;
                half sky = saturate(R.y * 0.5h + 0.5h);

                half2 uv = (half2)i.uv;
                half2 e = min(uv, 1.0h - uv);
                half edge = 1.0h - smoothstep(0.0h, _EdgeWidth, min(e.x, e.y));

                half3 col = _Tint.rgb * (0.7h + 0.3h * sky) + streak;
                half a = _BaseAlpha + _FresnelAlpha * fres + streak * 0.35h + edge * 0.55h;
                // highlight (fish over the tank): pulsing golden rim on the glass
                if (_Highlight > 0.001h)
                {
                    half pulse = 0.6h + 0.4h * (half)sin(_Time.y * 6.0);
                    col = lerp(col, _HighlightColor.rgb, _Highlight * (edge * 0.9h + 0.15h) * pulse);
                    a += _Highlight * (edge * 0.4h + 0.08h) * pulse;
                }
                return half4(col, saturate(a));
            }
            ENDHLSL
        }
    }
    FallBack Off
}
