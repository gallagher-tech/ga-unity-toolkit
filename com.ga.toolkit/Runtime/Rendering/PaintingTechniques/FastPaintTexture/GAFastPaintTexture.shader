// Technique 2 - Stroke-based painting with a lit paint surface (after Hertzmann, "Painterly
// Rendering with Curved Brush Strokes of Multiple Sizes", 1998, and "Fast Paint Texture", 2002).
//
//   0-2  directions: structure tensor -> blur -> stroke flow (bent to the wave crests on the sea)
//   3    a soft quarter-resolution copy: the colour each stroke is loaded with
//   4    the strokes: a jittered grid of brush strokes laid along the flow, big strokes everywhere,
//        then small strokes where there's detail (and in the focus). Each stroke carries its own
//        paint thickness - bristle ridges, thick where the brush starts, thin where it lifts off.
//        Strokes overlap in a random order, like a painter working over the canvas.
//   5    light the paint thickness from the scene's sun (Fast Paint Texture), then the shared finish
// Driven by GAToolkit.Rendering.PaintingTechniques.FastPaintTextureCamera.
Shader "Hidden/GA/PaintTechniques/FastPaintTexture"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "../Common/GAPaintCommon.hlsl"

        TEXTURE2D_X(_GAT_ColorLow);
        float4 _GAT_Stroke;       // x = big stroke spacing px, y = small stroke spacing px, z = length (x spacing), w = width (x spacing)
        float4 _GAT_Stroke2;      // x = detail threshold, y = bristles per stroke, z = colour jitter, w = edge softness px
        float4 _GAT_StrokeLight;  // x = relief, y = sheen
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
            Name "Downsample"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 o = _GAT_SourceSize.zw * 1.5;
                float3 c = GAT_Source(uv + float2(-o.x, -o.y)) + GAT_Source(uv + float2(o.x, -o.y)) +
                           GAT_Source(uv + float2(-o.x,  o.y)) + GAT_Source(uv + float2(o.x,  o.y));
                return half4(c * 0.25, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Strokes"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            struct GATStroke
            {
                float3 color;
                float  height;
                float  coverage;
                float  key;       // paint order: higher = laid on later (on top)
            };

            float3 GAT_LowColor(float2 uv)
            {
                return SAMPLE_TEXTURE2D_X_LOD(_GAT_ColorLow, sampler_LinearClamp, uv, 0).rgb;
            }

            // Lays one layer of strokes (grid spacing `spacing` px) and returns the top two strokes
            // covering this pixel. `detailOnly` keeps only strokes whose centre sits on detail.
            void GAT_Layer(float2 px, float spacing, float seed, bool detailOnly, inout GATStroke top, inout GATStroke under)
            {
                float lengthPx = spacing * _GAT_Stroke.z;
                float widthPx = spacing * _GAT_Stroke.w;
                float soft = max(0.5, _GAT_Stroke2.w);
                int2 base = (int2)floor(px / spacing);

                [loop]
                for (int dy = -2; dy <= 2; dy++)
                {
                    [loop]
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        float2 cell = float2(base + int2(dx, dy));
                        float2 rnd = GAT_Hash2(cell + seed);
                        float2 centrePx = (cell + 0.15 + 0.7 * rnd) * spacing;
                        float2 cuv = centrePx * _GAT_SourceSize.zw;

                        float4 flow = GAT_Flow(cuv);
                        if (detailOnly)
                        {
                            float detail = max(smoothstep(_GAT_Stroke2.x, _GAT_Stroke2.x * 2.0, flow.z), GAT_InFocus(cuv));
                            if (GAT_Hash(cell + seed + 3.3) > detail) continue;
                        }

                        float2 dir = flow.xy;
                        float2 perp = float2(-dir.y, dir.x);
                        float2 v = px - centrePx;
                        float a = dot(v, dir);
                        float b = dot(v, perp);
                        float halfL = 0.5 * lengthPx * (0.75 + 0.5 * GAT_Hash(cell + seed + 9.1));
                        float halfW = 0.5 * widthPx;

                        float along = abs(a) / halfL;
                        if (along >= 1.0) continue;
                        float edgeW = halfW * sqrt(1.0 - pow(along, 4.0));
                        float coverage = smoothstep(edgeW, edgeW - soft, abs(b)) * smoothstep(1.0, 0.92, along);
                        if (coverage <= 0.01) continue;

                        // Paint thickness: bristle ridges across the stroke, loaded where it starts.
                        float bristle = GAT_Noise1((b / widthPx + 0.5) * _GAT_Stroke2.y + GAT_Hash(cell + seed) * 50.0);
                        float load = lerp(1.0, 0.55, saturate((a / halfL + 1.0) * 0.5));
                        float height = (0.35 + 0.65 * bristle) * load * (1.0 - along * along);

                        float3 col = GAT_LowColor(cuv);
                        col *= 1.0 + (GAT_Hash(cell + seed + 5.7) - 0.5) * _GAT_Stroke2.z;

                        GATStroke s;
                        s.color = col;
                        s.height = height;
                        s.coverage = coverage;
                        s.key = GAT_Hash(cell + seed + 7.7) + seed;   // later layers sit on top
                        if (s.key > top.key) { under = top; top = s; }
                        else if (s.key > under.key) { under = s; }
                    }
                }
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 px = uv * _GAT_SourceSize.xy;

                GATStroke none;
                none.color = GAT_LowColor(uv);   // the underpainting
                none.height = 0.0;
                none.coverage = 1.0;
                none.key = -1.0;
                GATStroke top = none;
                GATStroke under = none;

                GAT_Layer(px, _GAT_Stroke.x, 0.0, false, top, under);
                GAT_Layer(px, _GAT_Stroke.y, 1.0, true, top, under);

                float3 lower = lerp(none.color, under.color, under.coverage);
                float lowerH = under.height * under.coverage;
                float3 col = lerp(lower, top.color, top.coverage);
                float height = lerp(lowerH, top.height, top.coverage);

                // The focus keeps more of the real render.
                float keep = GAT_InFocus(uv) * _GAT_FocusShape.z * 0.7;
                col = lerp(col, GAT_Source(uv), keep);
                return half4(col, height * (1.0 - keep));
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
                float3 col = GAT_LightPaint(c.rgb, slope, _GAT_StrokeLight.x * 4.0, _GAT_StrokeLight.y);
                return half4(GAT_ApplyFinish(col, uv), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
