using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The Graphic Look sample - the parts that live in the world rather than on the camera
/// (the camera adds the outlines and highlight bloom; see GraphicOutlineCamera):
///
///   Water   Stylized Water 3 gets brushstroke normals (thick, directional strokes / palette-knife
///           scrapes instead of ripples), a hard-edged solid-white brushstroke foam pattern, more
///           crest foam and hard intersection foam - so the water reads as painted while it moves in
///           3D, instead of a 2D filter over the screen.
///   Lightning  COZY's lightning trails are redrawn as a stark, jagged, hard-edged line that is bright
///           enough to be the only thing (besides lamps) that blooms.
///   Rain    COZY's rain becomes long, nearly opaque slanted scratches.
///
/// Everything is done at runtime on copies and scene instances: no COZY or Stylized Water 3 files
/// are changed, and the textures are generated here, so the sample adds no image files.
/// Play mode only.
/// </summary>
[DefaultExecutionOrder(1000)]   // after the water adapter, so its per-frame values are already in
public class GraphicLook : MonoBehaviour
{
    [Tooltip("The hard-edged particle shader (GA/Examples/Hard Edged Particle). Keep it assigned so builds include it.")]
    [SerializeField] private Shader hardEdgedShader;

    [Header("Water (Stylized Water 3)")]
    [SerializeField] private bool paintWater = true;

    [SerializeField, Range(0f, 8f), Tooltip("How strongly the brushstroke normals shape the light on the water.")]
    private float brushRelief = 3f;

    [SerializeField, Tooltip("Size of one tile of brushstrokes on the water, in metres.")]
    private float brushTileMetres = 40f;

    [SerializeField, Range(-180f, 180f), Tooltip("Direction the strokes run on the water, in degrees (world yaw).")]
    private float strokeDirection = 0f;

    [SerializeField, Tooltip("Size of one tile of the foam strokes, in metres.")]
    private float foamTileMetres = 9f;

    [SerializeField, Tooltip("Wave height (0-1 of the wave) where crest foam starts and where it's solid. Lower = more crest foam.")]
    private Vector2 crestFoamHeight = new Vector2(0.3f, 0.6f);

    [SerializeField, Range(0f, 1f), Tooltip("Cuts the soft edges off the foam: higher = harder, more solid strokes.")]
    private float foamHardness = 0.45f;

    [SerializeField] private Color foamColour = new Color(0.97f, 0.96f, 0.92f, 1f);

    [SerializeField, Range(0.1f, 6f), Tooltip("How far intersection foam reaches out from the shore and hulls, in metres.")]
    private float intersectionFoamLength = 2.2f;

    [Header("Lightning (COZY)")]
    [SerializeField] private bool restyleLightning = true;

    [SerializeField, ColorUsage(false, true), Tooltip("Lightning colour - HDR, bright enough to be the only thing that blooms.")]
    private Color lightningColour = new Color(6f, 6.2f, 7f, 1f);

    [SerializeField, Range(0.5f, 4f), Tooltip("Width of the lightning stroke.")]
    private float lightningWidth = 1.2f;

    [Header("Rain (COZY)")]
    [SerializeField] private bool restyleRain = true;

    [SerializeField] private Color rainColour = new Color(0.78f, 0.8f, 0.82f, 1f);

    [SerializeField, Range(0f, 1f), Tooltip("Rain opacity (the default rain is very faint).")]
    private float rainOpacity = 0.85f;

    [SerializeField, Range(0f, 0.3f), Tooltip("How much the streaks stretch with their speed: longer = heavier, etched rain.")]
    private float rainStretch = 0.12f;

    [SerializeField, Tooltip("Flip if the rain scratches come out sideways (stretched particles run along the texture's width).")]
    private bool rainAlongTextureWidth = true;

