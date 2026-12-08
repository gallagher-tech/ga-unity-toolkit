// Technique 5 - Anisotropic Kuwahara filter (Kyprianidis, Kang & Döllner, "Image and Video
// Abstraction by Anisotropic Kuwahara Filtering", 2009, with the polynomial sector weights of
// Kyprianidis et al. 2010 - the version popularised by Acerola).
//
//   0-2  directions: structure tensor -> blur -> stroke flow (bent to the wave crests on the sea)
//   3    the filter: an ellipse stretched along the forms is split into 8 sectors; each sector's
//        average colour is weighted by how uniform that sector is, so flat passages of paint form
//        and edges stay sharp. Then the shared finish.
// This is the "classic oil filter" - included for comparison (it tends to look abstract).
// Driven by GAToolkit.Rendering.PaintingTechniques.AnisotropicKuwaharaCamera.
Shader "Hidden/GA/PaintTechniques/AnisotropicKuwahara"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "../Common/GAPaintCommon.hlsl"

        float4 _GAT_Kuwahara;   // x = radius px, y = alpha (eccentricity), z = hardness, w = sharpness
        float4 _GAT_Kuwahara2;  // x = zero crossing (radians)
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
            Name "Kuwahara"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float4 flow = GAT_Flow(uv);
                float radius = _GAT_Kuwahara.x * GAT_PaintAmount(uv);
                float3 col = GAT_AnisotropicKuwahara(uv, _GAT_SourceSize.zw, flow, radius, _GAT_Kuwahara.y,
                                                     _GAT_Kuwahara.z, _GAT_Kuwahara.w, _GAT_Kuwahara2.x);

                return half4(GAT_ApplyFinish(col, uv), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
