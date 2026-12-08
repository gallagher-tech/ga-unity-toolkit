// Shared code for the G&A painting-technique experiments (GAToolkit.Rendering.PaintingTechniques).
// Include after URP Core.hlsl and core Blit.hlsl. Values are set by PaintTechniquePass.
#ifndef GA_PAINT_COMMON_INCLUDED
#define GA_PAINT_COMMON_INCLUDED

TEXTURE2D_X_FLOAT(_GAT_DepthTex);
TEXTURE2D_X(_GAT_FlowTex);

float4 _GAT_SourceSize;      // xy = pixels, zw = 1 / pixels
float  _GAT_HasDepth;
float4 _GAT_TensorScale;     // x = tensor downsample
float4 _GAT_BlurDir;         // xy = one texel step, z = sigma (texels)
float4 _GAT_FlowParams;      // x = fallback stroke angle (radians, screen)

float4 _GAT_FocusPos;        // xyz = world, w = has focus
float4 _GAT_FocusShape;      // x = radius, y = softness (fractions of screen height), z = detail kept
float4 _GAT_Sea;             // x = has sea, y = level, z = stroke yaw (radians), w = strokes-from-waves
float4 _GAT_SunDir;          // xyz = towards the sun (world)
float4 _GAT_SunDirView;      // xyz = towards the sun for lighting the canvas (screen x/y, z = out of canvas)
float4 _GAT_SunColor;

float4 _GAT_Finish;          // x = on, y = saturation, z = contrast, w = varnish
float4 _GAT_FinishGrade;     // x = shadow tint, y = highlight tint, z = haze
float4 _GAT_ShadowTint;
float4 _GAT_HighlightTint;
float4 _GAT_VarnishTint;
float4 _GAT_HazeTint;
float4 _GAT_HazeRange;       // x = start, y = end (metres)
float4 _GAT_CanvasVignette;  // x = canvas, y = threads, z = vignette

static const float3 GAT_LUMA = float3(0.2126, 0.7152, 0.0722);

// ------------------------------------------------------------------ basics

float3 GAT_Source(float2 uv)
{
    return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb;
}

float4 GAT_Source4(float2 uv)
{
    return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0);
}

// Squashes HDR so the sun and bright sky don't swamp colour comparisons.
float3 GAT_Compress(float3 c) { return c / (1.0 + c); }

// A tint with its brightness taken out, so tinting changes hue, not exposure.
float3 GAT_Hue(float3 tint) { return tint / max(dot(tint, GAT_LUMA), 1e-3); }

float GAT_Hash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float2 GAT_Hash2(float2 p)
{
    return float2(GAT_Hash(p), GAT_Hash(p + float2(17.13, 71.71)));
}

float GAT_Hash3(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return frac((p.x + p.y) * p.z);
}

float GAT_Noise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float a = GAT_Hash(i);
    float b = GAT_Hash(i + float2(1.0, 0.0));
    float c = GAT_Hash(i + float2(0.0, 1.0));
    float d = GAT_Hash(i + float2(1.0, 1.0));
    float2 u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

float GAT_Noise1(float x)
{
    float i = floor(x);
    float f = frac(x);
    float u = f * f * (3.0 - 2.0 * f);
    return lerp(GAT_Hash(float2(i, 3.1)), GAT_Hash(float2(i + 1.0, 3.1)), u);
}

float GAT_Aspect() { return _GAT_SourceSize.x * _GAT_SourceSize.w; }

// ------------------------------------------------------------------ the surface under a pixel

struct GATSurface
{
    float3 positionWS;
    float  distance;   // metres from the camera (large for the sky)
    float  isSky;
    float  isSea;
};

float GAT_RawDepth(float2 uv)
{
    return SAMPLE_TEXTURE2D_X_LOD(_GAT_DepthTex, sampler_PointClamp, uv, 0).r;
}

bool GAT_IsFarDepth(float raw)
{
    #if UNITY_REVERSED_Z
        return raw <= 1e-6;
    #else
        return raw >= 1.0 - 1e-6;
    #endif
}

