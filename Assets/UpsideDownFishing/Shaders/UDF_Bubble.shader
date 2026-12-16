// Soap-film / air bubble billboard for particles: thin bright rim with a hint of
// iridescence, two specular highlights, almost clear centre. Premultiplied alpha.
Shader "UDF/Bubble"
{
    Properties
    {
        _Tint ("Tint", Color) = (0.9,1,1,1)
        _Iridescence ("Iridescence", Range(0,1)) = 0.35
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+20" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint;
                half _Iridescence;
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
                half2 q = (half2)i.uv * 2.0h - 1.0h;
                half rSq = dot(q, q);
                if (rSq > 1.0h) return 0;
                half r = sqrt(rSq);
                half rim = smoothstep(0.62h, 0.97h, r) * (1.0h - smoothstep(0.97h, 1.0h, r));
                half spot = smoothstep(0.26h, 0.0h, length(q - half2(-0.36h, 0.4h)));
                half spot2 = smoothstep(0.12h, 0.0h, length(q - half2(0.32h, -0.38h))) * 0.45h;
                half3 irid = 0.55h + 0.45h * (half3)cos(6.2831 * ((float)r * 1.4 + (float)q.x * 0.3 + float3(0.0, 0.33, 0.67) + _Time.y * 0.05));
                half3 rimCol = lerp(_Tint.rgb, irid, _Iridescence);
                half a = saturate(rim * 0.65h + spot * 0.9h + spot2 + 0.04h);
                half3 col = rimCol * (rim * 0.85h) + (spot + spot2) + _Tint.rgb * 0.03h;
                return half4(col, a) * i.color.a * half4(i.color.rgb, 1.0h);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
