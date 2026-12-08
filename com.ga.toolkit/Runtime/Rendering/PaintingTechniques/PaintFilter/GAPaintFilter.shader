// Paint Filter - a real-time take on Simon Zhang's Blender "Paint Filter" compositor setup:
//   Diamond Sharpen (light) -> anisotropic Kuwahara (small) + anisotropic Kuwahara (large), mixed
//   -> Diamond Sharpen (strong; gives each paint shape a crisp, dried-paint edge).
// Tuned less impressionist by default, and the WATER IS LEFT OUT (or only lightly painted) so it
// can stay photorealistic while sky, ships and shore are painted.
//
//   0-2  directions: structure tensor -> blur ("uniformity") -> flow (+ anisotropy)
//   3    light diamond sharpen (keeps more of the render's detail through the filter)
//   4    anisotropic Kuwahara (run twice: small at full resolution, large at half resolution)
//   5    mix the two, strong diamond sharpen, keep the water as rendered, shared finish
// Driven by GAToolkit.Rendering.PaintingTechniques.PaintFilterCamera.
Shader "Hidden/GA/PaintTechniques/PaintFilter"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "../Common/GAPaintCommon.hlsl"

        TEXTURE2D_X(_GAT_SmallTex);
        TEXTURE2D_X(_GAT_LargeTex);
        float4 _GAT_PassTexel;    // xy = texel of the texture this pass samples
        float4 _GAT_Kuwahara;     // x = radius (texels), y = alpha (eccentricity), z = hardness, w = sharpness
        float4 _GAT_Kuwahara2;    // x = zero crossing
        float4 _GAT_Sharpen;      // x = pre sharpen, y = post sharpen
        float4 _GAT_PaintMix;     // x = large mix, y = water paint (0 = water untouched), z = horizon lift
        float4 _GAT_PaintMix2;    // x = overall paint amount

        // 1 where this pixel shows the sea (incl. wave crests poking above the horizon line).
        float GAT_SeaMask(float2 uv)
        {
            if (_GAT_Sea.x < 0.5) return 0.0;
            GATSurface s = GAT_GetSurface(uv);
            if (s.isSea > 0.5) return 1.0;
            if (s.isSky > 0.5)
            {
                float3 dir = normalize(s.positionWS - _WorldSpaceCameraPos);
                return dir.y < _GAT_PaintMix.z ? 1.0 : 0.0;
            }
            return 0.0;
        }

        float3 GAT_DiamondSharpen(float3 c, float3 n, float3 s, float3 e, float3 w, float amount)
        {
            float3 sharp = 5.0 * c - (n + s + e + w);
            return max(lerp(c, sharp, amount), 0.0);
        }
        ENDHLSL

        Pass
        {
            Name "Tensor"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment GAT_FragTensor
            ENDHLSL
        }
        Pass
        {
            Name "Blur"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment GAT_FragBlur
            ENDHLSL
        }
        Pass
        {
            Name "Flow"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment GAT_FragFlow
            ENDHLSL
        }

        Pass
        {
            Name "PreSharpen"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 t = _GAT_PassTexel.xy;
                float3 c = GAT_Source(uv);
                float3 col = GAT_DiamondSharpen(c, GAT_Source(uv + float2(0.0, t.y)), GAT_Source(uv - float2(0.0, t.y)),
                                                GAT_Source(uv + float2(t.x, 0.0)), GAT_Source(uv - float2(t.x, 0.0)), _GAT_Sharpen.x);
                return half4(col, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Kuwahara"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                // Water that isn't painted needs no filtering.
                if (_GAT_PaintMix.y <= 0.0 && GAT_SeaMask(uv) > 0.5) return half4(GAT_Source(uv), 1.0);

                float4 flow = GAT_Flow(uv);
                float radius = _GAT_Kuwahara.x * GAT_PaintAmount(uv);
                float3 col = GAT_AnisotropicKuwahara(uv, _GAT_PassTexel.xy, flow, radius, _GAT_Kuwahara.y,
                                                     _GAT_Kuwahara.z, _GAT_Kuwahara.w, _GAT_Kuwahara2.x);
                return half4(col, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Composite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float3 GAT_Mixed(float2 uv)
            {
                float3 small = SAMPLE_TEXTURE2D_X_LOD(_GAT_SmallTex, sampler_LinearClamp, uv, 0).rgb;
                float3 large = SAMPLE_TEXTURE2D_X_LOD(_GAT_LargeTex, sampler_LinearClamp, uv, 0).rgb;
                return lerp(small, large, _GAT_PaintMix.x);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 t = _GAT_SourceSize.zw;
                float3 original = GAT_Source(uv);   // the blit source is the plain render

                // The strong sharpen after the Kuwahara: crisp, slightly raised edges on every paint
                // shape - what makes it read as dried oil paint rather than a soft CG blur.
                float3 painted = GAT_DiamondSharpen(GAT_Mixed(uv), GAT_Mixed(uv + float2(0.0, t.y)), GAT_Mixed(uv - float2(0.0, t.y)),
                                                    GAT_Mixed(uv + float2(t.x, 0.0)), GAT_Mixed(uv - float2(t.x, 0.0)), _GAT_Sharpen.y);
                painted = lerp(original, painted, _GAT_PaintMix2.x);

                // Keep the water as rendered (photorealistic), or only lightly painted.
                float sea = GAT_SeaMask(uv);
                float3 col = lerp(painted, lerp(original, painted, _GAT_PaintMix.y), sea);
                return half4(GAT_ApplyFinish(col, uv), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