// The surface seen at uv: the depth texture, except where the sea plane is nearer (Stylized Water 3
// is transparent, so depth holds the seabed under it).
GATSurface GAT_GetSurface(float2 uv)
{
    GATSurface s;
    s.isSea = 0.0;
    float raw = _GAT_HasDepth > 0.5 ? GAT_RawDepth(uv) : UNITY_RAW_FAR_CLIP_VALUE;
    bool isFar = GAT_IsFarDepth(raw);
    // A point on the view ray, even for the sky (use a mid depth so it isn't degenerate).
    #if UNITY_REVERSED_Z
        float rayRaw = isFar ? 0.5 : raw;
    #else
        float rayRaw = isFar ? 0.5 : raw;
    #endif
    float3 p = ComputeWorldSpacePosition(uv, rayRaw, UNITY_MATRIX_I_VP);
    float3 toP = p - _WorldSpaceCameraPos;
    float3 dir = normalize(toP);

    s.isSky = (isFar && _GAT_HasDepth > 0.5) ? 1.0 : 0.0;
    s.distance = isFar ? 100000.0 : length(toP);
    s.positionWS = isFar ? _WorldSpaceCameraPos + dir * 100000.0 : p;
    if (_GAT_HasDepth < 0.5) { s.distance = 0.0; s.positionWS = p; }

    if (_GAT_Sea.x > 0.5 && dir.y < -1e-4)
    {
        float t = (_GAT_Sea.y - _WorldSpaceCameraPos.y) / dir.y;
        if (t > 0.0 && (t < s.distance || _GAT_HasDepth < 0.5))
        {
            s.positionWS = _WorldSpaceCameraPos + dir * t;
            s.distance = t;
            s.isSky = 0.0;
            s.isSea = 1.0;
        }
    }
    return s;
}

// World point -> the same uv space as the blit's texcoord.
float2 GAT_WorldToUV(float3 positionWS)
{
    return ComputeNormalizedDeviceCoordinates(positionWS, UNITY_MATRIX_VP);
}

// ------------------------------------------------------------------ focus

// 1 inside the focus area (around the focus object on screen), 0 outside.
float GAT_InFocus(float2 uv)
{
    if (_GAT_FocusPos.w < 0.5) return 0.0;
    float2 f = GAT_WorldToUV(_GAT_FocusPos.xyz);
    float d = length((uv - f) * float2(GAT_Aspect(), 1.0));
    return 1.0 - smoothstep(_GAT_FocusShape.x, _GAT_FocusShape.x + _GAT_FocusShape.y, d);
}

// How much of the paint effect applies at uv (1 = full, lower in the focus).
float GAT_PaintAmount(float2 uv)
{
    return 1.0 - GAT_InFocus(uv) * _GAT_FocusShape.z;
}

// ------------------------------------------------------------------ directions

// Structure tensor of the (compressed) colour at uv, sampling one tensor-texel apart.
float4 GAT_TensorAt(float2 uv, float2 d)
{
    float3 tl = GAT_Compress(GAT_Source(uv + float2(-d.x,  d.y)));
    float3 tc = GAT_Compress(GAT_Source(uv + float2( 0.0,  d.y)));
    float3 tr = GAT_Compress(GAT_Source(uv + float2( d.x,  d.y)));
    float3 ml = GAT_Compress(GAT_Source(uv + float2(-d.x,  0.0)));
    float3 mr = GAT_Compress(GAT_Source(uv + float2( d.x,  0.0)));
    float3 bl = GAT_Compress(GAT_Source(uv + float2(-d.x, -d.y)));
    float3 bc = GAT_Compress(GAT_Source(uv + float2( 0.0, -d.y)));
    float3 br = GAT_Compress(GAT_Source(uv + float2( d.x, -d.y)));
    float3 gx = (tr + 2.0 * mr + br) - (tl + 2.0 * ml + bl);
    float3 gy = (tl + 2.0 * tc + tr) - (bl + 2.0 * bc + br);
    return float4(dot(gx, gx), dot(gx, gy), dot(gy, gy), 1.0);
}

// Pass 0 of every technique that uses directions.
half4 GAT_FragTensor(Varyings input) : SV_Target
{
    float2 d = _GAT_SourceSize.zw * max(1.0, _GAT_TensorScale.x);
    return half4(GAT_TensorAt(input.texcoord, d));
}

