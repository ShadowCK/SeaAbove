// Unlit, alpha-blended colour (vertex colour * tint). Used for particles, fishing line,
// bubbles, UI bars and glow halos.
Shader "UDF/Glow"
{
    Properties
    {
        _BaseColor ("Tint", Color) = (1,1,1,1)
        _Soft ("Round Soft Particle", Range(0,1)) = 0
        _Star ("Star Glint Particle", Range(0,1)) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest (8 = Always, for HUD)", Float) = 4
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+20" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest [_ZTest]
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half _Soft, _Star;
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
                o.color = v.color * _BaseColor;
                return o;
            }

            half4 frag (Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                half4 c = i.color;
                if (_Soft > 0.0h)
                {
                    half d = length((half2)i.uv - 0.5h) * 2.0h;
                    // bubble: bright rim + soft centre
                    half a = smoothstep(1.0h, 0.8h, d) * (0.35h + 0.65h * smoothstep(0.5h, 0.95h, d));
                    c.a *= lerp(1.0h, a, _Soft);
                }
                if (_Star > 0.0h)
                {
                    // four-point glint: bright core + thin cross rays (sparkling droplets)
                    half2 p = ((half2)i.uv - 0.5h) * 2.0h;
                    half core = smoothstep(0.32h, 0.0h, length(p));
                    half2 ap = abs(p);
                    half rays = smoothstep(0.08h, 0.0h, ap.x) * smoothstep(1.0h, 0.0h, ap.y)
                              + smoothstep(0.08h, 0.0h, ap.y) * smoothstep(1.0h, 0.0h, ap.x);
                    c.a *= lerp(1.0h, saturate(core + rays * 0.85h), _Star);
                }
                return c;
            }
            ENDHLSL
        }
    }
    FallBack Off
}
