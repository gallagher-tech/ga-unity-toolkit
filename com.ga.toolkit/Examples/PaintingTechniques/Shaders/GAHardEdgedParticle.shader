// Hard-edged unlit particle shader for the Graphic Look painting sample: a texture's alpha is cut at a
// threshold (no soft gradients), tinted by an HDR colour and the particle's vertex colour.
// Used on COZY's lightning trails (additive, very bright so only it blooms) and rain streaks
// (alpha-blended, nearly opaque). Set up by GraphicLook (Examples/PaintingTechniques).
Shader "GA/Examples/Hard Edged Particle"
{
    Properties
    {
        _BaseMap("Texture (alpha = shape)", 2D) = "white" {}
        [HDR] _BaseColor("Colour", Color) = (1, 1, 1, 1)
        _Cutoff("Edge cut", Range(0.01, 0.99)) = 0.5
        _Opacity("Opacity", Range(0, 1)) = 1
        _VertexAlpha("Particle alpha counts", Range(0, 1)) = 1
        // Premultiplied: One / OneMinusSrcAlpha = blended, One / One = additive.
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend("Src Blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend("Dst Blend", Float) = 10
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend [_SrcBlend] [_DstBlend]
        ZWrite Off
        Cull Off

        Pass
        {
            Name "Unlit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _BaseColor;
                float  _Cutoff;
                float  _Opacity;
                float  _VertexAlpha;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color      : COLOR;
                float2 uv         : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.color = input.color;
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                // Hard edge: the shape is either there or not; the particle's alpha fades it as a whole.
                half shape = step(_Cutoff, tex.a);
                if (shape <= 0.0h) discard;
                half3 col = tex.rgb * _BaseColor.rgb * input.color.rgb;
                half alpha = _Opacity * lerp(1.0h, input.color.a, _VertexAlpha) * _BaseColor.a;
                return half4(col * alpha, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
