// Technique 3 - Painterly patches + world-space strokes (after tantaneity's painterly shader for
// Unity URP, as written up by Jettelly, 2026).
//
//   0-2  directions: structure tensor -> blur -> stroke flow (used to stretch the patches)
//   3    a soft quarter-resolution copy: the colour each patch is mixed from
//   4    patches: the screen is broken into stretched cells; each cell takes ONE colour, mixed from
//        where its centre lands - but only if that centre is on the same surface as the pixel
//        (same plane, using depth and normals), so colour never leaks across a silhouette. Cells
//        blend into their neighbour at the border, and each gets a slight shift in value.
//   5    strokes and edges: short strokes anchored on a world-space grid, lying along the line
//        between light and shadow (the terminator) - lighter strokes on the lit side, darker on the
//        shadow side - then faint broken contour lines from depth and colour edges; shared finish.
// Driven by GAToolkit.Rendering.PaintingTechniques.WorldPatchesCamera.
Shader "Hidden/GA/PaintTechniques/WorldPatches"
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
        TEXTURE2D_X(_GAT_NormalsTex);
        float  _GAT_HasNormals;
        float4 _GAT_Patch;        // x = patch size px, y = stretch, z = border softness px, w = value jitter
        float4 _GAT_Patch2;       // x = stretch follows forms (0-1), y = light bands (0 = off), z = band softness, w = same-surface tolerance
        float4 _GAT_WStroke;      // x = stroke size px, y = strength, z = length (x size), w = random rotation (radians)
        float4 _GAT_Edge;         // x = edge strength, y = depth sensitivity, z = colour sensitivity
        float  _GAT_PixelAngle;   // 2 tan(fov/2) / screen height: metres per pixel at 1 m

        // World normal of the surface under uv (the sea is flat; the sky faces the camera).
        float3 GAT_Normal(float2 uv, GATSurface s)
        {
            if (s.isSea > 0.5) return float3(0.0, 1.0, 0.0);
            if (s.isSky > 0.5) return normalize(_WorldSpaceCameraPos - s.positionWS);
            if (_GAT_HasNormals > 0.5)
            {
                float3 n = SAMPLE_TEXTURE2D_X_LOD(_GAT_NormalsTex, sampler_PointClamp, uv, 0).xyz;
                if (dot(n, n) > 1e-4) return normalize(n);
            }
            float2 t = _GAT_SourceSize.zw;
            float3 px = GAT_GetSurface(uv + float2(t.x, 0.0)).positionWS - s.positionWS;
            float3 py = GAT_GetSurface(uv + float2(0.0, t.y)).positionWS - s.positionWS;
            float3 n = cross(py, px);
            float3 toCam = _WorldSpaceCameraPos - s.positionWS;
            n = dot(n, n) > 1e-10 ? normalize(n) : normalize(toCam);
            return dot(n, toCam) < 0.0 ? -n : n;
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
            Name "Patches"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float3 GAT_LowColor(float2 uv)
            {
                return SAMPLE_TEXTURE2D_X_LOD(_GAT_ColorLow, sampler_LinearClamp, uv, 0).rgb;
            }

            // The colour a cell centred at cuv gives this pixel: the centre's colour if it's on the
            // pixel's own surface, otherwise the pixel's own (so nothing leaks across silhouettes).
            float3 GAT_CellColor(float2 cuv, float2 uv, GATSurface s, float3 n, float3 own)
            {
                GATSurface c = GAT_GetSurface(cuv);
                if (abs(c.isSky - s.isSky) > 0.5 || abs(c.isSea - s.isSea) > 0.5) return own;
                if (s.isSky < 0.5)
                {
                    float off = abs(dot(c.positionWS - s.positionWS, n));
                    if (off > _GAT_Patch2.w * max(s.distance, 1.0)) return own;
                }
                return GAT_LowColor(cuv);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 px = uv * _GAT_SourceSize.xy;
                float size = _GAT_Patch.x;
                float2 base = floor(px / size);

                GATSurface s = GAT_GetSurface(uv);
                float3 n = GAT_Normal(uv, s);
                float3 own = GAT_LowColor(uv);

                float d1 = 1e9, d2 = 1e9;
                float2 c1 = base, c2 = base;
                float2 p1 = px, p2 = px;
                [loop]
                for (int dy = -2; dy <= 2; dy++)
                {
                    [loop]
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        float2 cell = base + float2(dx, dy);
                        float2 centre = (cell + 0.1 + 0.8 * GAT_Hash2(cell)) * size;
                        float randomAngle = GAT_Hash(cell + 4.2) * 6.2831853;
                        float2 axis = float2(cos(randomAngle), sin(randomAngle));
                        float2 formAxis = GAT_Flow(centre * _GAT_SourceSize.zw).xy;
                        if (dot(formAxis, axis) < 0.0) formAxis = -formAxis;
                        axis = normalize(lerp(axis, formAxis, _GAT_Patch2.x) + 1e-5);
                        float2 v = px - centre;
                        float2 local = float2(dot(v, axis) / _GAT_Patch.y, dot(v, float2(-axis.y, axis.x)));
                        float d = length(local);
                        if (d < d1) { d2 = d1; c2 = c1; p2 = p1; d1 = d; c1 = cell; p1 = centre; }
                        else if (d < d2) { d2 = d; c2 = cell; p2 = centre; }
                    }
                }

                float3 col1 = GAT_CellColor(p1 * _GAT_SourceSize.zw, uv, s, n, own) * (1.0 + (GAT_Hash(c1 + 8.8) - 0.5) * _GAT_Patch.w);
                float3 col2 = GAT_CellColor(p2 * _GAT_SourceSize.zw, uv, s, n, own) * (1.0 + (GAT_Hash(c2 + 8.8) - 0.5) * _GAT_Patch.w);
                float border = saturate((d2 - d1) / max(0.5, _GAT_Patch.z));
                float3 col = lerp(0.5 * (col1 + col2), col1, border);

                // Optional light bands: a few soft value steps.
                if (_GAT_Patch2.y > 1.5)
                {
                    float lum = dot(col, GAT_LUMA);
                    float l = lum / (1.0 + lum);
                    float x = l * _GAT_Patch2.y;
                    float soft = max(0.01, _GAT_Patch2.z * 0.5);
                    float stepped = min((floor(x) + smoothstep(0.5 - soft, 0.5 + soft, frac(x))) / _GAT_Patch2.y, 0.999);
                    col *= (stepped / (1.0 - stepped)) / max(lum, 1e-4);
                }

                // The focus keeps more of the real render.
                col = lerp(col, GAT_Source(uv), GAT_InFocus(uv) * _GAT_FocusShape.z * 0.8);
                return half4(col, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "StrokesEdges"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            // Strokes on a world grid of cell size g around P, lying along the terminator T on the
            // surface. Returns signed paint: + lighter strokes, - darker strokes.
            float GAT_WorldStrokes(float3 P, float3 n, float3 T, float g, float litAmount)
            {
                float3 B = cross(n, T);
                float3 cellP = floor(P / g);
                float result = 0.0;
                [loop]
                for (int z = -1; z <= 1; z++)
                {
                [loop]
                for (int y = -1; y <= 1; y++)
                {
                [loop]
                for (int x = -1; x <= 1; x++)
                {
                    float3 cell = cellP + float3(x, y, z);
                    float h = GAT_Hash3(cell);
                    float3 centre = (cell + 0.2 + 0.6 * float3(h, GAT_Hash3(cell + 1.7), GAT_Hash3(cell + 3.1))) * g;
                    float3 v = P - centre;
                    v -= n * dot(v, n);
                    float rot = (GAT_Hash3(cell + 5.3) - 0.5) * _GAT_WStroke.w;
                    float3 t2 = T * cos(rot) + B * sin(rot);
                    float3 b2 = cross(n, t2);
                    float a = dot(v, t2) / (0.5 * g * _GAT_WStroke.z);
                    float b = dot(v, b2) / (0.22 * g);
                    if (abs(a) >= 1.0 || abs(b) >= 1.0) continue;
                    float c = cos(b * 1.5707963);
                    float mask = (1.0 - a * a) * c * c;
                    // Lit side: mostly lighter strokes; shadow side: mostly darker.
                    float side = GAT_Hash3(cell + 7.9) < lerp(0.25, 0.85, litAmount) ? 1.0 : -1.0;
                    if (mask > abs(result)) result = mask * side;
                }
                }
                }
                return result;
            }

            float GAT_LinearDepth01(float2 uv)
            {
                GATSurface s = GAT_GetSurface(uv);
                return s.isSky > 0.5 ? 1.0 : log2(1.0 + s.distance) / 12.0;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float3 col = GAT_Source(uv);
                float amount = GAT_PaintAmount(uv);

                GATSurface s = GAT_GetSurface(uv);
                if (s.isSky < 0.5 && _GAT_WStroke.y > 0.0)
                {
                    float3 n = GAT_Normal(uv, s);
                    float3 L = normalize(_GAT_SunDir.xyz);
                    float3 T = cross(n, L);
                    if (dot(T, T) < 1e-4) T = cross(n, float3(0.0, 0.0, 1.0));
                    T = normalize(T);
                    float litAmount = saturate(dot(n, L) * 0.5 + 0.5);

                    // Cell size: stroke size in pixels converted to metres at this distance, snapped to
                    // powers of two (blended) so the grid stays anchored as the camera moves.
                    float metres = _GAT_WStroke.x * _GAT_PixelAngle * max(s.distance, 0.1);
                    float level = log2(max(metres, 1e-3));
                    float g0 = exp2(floor(level));
                    float blend = frac(level);
                    float paint = lerp(GAT_WorldStrokes(s.positionWS, n, T, g0, litAmount),
                                       GAT_WorldStrokes(s.positionWS, n, T, g0 * 2.0, litAmount), blend);
                    float3 sunHue = GAT_Hue(max(_GAT_SunColor.rgb, 1e-3));
                    float strength = _GAT_WStroke.y * amount;
                    col = paint > 0.0
                        ? lerp(col, col * 1.35 * lerp(float3(1, 1, 1), sunHue, 0.3), paint * strength)
                        : col * (1.0 + paint * strength * 0.3);
                }

                // Faint, broken contour lines where depth or colour jumps.
                if (_GAT_Edge.x > 0.0)
                {
                    float2 t = _GAT_SourceSize.zw;
                    float dl = GAT_LinearDepth01(uv - float2(t.x, 0.0));
                    float dr = GAT_LinearDepth01(uv + float2(t.x, 0.0));
                    float dd = GAT_LinearDepth01(uv - float2(0.0, t.y));
                    float du = GAT_LinearDepth01(uv + float2(0.0, t.y));
                    float depthEdge = length(float2(dr - dl, du - dd)) * _GAT_Edge.y * 40.0;
                    float ll = dot(GAT_Compress(GAT_Source(uv - float2(t.x, 0.0))), GAT_LUMA);
                    float lr = dot(GAT_Compress(GAT_Source(uv + float2(t.x, 0.0))), GAT_LUMA);
                    float ld = dot(GAT_Compress(GAT_Source(uv - float2(0.0, t.y))), GAT_LUMA);
                    float lu = dot(GAT_Compress(GAT_Source(uv + float2(0.0, t.y))), GAT_LUMA);
                    float lumEdge = length(float2(lr - ll, lu - ld)) * _GAT_Edge.z * 4.0;
                    float edge = saturate(max(depthEdge, lumEdge) - 0.15);
                    float broken = smoothstep(0.3, 0.7, GAT_Noise(uv * _GAT_SourceSize.xy / 6.0));
                    col *= 1.0 - edge * broken * _GAT_Edge.x * amount;
                }

                return half4(GAT_ApplyFinish(col, uv), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