    // Stylized Water 3 material properties (not ones the water adapter drives each frame).
    private static readonly int BumpMap = Shader.PropertyToID("_BumpMap");
    private static readonly int BumpMapLarge = Shader.PropertyToID("_BumpMapLarge");
    private static readonly int NormalTiling = Shader.PropertyToID("_NormalTiling");
    private static readonly int NormalSubTiling = Shader.PropertyToID("_NormalSubTiling");
    private static readonly int FoamTex = Shader.PropertyToID("_FoamTex");
    private static readonly int FoamTiling = Shader.PropertyToID("_FoamTiling");
    private static readonly int FoamSubTiling = Shader.PropertyToID("_FoamSubTiling");
    private static readonly int FoamClipping = Shader.PropertyToID("_FoamClipping");
    private static readonly int FoamColor = Shader.PropertyToID("_FoamColor");
    private static readonly int FoamCrestMinMaxHeight = Shader.PropertyToID("_FoamCrestMinMaxHeight");
    private static readonly int IntersectionNoise = Shader.PropertyToID("_IntersectionNoise");
    private static readonly int IntersectionLength = Shader.PropertyToID("_IntersectionLength");
    private static readonly int IntersectionClipping = Shader.PropertyToID("_IntersectionClipping");
    private static readonly int IntersectionSharp = Shader.PropertyToID("_IntersectionSharp");
    private static readonly int IntersectionColor = Shader.PropertyToID("_IntersectionColor");

    // Hard-edged particle shader properties.
    private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
    private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    private static readonly int Cutoff = Shader.PropertyToID("_Cutoff");
    private static readonly int Opacity = Shader.PropertyToID("_Opacity");
    private static readonly int VertexAlpha = Shader.PropertyToID("_VertexAlpha");
    private static readonly int SrcBlend = Shader.PropertyToID("_SrcBlend");
    private static readonly int DstBlend = Shader.PropertyToID("_DstBlend");

    private Texture2D brushNormals;
    private Texture2D foamStrokes;
    private Texture2D lightningTexture;
    private Texture2D rainTexture;
    private Material lightningMaterial;
    private Material rainMaterial;

    private readonly List<Material> paintedWater = new List<Material>();
    private readonly HashSet<ParticleSystemRenderer> restyled = new HashSet<ParticleSystemRenderer>();
    private float nextScan;

