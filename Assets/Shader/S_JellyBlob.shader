Shader "Jelly/Blob"
{
    Properties
    {
        _CenterColor ("Center Color", Color) = (0.94, 0.89, 0.93, 0.9)
        _RimColor    ("Rim Color",    Color) = (0.81, 0.55, 0.93, 0.9)
        _GlowColor   ("Inner Glow",   Color) = (0.78, 0.40, 0.96, 1)
        _OutlineColor("Outline",      Color) = (0.79, 0.36, 1.0, 1)
        _GradPower   ("Gradient Power", Range(0.5, 4)) = 1.6
        _GlowWidth   ("Glow Width",   Range(0.05, 0.8)) = 0.4
        _GlowStrength("Glow Strength",Range(0, 2)) = 0.8
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Name "Unlit"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _CenterColor, _RimColor, _GlowColor, _OutlineColor;
                half _GradPower, _GlowWidth, _GlowStrength;
            CBUFFER_END

            struct Attributes { float4 pos : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings   { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes i)
            {
                Varyings o;
                o.pos = TransformObjectToHClip(i.pos.xyz);
                o.uv = i.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // uv.y > 0.5 -> outline strip
                if (i.uv.y > 0.5) return _OutlineColor;

                half t = saturate(i.uv.x);                       // 0 center -> 1 rim
                half4 c = lerp(_CenterColor, _RimColor, pow(t, _GradPower));
                half g = smoothstep(1.0 - _GlowWidth, 1.0, t);   // inner glow near the edge
                c.rgb = lerp(c.rgb, _GlowColor.rgb, g * _GlowStrength);
                return c;
            }
            ENDHLSL
        }
    }
}
