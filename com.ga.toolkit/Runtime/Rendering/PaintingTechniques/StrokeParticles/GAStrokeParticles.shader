// Technique 4 - Brush-stroke particles (after Meier, "Painterly Rendering for Animation", 1996, and
// Aardman's "11-11: Memories Retold", GDC 2019).
//
//   0-2  directions: structure tensor -> blur -> stroke flow (bent to the wave crests on the sea)
//   3    a soft quarter-resolution copy: the colour each stroke is loaded with
//   4    underpainting: that soft copy, scaled back up (shows only where strokes leave gaps)
//   5    the strokes themselves: real brush-stroke quads drawn over the underpainting - a layer of
//        big strokes everywhere, then small strokes where there's detail (and in the focus). Each
//        stroke is oriented along the flow, has bristles, tapers at its ends, and lives for a while
//        then dissolves and is replaced (two staggered strokes per spot, so coverage stays even).
//        A stroke is clipped wherever the scene there is at a different depth, so background strokes
//        never paint over the ship and the sea never paints over the sky (the 11-11 depth rule).
//   6    the shared finish
// Driven by GAToolkit.Rendering.PaintingTechniques.StrokeParticlesCamera.
Shader "Hidden/GA/PaintTechniques/StrokeParticles"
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
        float4 _GAT_Particle;    // x = spacing px (this layer), y = length (x spacing), z = width (x spacing), w = layer (0 big, 1 small)
        float4 _GAT_Particle2;   // x = lifetime s, y = detail threshold, z = depth tolerance, w = opacity
        float4 _GAT_Particle3;   // x = bristles, y = colour jitter, z = foreground spill (0-1)
        float4 _GAT_Grid;        // xy = cells across / down for this layer

        float3 GAT_LowColor(float2 uv)
        {
            return SAMPLE_TEXTURE2D_X_LOD(_GAT_ColorLow, sampler_LinearClamp, uv, 0).rgb;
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
            Name "Underpaint"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                // The focus shows more of the real render underneath its strokes.
                float3 col = lerp(GAT_LowColor(uv), GAT_Source(uv), GAT_InFocus(uv) * _GAT_FocusShape.z);
                return half4(col, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Strokes"
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex VertStroke
            #pragma fragment FragStroke
            #pragma target 3.5

            struct StrokeVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 local      : TEXCOORD0;   // -1..1 along / across the stroke
                float4 color      : TEXCOORD1;   // rgb, a = opacity (incl. fade)
                float4 info       : TEXCOORD2;   // x = stroke distance (m), y = seed
            };

            static const float2 GAT_Corners[6] =
            {
                float2(-1.0, -1.0), float2(1.0, -1.0), float2(1.0, 1.0),
                float2(-1.0, -1.0), float2(1.0, 1.0), float2(-1.0, 1.0)
            };

            StrokeVaryings VertStroke(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
            {
                StrokeVaryings o = (StrokeVaryings)0;
                uint cols = (uint)max(1.0, _GAT_Grid.x);
                uint cellIndex = instanceID / 2u;
                float twin = (float)(instanceID % 2u);
                float2 cell = float2(cellIndex % cols, cellIndex / cols) + _GAT_Particle.w * 1000.0;

                // Life: each spot has two strokes, half a lifetime apart, that fade in and out.
                float lifetime = max(0.05, _GAT_Particle2.x);
                float t = _Time.y / lifetime + GAT_Hash(cell + 1.3) + twin * 0.5;
                float epoch = floor(t);
                float fade = sin(frac(t) * 3.14159265);

                float2 seedCell = cell + epoch * 7.31 + twin * 3.7;
                float2 rnd = GAT_Hash2(seedCell);
                float spacing = _GAT_Particle.x;
                float2 centrePx = (float2(cellIndex % cols, cellIndex / cols) + rnd) * spacing;
                float2 cuv = centrePx * _GAT_SourceSize.zw;

                float4 flow = GAT_Flow(cuv);
                if (_GAT_Particle.w > 0.5)
                {
                    float detail = max(smoothstep(_GAT_Particle2.y, _GAT_Particle2.y * 2.0, flow.z), GAT_InFocus(cuv));
                    if (GAT_Hash(seedCell + 2.2) > detail)
                    {
                        o.positionCS = float4(0.0, 0.0, -2.0, 1.0);   // dropped: degenerate, clipped
                        return o;
                    }
                }

                float2 dir = flow.xy;
                float2 perp = float2(-dir.y, dir.x);
                float2 corner = GAT_Corners[vertexID % 6u];
                float halfL = 0.5 * spacing * _GAT_Particle.y * (0.8 + 0.4 * GAT_Hash(seedCell + 9.1));
                float halfW = 0.5 * spacing * _GAT_Particle.z;
                float2 posPx = centrePx + dir * corner.x * halfL + perp * corner.y * halfW;
                float2 posUV = posPx * _GAT_SourceSize.zw;

                float2 clipXY = posUV * 2.0 - 1.0;
                #if UNITY_UV_STARTS_AT_TOP
                    clipXY.y = -clipXY.y;
                #endif
                o.positionCS = float4(clipXY, UNITY_NEAR_CLIP_VALUE, 1.0);
                o.local = corner;

                float3 col = GAT_LowColor(cuv);
                col *= 1.0 + (GAT_Hash(seedCell + 5.7) - 0.5) * _GAT_Particle3.y;
                o.color = float4(col, fade * _GAT_Particle2.w);
                o.info = float4(GAT_GetSurface(cuv).distance, GAT_Hash(seedCell + 4.4), 0.0, 0.0);
                return o;
            }

            half4 FragStroke(StrokeVaryings i) : SV_Target
            {
                float2 uv = i.positionCS.xy * _GAT_SourceSize.zw;

                // The 11-11 depth rule: no painting across a change in depth (background over the ship,
                // sea over the sky). A little foreground spill can be allowed for softer silhouettes.
                float scene = GAT_GetSurface(uv).distance;
                float stroke = i.info.x;
                float tol = _GAT_Particle2.z;
                if (stroke > scene * (1.0 + tol) + 0.25) discard;
                if (scene > stroke * (1.0 + tol) + 0.25 && i.info.y > _GAT_Particle3.z) discard;

                float along = i.local.x;
                float across = i.local.y;
                float taper = 1.0 - pow(abs(along), 4.0);
                float edge = smoothstep(1.0, 0.75, abs(across) / max(taper, 0.05));
                float bristle = GAT_Noise1((across * 0.5 + 0.5) * _GAT_Particle3.x + i.info.y * 40.0);
                // Dry-brush end: bristles run out towards the end of the stroke.
                float dry = smoothstep(-0.1, 0.25, bristle - saturate(along) * 0.8);
                float alpha = edge * (0.6 + 0.4 * bristle) * dry * i.color.a;
                if (alpha <= 0.003) discard;
                return half4(i.color.rgb * (0.94 + 0.12 * bristle), alpha);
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
                return half4(GAT_ApplyFinish(GAT_Source(uv), uv), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