    void Start()
    {
        if (hardEdgedShader == null) hardEdgedShader = Shader.Find("GA/Examples/Hard Edged Particle");

        brushNormals = MakeBrushNormals(512, 11);
        foamStrokes = MakeFoamStrokes(512, 23);
        lightningTexture = MakeLightning(256, 32, 37);
        rainTexture = MakeRain(64, 41, rainAlongTextureWidth);

        if (hardEdgedShader != null)
        {
            lightningMaterial = new Material(hardEdgedShader) { name = "GA Lightning (graphic)" };
            lightningMaterial.SetTexture(BaseMap, lightningTexture);
            lightningMaterial.SetFloat(Cutoff, 0.5f);
            lightningMaterial.SetFloat(Opacity, 1f);
            lightningMaterial.SetFloat(VertexAlpha, 1f);
            lightningMaterial.SetFloat(SrcBlend, (float)UnityEngine.Rendering.BlendMode.One);
            lightningMaterial.SetFloat(DstBlend, (float)UnityEngine.Rendering.BlendMode.One);

            rainMaterial = new Material(hardEdgedShader) { name = "GA Rain (graphic)" };
            rainMaterial.SetTexture(BaseMap, rainTexture);
            rainMaterial.SetFloat(Cutoff, 0.5f);
            rainMaterial.SetFloat(VertexAlpha, 0.25f);
            rainMaterial.SetFloat(SrcBlend, (float)UnityEngine.Rendering.BlendMode.One);
            rainMaterial.SetFloat(DstBlend, (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        }
        else
        {
            Debug.LogWarning("[GraphicLook] Shader 'GA/Examples/Hard Edged Particle' not found - lightning and rain keep COZY's look.", this);
        }
    }

    void LateUpdate()
    {
        if (lightningMaterial != null)
        {
            lightningMaterial.SetColor(BaseColor, lightningColour);
            rainMaterial.SetColor(BaseColor, rainColour);
            rainMaterial.SetFloat(Opacity, rainOpacity);
        }

        if (Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + 0.2f;   // COZY spawns lightning and rain as it goes
        if (paintWater) PaintWater();
        RestyleParticles();
    }

    void OnDestroy()
    {
        Destroy(brushNormals);
        Destroy(foamStrokes);
        Destroy(lightningTexture);
        Destroy(rainTexture);
        if (lightningMaterial != null) Destroy(lightningMaterial);
        if (rainMaterial != null) Destroy(rainMaterial);
    }

    // ------------------------------------------------------------------ water

    private void PaintWater()
    {
        foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            Material m = r.sharedMaterial;
            if (m == null || m.shader == null || !m.shader.name.Contains("Stylized Water 3")) continue;
            // The water adapter swaps in its own runtime copy; only ever paint copies, never SW3's file.
            if (!m.name.Contains("(Runtime)") && !m.name.Contains("(Graphic)"))
            {
                m = new Material(m) { name = m.name + " (Graphic)" };
                r.sharedMaterial = m;
            }
            ApplyWaterLook(m);
            if (!paintedWater.Contains(m)) paintedWater.Add(m);
        }
    }

    private void ApplyWaterLook(Material m)
    {
        float normalTiling = 1f / Mathf.Max(1f, brushTileMetres);
        float foamTiling = 1f / Mathf.Max(0.5f, foamTileMetres);

        if (m.HasProperty(BumpMap)) m.SetTexture(BumpMap, brushNormals);
        if (m.HasProperty(BumpMapLarge)) m.SetTexture(BumpMapLarge, brushNormals);
        if (m.HasProperty(NormalTiling)) m.SetVector(NormalTiling, new Vector4(normalTiling, normalTiling, 0f, 0f));
        if (m.HasProperty(NormalSubTiling)) m.SetFloat(NormalSubTiling, 0.6f);

        if (m.HasProperty(FoamTex)) m.SetTexture(FoamTex, foamStrokes);
        if (m.HasProperty(FoamTiling)) m.SetVector(FoamTiling, new Vector4(foamTiling, foamTiling, 0f, 0f));
        if (m.HasProperty(FoamSubTiling)) m.SetFloat(FoamSubTiling, 0.5f);
        if (m.HasProperty(FoamClipping)) m.SetFloat(FoamClipping, foamHardness);
        if (m.HasProperty(FoamColor)) m.SetColor(FoamColor, new Color(foamColour.r, foamColour.g, foamColour.b, 1f));
        if (m.HasProperty(FoamCrestMinMaxHeight)) m.SetVector(FoamCrestMinMaxHeight, new Vector4(crestFoamHeight.x, Mathf.Max(crestFoamHeight.x + 0.01f, crestFoamHeight.y), 0f, 0f));

        if (m.HasProperty(IntersectionNoise)) m.SetTexture(IntersectionNoise, foamStrokes);
        if (m.HasProperty(IntersectionLength)) m.SetFloat(IntersectionLength, intersectionFoamLength);
        if (m.HasProperty(IntersectionClipping)) m.SetFloat(IntersectionClipping, Mathf.Max(0.35f, foamHardness));
        if (m.HasProperty(IntersectionSharp)) m.SetFloat(IntersectionSharp, 1f);
        if (m.HasProperty(IntersectionColor)) m.SetColor(IntersectionColor, new Color(foamColour.r, foamColour.g, foamColour.b, 1f));
    }

    // ------------------------------------------------------------------ lightning and rain

    private void RestyleParticles()
    {
        if (lightningMaterial == null) return;
        foreach (var r in FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None))
        {
            if (restyled.Contains(r)) continue;

            // COZY's lightning: a particle with a trail drawn with its "Lightning" material.
            if (restyleLightning && r.trailMaterial != null && r.trailMaterial.name.StartsWith("Lightning"))
            {
                r.trailMaterial = lightningMaterial;
                var ps = r.GetComponent<ParticleSystem>();
                if (ps != null)
                {
                    var trails = ps.trails;
                    trails.widthOverTrailMultiplier = trails.widthOverTrailMultiplier * lightningWidth;
                }
                restyled.Add(r);
                continue;
            }

            // COZY's rain: stretched particles drawn with its "Rain" material (not the splashes or mist).
            Material m = r.sharedMaterial;
            if (restyleRain && m != null && m.name.StartsWith("Rain") && !m.name.Contains("Impact") && !m.name.Contains("Mist")
                && r.renderMode == ParticleSystemRenderMode.Stretch)
            {
                r.sharedMaterial = rainMaterial;
                r.velocityScale = rainStretch;
                r.lengthScale = Mathf.Max(r.lengthScale, 1f);
                restyled.Add(r);
            }
        }
        restyled.RemoveWhere(r => r == null);
    }

    // ------------------------------------------------------------------ generated textures

    // Thick, directional brushstrokes / palette-knife scrapes as a tiling normal map: each stroke
    // has bristle ridges, paint piled up at its edges, and is thicker where the brush landed.
    private Texture2D MakeBrushNormals(int size, int seed)
    {
        var rng = new System.Random(seed);
        var height = new float[size * size];
        float baseAngle = strokeDirection * Mathf.Deg2Rad;
        int count = 420;
        for (int i = 0; i < count; i++)
        {
            float cx = (float)rng.NextDouble() * size;
            float cy = (float)rng.NextDouble() * size;
            float angle = baseAngle + ((float)rng.NextDouble() - 0.5f) * 0.6f;
            float length = size * (0.12f + 0.16f * (float)rng.NextDouble());
            float width = size * (0.018f + 0.022f * (float)rng.NextDouble());
            float bristles = 5f + 6f * (float)rng.NextDouble();
            float phase = (float)rng.NextDouble() * 6.2831853f;
            bool knife = rng.NextDouble() < 0.3;   // palette-knife scrape: flat, with sharp ridges at the edges
            DrawStroke(height, size, cx, cy, angle, length, width, (a, b, edge) =>
            {
                float across = b / width + 0.5f;
                float ridge = Mathf.SmoothStep(0.55f, 1f, edge) * (knife ? 0.8f : 0.4f);
                float bristle = knife ? 0.15f : 0.35f * (0.5f + 0.5f * Mathf.Sin(across * bristles * 6.2831853f + phase));
                float load = Mathf.Lerp(1f, 0.6f, (a / (length * 0.5f) + 1f) * 0.5f);
                return (0.35f + bristle + ridge) * load;
            });
        }

        var pixels = new Color32[size * size];
        float strength = 2.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = height[Wrap(x + 1, y, size)] - height[Wrap(x - 1, y, size)];
            float dy = height[Wrap(x, y + 1, size)] - height[Wrap(x, y - 1, size)];
            var n = new Vector3(-dx * strength, -dy * strength, 1f).normalized;
            pixels[y * size + x] = new Color32((byte)((n.x * 0.5f + 0.5f) * 255f), (byte)((n.y * 0.5f + 0.5f) * 255f),
                                               (byte)((n.z * 0.5f + 0.5f) * 255f), 255);
        }
        // The relief slider scales the normal strength in the texture itself (SW3's own strength is
        // driven by the sea state each frame).
        if (!Mathf.Approximately(brushRelief, 1f))
        {
            for (int i = 0; i < pixels.Length; i++)
            {
                var p = pixels[i];
                var n = new Vector3(p.r / 127.5f - 1f, p.g / 127.5f - 1f, p.b / 127.5f - 1f);
                n = new Vector3(n.x * brushRelief, n.y * brushRelief, Mathf.Max(0.05f, n.z)).normalized;
                pixels[i] = new Color32((byte)((n.x * 0.5f + 0.5f) * 255f), (byte)((n.y * 0.5f + 0.5f) * 255f),
                                        (byte)((n.z * 0.5f + 0.5f) * 255f), 255);
            }
        }
        return MakeTexture(size, size, pixels, "GA Brushstroke Normals", linear: true, TextureWrapMode.Repeat);
    }

