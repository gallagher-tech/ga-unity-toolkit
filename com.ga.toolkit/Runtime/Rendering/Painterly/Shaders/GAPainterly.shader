// G&A painterly look: a realistic render finished like a Romantic oil painting (Aivazovsky,
// Turner's calmer seascapes) - realistic forms, smoothly blended paint, luminous light, deep
// darks. Not an impressionist or "brushy" filter: strokes are felt rather than seen.
//
//   Pass 0 "Orientation": structure tensor (which way forms run), at reduced resolution.
//   Pass 1 "Composite":
//     - blended paint: fine detail is smoothed ALONG the forms (wave faces, cloud edges) and only
//       between similar colours, so surfaces read as flowing oil while edges stay crisp
//     - the focus (e.g. the ship) keeps more of its detail; edges are gently re-sharpened
//     - a faint brush grain following the forms, and thick paint only on the brightest passages
//       (foam, lit cloud) - the way highlights are laid on with a loaded brush
//     - luminous glow off bright sky and foam
//     - split grade: cool teal-blue shadows, warm cream lights, firm contrast; distance haze;
//       faint canvas; deep vignette
//   Pass 2 "Downsample": a soft quarter-resolution copy (feeds the glow).
// Driven by GAToolkit.Rendering.PainterlyCamera; not meant to be put on a material by hand.
Shader "Hidden/GA/Painterly"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

        TEXTURE2D_X(_GAP_TensorTex);
        TEXTURE2D_X(_GAP_ColorLow);
        TEXTURE2D_X_FLOAT(_GAP_DepthTex);

        float4 _GAP_SourceSize;      // xy = pixels, zw = 1 / pixels
        float  _GAP_Downsample;

        float4 _GAP_Focus;           // xy = screen uv, z = radius, w = softness (fractions of screen height)
        float  _GAP_FocusDetail;

        float  _GAP_Blend;           // smoothing length in pixels (already scaled to resolution)
        float  _GAP_Detail;          // edge re-sharpening
        float  _GAP_BrushGrain;
        float  _GAP_GrainSize;       // pixels (scaled)
        float  _GAP_StrokeAngle;     // radians, for flat areas
        float  _GAP_Impasto;
        float4 _GAP_LightDir;

        float  _GAP_Glow;
        float  _GAP_GlowThreshold;
        float  _GAP_GlowRadius;      // fraction of screen height
        float4 _GAP_GlowTint;

        float4 _GAP_ShadowTint;
        float  _GAP_Shadow;
        float4 _GAP_HighlightTint;
        float  _GAP_Highlight;
        float4 _GAP_VarnishTint;
        float  _GAP_Varnish;
        float  _GAP_Saturation;
        float  _GAP_Contrast;

        float4 _GAP_HazeTint;
        float  _GAP_Haze;
        float4 _GAP_HazeRange;       // x = start, y = end (metres from camera)
        float  _GAP_HasDepth;

        float  _GAP_Canvas;
        float  _GAP_CanvasScale;
        float  _GAP_Vignette;

        static const float3 GAP_LUMA = float3(0.2126, 0.7152, 0.0722);

        float3 GAP_Source(float2 uv)
        {
            return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb;
        }

        // Squashes HDR so the sun and bright sky don't swamp comparisons.
        float3 GAP_Compress(float3 c)
        {
            return c / (1.0 + c);
        }

        // A tint with its brightness taken out, so tinting changes hue, not exposure.
        float3 GAP_Hue(float3 tint)
        {
            return tint / max(dot(tint, GAP_LUMA), 1e-3);
        }

        float GAP_Hash(float2 p)
        {
            p = frac(p * float2(123.34, 456.21));
            p += dot(p, p + 45.32);
            return frac(p.x * p.y);
        }

        float GAP_Noise(float2 p)
        {
            float2 i = floor(p);
            float2 f = frac(p);
            float a = GAP_Hash(i);
            float b = GAP_Hash(i + float2(1.0, 0.0));
            float c = GAP_Hash(i + float2(0.0, 1.0));
            float d = GAP_Hash(i + float2(1.0, 1.0));
            float2 u = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
        }
        ENDHLSL

        Pass
        {
            Name "Orientation"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragOrientation

            half4 FragOrientation(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 d = _GAP_SourceSize.zw * _GAP_Downsample;

                float3 tl = GAP_Compress(GAP_Source(uv + float2(-d.x,  d.y)));
                float3 tc = GAP_Compress(GAP_Source(uv + float2( 0.0,  d.y)));
                float3 tr = GAP_Compress(GAP_Source(uv + float2( d.x,  d.y)));
                float3 ml = GAP_Compress(GAP_Source(uv + float2(-d.x,  0.0)));
                float3 mr = GAP_Compress(GAP_Source(uv + float2( d.x,  0.0)));
                float3 bl = GAP_Compress(GAP_Source(uv + float2(-d.x, -d.y)));
                float3 bc = GAP_Compress(GAP_Source(uv + float2( 0.0, -d.y)));
                float3 br = GAP_Compress(GAP_Source(uv + float2( d.x, -d.y)));

                // Sobel, per channel, so colour edges count as well as brightness edges.
                float3 gx = (tr + 2.0 * mr + br) - (tl + 2.0 * ml + bl);
                float3 gy = (tl + 2.0 * tc + tr) - (bl + 2.0 * bc + br);

                return half4(dot(gx, gx), dot(gx, gy), dot(gy, gy), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Composite"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragComposite

            // Smoothed tensor -> direction along the forms (pixel space) and how strong the edge is.
            float3 GAP_Flow(float2 uv)
            {
                float2 t = _GAP_SourceSize.zw * _GAP_Downsample * 1.5;
                float4 s = SAMPLE_TEXTURE2D_X_LOD(_GAP_TensorTex, sampler_LinearClamp, uv, 0) * 2.0;
                s += SAMPLE_TEXTURE2D_X_LOD(_GAP_TensorTex, sampler_LinearClamp, uv + float2( t.x, 0.0), 0);
                s += SAMPLE_TEXTURE2D_X_LOD(_GAP_TensorTex, sampler_LinearClamp, uv + float2(-t.x, 0.0), 0);
                s += SAMPLE_TEXTURE2D_X_LOD(_GAP_TensorTex, sampler_LinearClamp, uv + float2(0.0,  t.y), 0);
                s += SAMPLE_TEXTURE2D_X_LOD(_GAP_TensorTex, sampler_LinearClamp, uv + float2(0.0, -t.y), 0);
                s /= 6.0;

                float E = s.x, F = s.y, G = s.z;
                float disc = sqrt(max(0.0, (E - G) * (E - G) + 4.0 * F * F));
                float l1 = 0.5 * (E + G + disc);
                float l2 = 0.5 * (E + G - disc);
                float2 tangent = float2(l1 - E, -F);
                float anisotropy = (l1 - l2) / (l1 + l2 + 1e-5);

                float2 fallback = float2(cos(_GAP_StrokeAngle), sin(_GAP_StrokeAngle));
                float tangentLength = length(tangent);
                float2 dir = tangentLength > 1e-6 ? tangent / tangentLength : fallback;
                if (dot(dir, fallback) < 0.0) dir = -dir;
                dir = lerp(fallback, dir, saturate(anisotropy * 2.0));
                dir = dot(dir, dir) > 1e-6 ? normalize(dir) : fallback;

                return float3(dir, sqrt(max(l1, 0.0)));
            }

            float GAP_InFocus(float2 uv)
            {
                float aspect = _GAP_SourceSize.x * _GAP_SourceSize.w;
                float d = length((uv - _GAP_Focus.xy) * float2(aspect, 1.0));
                return 1.0 - smoothstep(_GAP_Focus.z, _GAP_Focus.z + _GAP_Focus.w, d);
            }

            // 0 near the camera, 1 far away (and for the sky); 0 everywhere without a depth texture.
            float GAP_Distance(float2 uv, out float isSky)
            {
                isSky = 0.0;
                if (_GAP_HasDepth < 0.5) return 0.0;
                float raw = SAMPLE_TEXTURE2D_X_LOD(_GAP_DepthTex, sampler_PointClamp, uv, 0).r;
                #if UNITY_REVERSED_Z
                    isSky = raw <= 1e-6 ? 1.0 : 0.0;
                #else
                    isSky = raw >= 1.0 - 1e-6 ? 1.0 : 0.0;
                #endif
                float eye = LinearEyeDepth(raw, _ZBufferParams);
                return isSky > 0.5 ? 1.0 : smoothstep(_GAP_HazeRange.x, _GAP_HazeRange.y, eye);
            }

            half4 FragComposite(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 px = uv * _GAP_SourceSize.xy;
                float2 texel = _GAP_SourceSize.zw;
                float aspect = _GAP_SourceSize.x * _GAP_SourceSize.w;

                float isSky;
                float distance01 = GAP_Distance(uv, isSky);
                float inFocus = GAP_InFocus(uv);
                float3 flow = GAP_Flow(uv);
                float2 dir = flow.xy;

                // ---- Blended paint: smooth along the form, only between similar colours (so a
                //      white crest never bleeds into dark water). Less blending in the focus.
                float3 centre = GAP_Source(uv);
                float3 centreC = GAP_Compress(centre);
                float blendPx = _GAP_Blend * (1.0 - inFocus * _GAP_FocusDetail);
                float2 stepUv = dir * texel * (blendPx / 6.0);
                float3 sum = centre;
                float weight = 1.0;
                [unroll]
                for (int k = 1; k <= 6; k++)
                {
                    float spatial = exp(-(float)(k * k) / 18.0);
                    float3 a = GAP_Source(uv + stepUv * (float)k);
                    float3 b = GAP_Source(uv - stepUv * (float)k);
                    float3 da = GAP_Compress(a) - centreC;
                    float3 db = GAP_Compress(b) - centreC;
                    float wa = spatial * exp(-dot(da, da) * 60.0);
                    float wb = spatial * exp(-dot(db, db) * 60.0);
                    sum += a * wa + b * wb;
                    weight += wa + wb;
                }
                float3 col = sum / weight;

                // Re-sharpen real edges (forms), not texture: a painter's clean contours.
                float3 around = (GAP_Source(uv + float2(texel.x * 1.5, 0.0)) + GAP_Source(uv - float2(texel.x * 1.5, 0.0)) +
                                 GAP_Source(uv + float2(0.0, texel.y * 1.5)) + GAP_Source(uv - float2(0.0, texel.y * 1.5))) * 0.25;
                float edge = smoothstep(0.1, 0.6, flow.z);
                col = max(col + (centre - around) * _GAP_Detail * edge, 0.0);

                // ---- Brush grain: long, faint marks running along the forms.
                float2 q = px / max(1.0, _GAP_GrainSize);
                float grain = 0.0;
                [unroll]
                for (int g = -4; g <= 4; g++)
                    grain += GAP_Noise(q + dir * ((float)g * 0.9));
                grain = clamp((grain / 9.0 - 0.5) * 3.0, -1.0, 1.0);
                col *= 1.0 + grain * _GAP_BrushGrain * 0.08;

                // ---- Impasto on the lights: bright passages (foam, lit cloud) laid on thick.
                float lumNow = dot(GAP_Compress(col), GAP_LUMA);
                float thick = smoothstep(0.45, 0.75, lumNow);
                float height = thick * (0.6 + 0.4 * grain);
                float2 slope = float2(ddx(height), ddy(height)) * (3.0 * _GAP_Impasto);
                float3 paintNormal = normalize(float3(-slope.x, -slope.y, 1.0));
                float3 light = normalize(_GAP_LightDir.xyz);
                col *= 1.0 + (dot(paintNormal, light) - light.z) * 1.2 * _GAP_Impasto;

                // ---- Luminous glow off the bright sky and foam (wide, soft).
                float r = _GAP_GlowRadius;
                float2 rr = float2(r / aspect, r);
                float3 glow = 0.0;
                [unroll]
                for (int i = 0; i < 12; i++)
                {
                    float angle = (float)i * 0.5235988 + (i >= 6 ? 0.2618 : 0.0);
                    float ring = i < 6 ? 0.45 : 1.0;
                    float3 c = SAMPLE_TEXTURE2D_X_LOD(_GAP_ColorLow, sampler_LinearClamp, uv + float2(cos(angle), sin(angle)) * rr * ring, 0).rgb;
                    float l = dot(GAP_Compress(c), GAP_LUMA);
                    glow += c * smoothstep(_GAP_GlowThreshold, _GAP_GlowThreshold + 0.25, l);
                }
                glow /= 12.0;
                col += glow * GAP_Hue(_GAP_GlowTint.rgb) * _GAP_Glow;

                // ---- Grade: saturation and contrast, then cool shadows / warm lights.
                float lum = dot(col, GAP_LUMA);
                col = lerp(lum.xxx, col, _GAP_Saturation);
                col = 0.18 * pow(max(col, 1e-5) / 0.18, _GAP_Contrast);

                float lumG = dot(col, GAP_LUMA);
                float lumC = lumG / (1.0 + lumG);
                float shadowW = 1.0 - smoothstep(0.05, 0.35, lumC);
                float highlightW = smoothstep(0.35, 0.8, lumC);
                col = lerp(col, lumG * GAP_Hue(_GAP_ShadowTint.rgb), shadowW * _GAP_Shadow);
                col = lerp(col, lumG * GAP_Hue(_GAP_HighlightTint.rgb), highlightW * _GAP_Highlight);
                col *= lerp(float3(1.0, 1.0, 1.0), GAP_Hue(_GAP_VarnishTint.rgb), _GAP_Varnish);

                // ---- Atmosphere: distance softens into tinted haze (lighter on the sky itself).
                float haze = distance01 * _GAP_Haze * (isSky > 0.5 ? 0.3 : 1.0);
                float lumH = dot(col, GAP_LUMA);
                float3 hazed = lerp(lumH.xxx, lumH * GAP_Hue(_GAP_HazeTint.rgb), 0.6) * 1.05 + 0.01;
                col = lerp(col, hazed, haze);

                // ---- Canvas, faintly, and a deep vignette.
                float2 cq = px / _GAP_SourceSize.y * _GAP_CanvasScale;
                float weave = sin(cq.x * 6.2831853) * sin(cq.y * 6.2831853);
                float noiseGrain = GAP_Hash(floor(px)) - 0.5;
                col *= 1.0 + _GAP_Canvas * (weave * 0.35 + noiseGrain * 0.2);

                float vig = length((uv - 0.5) * float2(aspect, 1.0));
                col *= 1.0 - _GAP_Vignette * smoothstep(0.25, 1.0, vig);

                return half4(max(col, 0.0), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Downsample"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDownsample

            // Four bilinear taps a quarter of an output pixel out: a soft box filter, whatever the ratio.
            half4 FragDownsample(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float2 o = fwidth(uv) * 0.25;
                float3 c = GAP_Source(uv + float2(-o.x, -o.y)) + GAP_Source(uv + float2(o.x, -o.y)) +
                           GAP_Source(uv + float2(-o.x,  o.y)) + GAP_Source(uv + float2(o.x,  o.y));
                return half4(c * 0.25, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