// Pass 1: separable Gaussian (also used for any other blur).
half4 GAT_FragBlur(Varyings input) : SV_Target
{
    float2 uv = input.texcoord;
    float sigma = max(0.5, _GAT_BlurDir.z);
    float4 sum = GAT_Source4(uv);
    float weight = 1.0;
    [unroll]
    for (int i = 1; i <= 8; i++)
    {
        float x = (float)i * sigma * 0.375;          // 8 taps cover 3 sigma
        float w = exp(-(x * x) / (2.0 * sigma * sigma));
        float2 o = _GAT_BlurDir.xy * x;
        sum += (GAT_Source4(uv + o) + GAT_Source4(uv - o)) * w;
        weight += 2.0 * w;
    }
    return half4(sum / weight);
}

// Direction along the forms (pixel space, unit length), edge strength and anisotropy, from the
// blurred tensor.
float4 GAT_FlowFromTensor(float4 s)
{
    float E = s.x, F = s.y, G = s.z;
    float disc = sqrt(max(0.0, (E - G) * (E - G) + 4.0 * F * F));
    float l1 = 0.5 * (E + G + disc);
    float l2 = 0.5 * (E + G - disc);
    float2 tangent = float2(l1 - E, -F);
    float len = length(tangent);
    float2 dir = len > 1e-6 ? tangent / len : float2(1.0, 0.0);
    float anisotropy = (l1 - l2) / (l1 + l2 + 1e-5);
    return float4(dir, sqrt(max(l1, 0.0)), anisotropy);
}

// Screen direction (pixel space) of the wave crests at a sea point: the stroke yaw laid on the sea
// plane and projected, so strokes run along the swell and flatten towards the horizon.
float2 GAT_SeaDirection(float3 positionWS, float2 uv)
{
    float3 along = float3(cos(_GAT_Sea.z), 0.0, sin(_GAT_Sea.z));
    float stepLength = max(0.5, length(positionWS - _WorldSpaceCameraPos) * 0.02);
    float2 uv2 = GAT_WorldToUV(positionWS + along * stepLength);
    float2 d = (uv2 - uv) * _GAT_SourceSize.xy;
    float len = length(d);
    return len > 1e-5 ? d / len : float2(1.0, 0.0);
}

// Final stroke direction (pixel space) at uv from a blurred tensor sample: the image's flow, bent
// towards the wave crests on the sea, with a fallback angle where the image is flat.
// xy = direction, z = edge strength, w = anisotropy.
float4 GAT_StrokeFlow(float2 uv, float4 tensor, float fallbackAngle)
{
    float4 flow = GAT_FlowFromTensor(tensor);
    float2 fallback = float2(cos(fallbackAngle), sin(fallbackAngle));
    float2 dir = flow.xy;
    if (dot(dir, fallback) < 0.0) dir = -dir;
    dir = lerp(fallback, dir, saturate(flow.w * 2.0));

    GATSurface surf = GAT_GetSurface(uv);
    if (surf.isSea > 0.5 && _GAT_Sea.w > 0.0)
    {
        float2 sea = GAT_SeaDirection(surf.positionWS, uv);
        if (dot(sea, dir) < 0.0) sea = -sea;
        dir = lerp(dir, sea, _GAT_Sea.w);
    }
    dir = dot(dir, dir) > 1e-6 ? normalize(dir) : fallback;
    return float4(dir, flow.z, flow.w);
}

// Pass 2: the flow field, from the blurred tensor (bound as the blit source). Directions all lean the
// same way as the fallback, so neighbouring texels interpolate cleanly.
half4 GAT_FragFlow(Varyings input) : SV_Target
{
    float4 tensor = GAT_Source4(input.texcoord);
    return half4(GAT_StrokeFlow(input.texcoord, tensor, _GAT_FlowParams.x));
}

// Flow at uv: xy = stroke direction (pixel space, unit), z = edge strength, w = anisotropy.
float4 GAT_Flow(float2 uv)
{
    float4 f = SAMPLE_TEXTURE2D_X_LOD(_GAT_FlowTex, sampler_LinearClamp, uv, 0);
    float len = length(f.xy);
    float2 fallback = float2(cos(_GAT_FlowParams.x), sin(_GAT_FlowParams.x));
    f.xy = len > 1e-4 ? f.xy / len : fallback;
    return f;
}

// ------------------------------------------------------------------ anisotropic Kuwahara (bounded)