    // Hard-edged, solid white brushstrokes for foam: each stroke is one flat value (so SW3 dissolves
    // whole strokes in and out), with dry-brush gaps where the bristles run out.
    private Texture2D MakeFoamStrokes(int size, int seed)
    {
        var rng = new System.Random(seed);
        var value = new float[size * size];
        float baseAngle = strokeDirection * Mathf.Deg2Rad;
        for (int i = 0; i < 260; i++)
        {
            float cx = (float)rng.NextDouble() * size;
            float cy = (float)rng.NextDouble() * size;
            float angle = baseAngle + ((float)rng.NextDouble() - 0.5f) * 0.9f;
            float length = size * (0.08f + 0.14f * (float)rng.NextDouble());
            float width = size * (0.015f + 0.025f * (float)rng.NextDouble());
            float v = 0.5f + 0.5f * (float)rng.NextDouble();
            float bristles = 6f + 6f * (float)rng.NextDouble();
            float phase = (float)rng.NextDouble() * 100f;
            DrawStroke(value, size, cx, cy, angle, length, width, (a, b, edge) =>
            {
                float across = b / width + 0.5f;
                float along01 = (a / (length * 0.5f) + 1f) * 0.5f;
                float bristle = Mathf.PerlinNoise(across * bristles, phase);
                // Dry brush: towards the end of the stroke, the weaker bristles leave gaps.
                return bristle < along01 * 0.7f - 0.1f ? -1f : v;
            });
        }
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            byte b = (byte)(Mathf.Clamp01(value[i]) * 255f);
            pixels[i] = new Color32(b, b, b, 255);
        }
        return MakeTexture(size, size, pixels, "GA Brushstroke Foam", linear: true, TextureWrapMode.Repeat);
    }

    // A stark, jagged lightning line along the texture's width (trails run along U), hard alpha.
    private static Texture2D MakeLightning(int width, int height, int seed)
    {
        var rng = new System.Random(seed);
        var pixels = new Color32[width * height];
        float y = height * 0.5f;
        float slope = 0f;
        for (int x = 0; x < width; x++)
        {
            if (x % 9 == 0) slope = ((float)rng.NextDouble() - 0.5f) * 2.2f;   // sharp kinks
            y = Mathf.Clamp(y + slope, height * 0.25f, height * 0.75f);
            float taper = Mathf.Min(1f, Mathf.Min(x, width - 1 - x) / 12f);
            float half = (2.2f + (float)rng.NextDouble() * 1.2f) * Mathf.Max(0.35f, taper);
            for (int py = 0; py < height; py++)
            {
                bool inside = Mathf.Abs(py + 0.5f - y) <= half;
                pixels[py * width + x] = inside ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
            }
        }
        return MakeTexture(width, height, pixels, "GA Lightning Stroke", linear: false, TextureWrapMode.Clamp);
    }

    // A thin, slanted pencil scratch with broken grain, hard alpha.
    private static Texture2D MakeRain(int size, int seed, bool alongWidth)
    {
        var rng = new System.Random(seed);
        var pixels = new Color32[size * size];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, 0);
        for (int t = 3; t < size - 3; t++)
        {
            float along01 = (t - 3f) / (size - 7f);
            float half = Mathf.Lerp(0.6f, 1.6f, Mathf.Sin(along01 * Mathf.PI));
            float centre = size * 0.5f + (along01 - 0.5f) * 3f;   // a slight slant
            if (rng.NextDouble() < 0.12) continue;                 // pencil grain: small breaks
            for (int s = 0; s < size; s++)
            {
                if (Mathf.Abs(s + 0.5f - centre) > half) continue;
                int x = alongWidth ? t : s;
                int y = alongWidth ? s : t;
                pixels[y * size + x] = new Color32(255, 255, 255, 255);
            }
        }
        return MakeTexture(size, size, pixels, "GA Rain Scratch", linear: false, TextureWrapMode.Clamp);
    }

    private delegate float StrokeProfile(float along, float across, float edge01);

    // Draws one stroke into a tiling field (wrapping at the edges). The profile returns the value at
    // a point (along/across the stroke in pixels, edge01 = how close to the stroke's side); a
    // negative value leaves the field untouched. Later strokes paint over earlier ones.
    private static void DrawStroke(float[] field, int size, float cx, float cy, float angle, float length, float width, StrokeProfile profile)
    {
        float ca = Mathf.Cos(angle), sa = Mathf.Sin(angle);
        int r = Mathf.CeilToInt(length * 0.5f + width);
        for (int oy = -r; oy <= r; oy++)
        for (int ox = -r; ox <= r; ox++)
        {
            float a = ox * ca + oy * sa;
            float b = -ox * sa + oy * ca;
            float halfL = length * 0.5f;
            if (Mathf.Abs(a) > halfL) continue;
            float t = Mathf.Abs(a) / halfL;
            float halfW = width * 0.5f * Mathf.Sqrt(Mathf.Max(0f, 1f - t * t * t * t));
            if (Mathf.Abs(b) > halfW) continue;
            float v = profile(a, b, halfW > 0f ? Mathf.Abs(b) / halfW : 1f);
            if (v < 0f) continue;
            field[Wrap(Mathf.FloorToInt(cx) + ox, Mathf.FloorToInt(cy) + oy, size)] = v;
        }
    }

    private static int Wrap(int x, int y, int size)
    {
        x = ((x % size) + size) % size;
        y = ((y % size) + size) % size;
        return y * size + x;
    }

    private static Texture2D MakeTexture(int width, int height, Color32[] pixels, string name, bool linear, TextureWrapMode wrap)
    {
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, true, linear)
        {
            name = name,
            wrapMode = wrap,
            filterMode = FilterMode.Bilinear,
            anisoLevel = 4,
            hideFlags = HideFlags.DontSave,
        };
        tex.SetPixels32(pixels);
        tex.Apply(true, false);
        return tex;
    }
}
