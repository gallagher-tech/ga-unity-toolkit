// Technique 1 - Flow-based oil paint filtering (after Semmo, Limberger, Kyprianidis & Döllner,
// "Image Stylization by Oil Paint Filtering using Color Palettes", 2015/16).
//
//   0-2  directions: structure tensor -> blur -> stroke flow (bent to the wave crests on the sea)
//   3    smooth ACROSS the forms, edge-preserving (cleans noise without blurring contours)
//   4    smooth ALONG the forms by following the flow lines (line integral convolution), pull the
//        colours towards a painter's palette and a few value steps, and grow a paint-thickness
//        field from noise smeared along the same flow lines (brush streaks)
//   5    light that paint surface from the scene's sun (relief + oily sheen), then the shared finish
// Driven by GAToolkit.Rendering.PaintingTechniques.FlowOilPaintCamera.
Shader "Hidden/GA/PaintTechniques/FlowOilPaint"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "../Common/GAPaintCommon.hlsl"

        float4 _GAT_Oil;          // x = stroke length px, y = across smoothing px, z = streak size px, w = streak amount
        float4 _GAT_OilLight;     // x = relief, y = sheen
        float4 _GAT_PaletteInfo;  // x = count, y = strength, z = value levels (0 = off), w = level softness
        float4 _GAT_Palette[8];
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
            Name "SmoothAcross"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 dir = GAT_Flow(uv).xy;
                float2 across = float2(-dir.y, dir.x) * _GAT_SourceSize.zw;
                float radius = _GAT_Oil.y * GAT_PaintAmount(uv);
                float3 centre = GAT_Source(uv);
                float3 centreC = GAT_Compress(centre);
                float3 sum = centre;
                float weight = 1.0;
                [unroll]
                for (int i = 1; i <= 5; i++)
                {
                    float x = (float)i * radius / 5.0;
                    float spatial = exp(-(float)(i * i) / 12.0);
                    float3 a = GAT_Source(uv + across * x);
                    float3 b = GAT_Source(uv - across * x);
                    float3 da = GAT_Compress(a) - centreC;
                    float3 db = GAT_Compress(b) - centreC;
                    float wa = spatial * exp(-dot(da, da) * 50.0);
                    float wb = spatial * exp(-dot(db, db) * 50.0);
                    sum += a * wa + b * wb;
                    weight += wa + wb;
                }
                return half4(sum / weight, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "FlowPaint"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float GAT_Streak(float2 uv)
            {
                return GAT_Noise(uv * _GAT_SourceSize.xy / max(1.0, _GAT_Oil.z));
            }

            // Keep the brightness, pull the hue/chroma towards the nearest palette colour.
            float3 GAT_ToPalette(float3 col)
            {
                int count = (int)_GAT_PaletteInfo.x;
                if (count <= 0 || _GAT_PaletteInfo.y <= 0.0) return col;
                float lum = max(dot(col, GAT_LUMA), 1e-4);
                float3 hue = col / lum;
                float best = 1e9;
                float3 bestHue = hue;
                [loop]
                for (int i = 0; i < count; i++)
                {
                    float3 p = GAT_Hue(_GAT_Palette[i].rgb);
                    float3 d = p - hue;
                    float dist = dot(d, d);
                    if (dist < best) { best = dist; bestHue = p; }
                }
                return lerp(col, lum * bestHue, _GAT_PaletteInfo.y);
            }

            // A few soft value steps, like a painter mixing a limited set of tones.
            float3 GAT_ValueSteps(float3 col)
            {
                float levels = _GAT_PaletteInfo.z;
                if (levels < 1.5) return col;
                float lum = dot(col, GAT_LUMA);
                float l = lum / (1.0 + lum);
                float x = l * levels;
                float soft = max(0.01, _GAT_PaletteInfo.w * 0.5);
                float stepped = (floor(x) + smoothstep(0.5 - soft, 0.5 + soft, frac(x))) / levels;
                stepped = min(stepped, 0.999);
                float target = stepped / (1.0 - stepped);
                return col * (target / max(lum, 1e-4));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float amount = GAT_PaintAmount(uv);
                float lengthPx = _GAT_Oil.x * amount;
                float stepPx = lengthPx / 10.0;

                float3 col = GAT_Source(uv);
                float3 sum = col;
                float weight = 1.0;
                float streak = GAT_Streak(uv);
                float streakSum = streak;

                // Follow the flow line both ways (re-reading the direction each step so strokes curve).
                [unroll]
                for (int side = 0; side < 2; side++)
                {
                    float2 p = uv;
                    float2 d = GAT_Flow(uv).xy * (side == 0 ? 1.0 : -1.0);
                    [unroll]
                    for (int i = 1; i <= 10; i++)
                    {
                        p += d * stepPx * _GAT_SourceSize.zw;
                        float2 nd = GAT_Flow(p).xy;
                        d = dot(nd, d) < 0.0 ? -nd : nd;
                        float w = exp(-(float)(i * i) / 40.0);
                        sum += GAT_Source(p) * w;
                        streakSum += GAT_Streak(p) * w;
                        weight += w;
                    }
                }
                col = sum / weight;
                streak = streakSum / weight;

                col = GAT_ValueSteps(col);
                col = GAT_ToPalette(col);

                // Paint thickness: the smeared noise gives bristle streaks; lights are laid on thicker.
                float lumC = dot(GAT_Compress(col), GAT_LUMA);
                float height = ((streak - 0.5) * 2.5 * _GAT_Oil.w + 0.5) * (0.6 + 0.8 * lumC) * amount;
                return half4(col, height);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Composite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 t = _GAT_SourceSize.zw;
                float4 c = GAT_Source4(uv);
                float hl = GAT_Source4(uv - float2(t.x, 0.0)).a;
                float hr = GAT_Source4(uv + float2(t.x, 0.0)).a;
                float hd = GAT_Source4(uv - float2(0.0, t.y)).a;
                float hu = GAT_Source4(uv + float2(0.0, t.y)).a;
                float2 slope = float2(hr - hl, hu - hd) * 0.5;
                float3 col = GAT_LightPaint(c.rgb, slope, _GAT_OilLight.x * 4.0, _GAT_OilLight.y);
                return half4(GAT_ApplyFinish(col, uv), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