// The most taps per axis the filter ever takes; big kernels sample with a wider stride instead of
// more taps, so a frame's cost has a hard ceiling (an unbounded loop here once hung the GPU).
#define GAT_KUWAHARA_MAX_TAPS 8

// Anisotropic Kuwahara with polynomial sector weights (Kyprianidis et al. 2009/2010). Samples
// _BlitTexture with `texel` steps; `flow` is GAT_Flow (xy = direction, w = anisotropy); `radius` in
// texels. hardness/q decide how decisively the most uniform sector wins. Returns HDR colour.
float3 GAT_AnisotropicKuwahara(float2 uv, float2 texel, float4 flow, float radius, float alpha, float hardness, float q, float zeroCross)
{
    float A = saturate(flow.w);                  // saturate also turns NaN into 0
    float phi = -atan2(flow.y, flow.x);
    if (!(abs(phi) < 4.0)) phi = 0.0;            // NaN guard

    radius = clamp(radius, 1.0, 32.0);
    alpha = max(0.05, alpha);
    float a = radius * clamp((alpha + A) / alpha, 0.1, 2.0);
    float b = radius * clamp(alpha / (alpha + A), 0.1, 2.0);

    float cosPhi = cos(phi);
    float sinPhi = sin(phi);
    float2x2 R = float2x2(cosPhi, -sinPhi, sinPhi, cosPhi);
    float2x2 S = float2x2(0.5 / a, 0.0, 0.0, 0.5 / b);
    float2x2 SR = mul(S, R);
    float extentX = sqrt(a * a * cosPhi * cosPhi + b * b * sinPhi * sinPhi);
    float extentY = sqrt(a * a * sinPhi * sinPhi + b * b * cosPhi * cosPhi);
    float stride = max(1.0, ceil(max(extentX, extentY) / (float)GAT_KUWAHARA_MAX_TAPS));
    int tapsX = min((int)(extentX / stride), GAT_KUWAHARA_MAX_TAPS);
    int tapsY = min((int)(extentY / stride), GAT_KUWAHARA_MAX_TAPS);

    float zeta = 2.0 / radius;
    float sinZero = sin(zeroCross);
    float eta = (zeta + cos(zeroCross)) / max(sinZero * sinZero, 1e-3);

    float4 m[8];
    float3 s[8];
    [unroll]
    for (int k = 0; k < 8; k++) { m[k] = 0.0; s[k] = 0.0; }

    [loop]
    for (int iy = -tapsY; iy <= tapsY; iy++)
    {
        [loop]
        for (int ix = -tapsX; ix <= tapsX; ix++)
        {
            float2 offset = float2(ix, iy) * stride;
            float2 v = mul(SR, offset);
            if (dot(v, v) > 0.25) continue;

            // HDR-compressed so the sun doesn't dominate the statistics.
            float3 c = GAT_Compress(max(GAT_Source(uv + offset * texel), 0.0));
            float w[8];
            float sum = 0.0;
            float z, vxx, vyy;

            vxx = zeta - eta * v.x * v.x;
            vyy = zeta - eta * v.y * v.y;
            z = max(0.0,  v.y + vxx); w[0] = z * z; sum += w[0];
            z = max(0.0, -v.x + vyy); w[2] = z * z; sum += w[2];
            z = max(0.0, -v.y + vxx); w[4] = z * z; sum += w[4];
            z = max(0.0,  v.x + vyy); w[6] = z * z; sum += w[6];
            float2 r = 0.70710678 * float2(v.x - v.y, v.x + v.y);
            vxx = zeta - eta * r.x * r.x;
            vyy = zeta - eta * r.y * r.y;
            z = max(0.0,  r.y + vxx); w[1] = z * z; sum += w[1];
            z = max(0.0, -r.x + vyy); w[3] = z * z; sum += w[3];
            z = max(0.0, -r.y + vxx); w[5] = z * z; sum += w[5];
            z = max(0.0,  r.x + vyy); w[7] = z * z; sum += w[7];

            float g = exp(-3.125 * dot(v, v)) / max(sum, 1e-6);
            [unroll]
            for (int j = 0; j < 8; j++)
            {
                float wk = w[j] * g;
                m[j] += float4(c * wk, wk);
                s[j] += c * c * wk;
            }
        }
    }

    float4 result = 0.0;
    [unroll]
    for (int n = 0; n < 8; n++)
    {
        float wsum = max(m[n].w, 1e-6);
        float3 mean = m[n].rgb / wsum;
        float3 variance = abs(s[n] / wsum - mean * mean);
        float sigma2 = variance.r + variance.g + variance.b;
        // Clamped so the power can't overflow (which turned busy areas black).
        float wn = 1.0 / (1.0 + pow(min(hardness * 1000.0 * sigma2, 1e4), 0.5 * q));
        result += float4(mean * wn, wn);
    }
    float3 compressed = result.w > 1e-6 ? saturate(result.rgb / result.w) : GAT_Compress(max(GAT_Source(uv), 0.0));
    return compressed / max(1.0 - compressed, 1e-3);
}

