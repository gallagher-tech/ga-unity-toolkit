// Graphic outline (screen-space): thick, hand-drawn black lines where depth or surface direction
// jumps (the ship against the sea, the sea against the sky, hull and sail edges), plus lines around
// the bright foam on wave crests. Then the shared (mild) finish.
//
// The water: Stylized Water 3 doesn't write depth or normals, so the sea is the flat plane at Sea
// Level (silhouettes against it outline correctly) and wave crests are found from their colour -
// where bright foam meets dark water.
// Driven by GAToolkit.Rendering.PaintingTechniques.GraphicOutlineCamera.
Shader "Hidden/GA/PaintTechniques/GraphicOutline"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "../Common/GAPaintCommon.hlsl"

        TEXTURE2D_X(_GAT_NormalsTex);
        float  _GAT_HasNormals;
        float4 _GAT_Outline;      // x = thickness px, y = opacity, z = wobble px, w = thickness variation
        float4 _GAT_OutlineEdge;  // x = depth threshold, y = normal threshold, z = crest threshold, w = crest strength
        float4 _GAT_OutlineFade;  // x = fade start m, y = fade end m, z = horizon line (0/1)
        float4 _GAT_OutlineColor;
        ENDHLSL

        Pass
        {
            Name "Outline"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            struct GATSample
            {
                float logDistance;
                float3 normal;
                float lum;
                float isSea;
                float isSky;
            };

            GATSample GAT_SampleAt(float2 uv)
            {
                GATSample o;
                GATSurface s = GAT_GetSurface(uv);
                o.logDistance = log2(1.0 + s.distance);
                o.isSea = s.isSea;
                o.isSky = s.isSky;
                if (s.isSea > 0.5) o.normal = float3(0.0, 1.0, 0.0);
                else if (s.isSky > 0.5 || _GAT_HasNormals < 0.5) o.normal = float3(0.0, 0.0, 0.0);
                else
                {
                    float3 n = SAMPLE_TEXTURE2D_X_LOD(_GAT_NormalsTex, sampler_PointClamp, uv, 0).xyz;
                    o.normal = dot(n, n) > 1e-4 ? normalize(n) : float3(0.0, 0.0, 0.0);
                }
                o.lum = dot(GAT_Compress(GAT_Source(uv)), GAT_LUMA);
                return o;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 px = uv * _GAT_SourceSize.xy;
                float3 col = GAT_Source(uv);

                // Hand-drawn: the line wobbles a little and swells and thins along its length.
                float2 wobble = (float2(GAT_Noise(px / 23.0), GAT_Noise(px / 23.0 + 17.0)) - 0.5) * 2.0 * _GAT_Outline.z;
                float thickness = _GAT_Outline.x * (1.0 + (GAT_Noise(px / 41.0 + 5.0) - 0.5) * 2.0 * _GAT_Outline.w);
                float2 suv = uv + wobble * _GAT_SourceSize.zw;

                GATSample c = GAT_SampleAt(suv);
                float depthEdge = 0.0;
                float normalEdge = 0.0;
                float crestEdge = 0.0;

                [unroll]
                for (int i = 0; i < 8; i++)
                {
                    float angle = (float)i * 0.78539816;
                    float2 o = float2(cos(angle), sin(angle)) * thickness * _GAT_SourceSize.zw;
                    GATSample n = GAT_SampleAt(suv + o);

                    float dd = abs(n.logDistance - c.logDistance);
                    // Sea meets sky = the horizon: optional.
                    bool horizon = (c.isSea + n.isSky > 1.5) || (c.isSky + n.isSea > 1.5);
                    if (!horizon || _GAT_OutlineFade.z > 0.5) depthEdge = max(depthEdge, dd);

                    if (dot(c.normal, c.normal) > 0.5 && dot(n.normal, n.normal) > 0.5)
                        normalEdge = max(normalEdge, 1.0 - dot(c.normal, n.normal));

                    if (c.isSea > 0.5 && n.isSea > 0.5)
                        crestEdge = max(crestEdge, abs(n.lum - c.lum));
                }

                float ink = 0.0;
                ink = max(ink, smoothstep(_GAT_OutlineEdge.x, _GAT_OutlineEdge.x * 1.5, depthEdge));
                ink = max(ink, smoothstep(_GAT_OutlineEdge.y, _GAT_OutlineEdge.y * 1.5, normalEdge));
                ink = max(ink, smoothstep(_GAT_OutlineEdge.z, _GAT_OutlineEdge.z * 1.5, crestEdge) * _GAT_OutlineEdge.w);

                // Lines thin out into the distance (and vanish on the sky).
                GATSurface s = GAT_GetSurface(uv);
                float fade = 1.0 - smoothstep(_GAT_OutlineFade.x, _GAT_OutlineFade.y, s.distance);
                fade = s.isSky > 0.5 ? 0.0 : fade;
                // The near side of a silhouette owns the line, so sky-side pixels next to the sea still draw it.
                ink *= max(fade, depthEdge > _GAT_OutlineEdge.x ? 0.6 : 0.0);

                col = lerp(col, _GAT_OutlineColor.rgb, saturate(ink * _GAT_Outline.y));
                return half4(GAT_ApplyFinish(col, uv), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