// ------------------------------------------------------------------ lighting a paint height field

// Relights a canvas whose paint thickness is `height` (with screen-space slopes `slope`) from the
// scene's sun: thick paint catches light on the sun side and shadows on the far side, plus a little
// oily sheen. Returns a multiplier and an additive sheen.
float3 GAT_LightPaint(float3 col, float2 slope, float strength, float sheen)
{
    float3 n = normalize(float3(-slope * strength, 1.0));
    float3 l = normalize(_GAT_SunDirView.xyz);
    float diffuse = dot(n, l) - l.z;                 // 0 on flat canvas
    float3 h = normalize(l + float3(0.0, 0.0, 1.0));
    float spec = pow(saturate(dot(n, h)), 40.0) - pow(saturate(h.z), 40.0);
    float3 sunHue = GAT_Hue(max(_GAT_SunColor.rgb, 1e-3));
    return col * (1.0 + diffuse * 1.2) + max(spec, 0.0) * sheen * sunHue * max(dot(col, GAT_LUMA), 0.05);
}

// ------------------------------------------------------------------ the shared finish

float3 GAT_ApplyFinish(float3 col, float2 uv)
{
    if (_GAT_Finish.x < 0.5) return col;

    float lum = dot(col, GAT_LUMA);
    col = lerp(lum.xxx, col, _GAT_Finish.y);
    col = 0.18 * pow(max(col, 1e-5) / 0.18, _GAT_Finish.z);

    float lumG = dot(col, GAT_LUMA);
    float lumC = lumG / (1.0 + lumG);
    float shadowW = 1.0 - smoothstep(0.05, 0.35, lumC);
    float highlightW = smoothstep(0.35, 0.8, lumC);
    col = lerp(col, lumG * GAT_Hue(_GAT_ShadowTint.rgb), shadowW * _GAT_FinishGrade.x);
    col = lerp(col, lumG * GAT_Hue(_GAT_HighlightTint.rgb), highlightW * _GAT_FinishGrade.y);
    col *= lerp(float3(1.0, 1.0, 1.0), GAT_Hue(_GAT_VarnishTint.rgb), _GAT_Finish.w);

    // Distance haze (the sea counts as a surface, so it hazes into the horizon properly).
    if (_GAT_HasDepth > 0.5 || _GAT_Sea.x > 0.5)
    {
        GATSurface s = GAT_GetSurface(uv);
        float d01 = s.isSky > 0.5 ? 1.0 : smoothstep(_GAT_HazeRange.x, _GAT_HazeRange.y, s.distance);
        float haze = d01 * _GAT_FinishGrade.z * (s.isSky > 0.5 ? 0.3 : 1.0);
        float lumH = dot(col, GAT_LUMA);
        float3 hazed = lerp(lumH.xxx, lumH * GAT_Hue(_GAT_HazeTint.rgb), 0.6) * 1.05 + 0.01;
        col = lerp(col, hazed, haze);
    }

    float2 px = uv * _GAT_SourceSize.xy;
    float2 cq = px / _GAT_SourceSize.y * _GAT_CanvasVignette.y;
    float weave = sin(cq.x * 6.2831853) * sin(cq.y * 6.2831853);
    float grain = GAT_Hash(floor(px)) - 0.5;
    col *= 1.0 + _GAT_CanvasVignette.x * (weave * 0.35 + grain * 0.2);

    float vig = length((uv - 0.5) * float2(GAT_Aspect(), 1.0));
    col *= 1.0 - _GAT_CanvasVignette.z * smoothstep(0.25, 1.0, vig);
    return max(col, 0.0);
}

#endif
