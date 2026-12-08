using GAToolkit.Water;
using UnityEngine;

/// <summary>
/// The Photoreal Water sample's water: pushed towards photorealism while the rest of the scene is painted (the
/// camera's Paint Filter leaves the water out).
///
///   Every frame, as a water modifier (after the weather link), it deepens and desaturates the
///   sea colours of whatever state is showing, adds finer surface detail, keeps foam to the
///   biggest crests and makes the surface more reflective - so each phase keeps its character,
///   just more natural.
///   On Stylized Water 3's runtime material copy it sets finer ripples, stronger reflections at
///   grazing angles, little colour fringing, finer foam and a thin shoreline line.
///
/// Nothing changes Stylized Water 3's files: the water adapter works on a copy in Play mode.
/// </summary>
[DefaultExecutionOrder(1000)]
public class PhotorealWater : MonoBehaviour, IWaterModifier
{
    [SerializeField] private WaterManager waterManager;

    [Header("Colour")]
    [SerializeField, Range(0f, 1f), Tooltip("0 = the state's own colours, 1 = deep, natural sea colours.")]
    private float colourRealism = 0.75f;

    [SerializeField, Range(0f, 1f), Tooltip("How much colour the deep water keeps (real deep water is dark and fairly grey).")]
    private float deepSaturation = 0.5f;

    [SerializeField, Range(0.2f, 1f), Tooltip("Brightness of the deep water compared to the state's.")]
    private float deepBrightness = 0.55f;

    [Header("Surface")]
    [SerializeField, Range(0.5f, 4f), Tooltip("More small-scale surface detail (ripples on the waves).")]
    private float surfaceDetailScale = 1.8f;

    [SerializeField, Range(0f, 1f), Tooltip("How much of the state's foam is kept. Real seas only whitecap on the biggest crests.")]
    private float foamScale = 0.45f;

    [SerializeField, Range(0f, 1f), Tooltip("Minimum reflection strength (water is very reflective at grazing angles).")]
    private float minimumReflection = 0.9f;

    [SerializeField, Tooltip("Size of one tile of ripples, in metres. Smaller = finer, more realistic detail up close.")]
    private float rippleTileMetres = 12f;

    [SerializeField, Tooltip("Wave height (0-1 of the wave) where whitecaps start and where they're solid.")]
    private Vector2 whitecapHeight = new Vector2(0.72f, 0.98f);

    public int Order => 100;   // after the weather link (wind and rain) has had its say

    private static readonly int NormalTiling = Shader.PropertyToID("_NormalTiling");
    private static readonly int ReflectionFresnel = Shader.PropertyToID("_ReflectionFresnel");
    private static readonly int ReflectionDistortion = Shader.PropertyToID("_ReflectionDistortion");
    private static readonly int ReflectionBlur = Shader.PropertyToID("_ReflectionBlur");
    private static readonly int RefractionChromaticAberration = Shader.PropertyToID("_RefractionChromaticAberration");
    private static readonly int FoamClipping = Shader.PropertyToID("_FoamClipping");
    private static readonly int FoamCrestMinMaxHeight = Shader.PropertyToID("_FoamCrestMinMaxHeight");
    private static readonly int IntersectionClipping = Shader.PropertyToID("_IntersectionClipping");
    private static readonly int IntersectionLength = Shader.PropertyToID("_IntersectionLength");

    private bool registered;
    private Material lastMaterial;
    private float nextScan;

    void OnEnable()
    {
        if (waterManager == null) waterManager = FindFirstObjectByType<WaterManager>();
        if (waterManager != null)
        {
            waterManager.Register(this);
            registered = true;
        }
        else
        {
            Debug.LogWarning("[PhotorealWater] No WaterManager found, so the water colours and surface aren't adjusted.", this);
        }
    }

    void OnDisable()
    {
        if (registered && waterManager != null) waterManager.Unregister(this);
        registered = false;
        lastMaterial = null;
    }

    public void ModifyWater(ref ResolvedWater water)
    {
        water.DeepColor = Natural(water.DeepColor, deepSaturation, deepBrightness);
        water.ShallowColor = Natural(water.ShallowColor, Mathf.Lerp(deepSaturation, 1f, 0.4f), Mathf.Lerp(deepBrightness, 1f, 0.5f));
        water.HorizonColor = Natural(water.HorizonColor, 0.7f, 0.9f);
        water.SurfaceDetail *= surfaceDetailScale;
        water.FoamAmount *= foamScale;
        water.FoamStrength *= Mathf.Lerp(1f, foamScale, 0.5f);
        water.ReflectionStrength = Mathf.Max(water.ReflectionStrength, minimumReflection);
    }

    private Color Natural(Color c, float saturation, float brightness)
    {
        float lum = 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
        var grey = new Color(lum, lum, lum, c.a);
        Color target = Color.Lerp(grey, c, saturation) * brightness;
        target.a = c.a;
        return Color.Lerp(c, target, colourRealism);
    }

    void LateUpdate()
    {
        if (Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + 0.5f;

        foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            Material m = r.sharedMaterial;
            if (m == null || m.shader == null || !m.shader.name.Contains("Stylized Water 3")) continue;
            // Only the adapter's runtime copy - never Stylized Water 3's own material file.
            if (!m.name.Contains("(Runtime)") || m == lastMaterial) continue;
            ApplyMaterial(m);
            lastMaterial = m;
        }
    }

    private void ApplyMaterial(Material m)
    {
        float tiling = 1f / Mathf.Max(1f, rippleTileMetres);
        if (m.HasProperty(NormalTiling)) m.SetVector(NormalTiling, new Vector4(tiling, tiling, 0f, 0f));
        if (m.HasProperty(ReflectionFresnel)) m.SetFloat(ReflectionFresnel, 5f);
        if (m.HasProperty(ReflectionDistortion)) m.SetFloat(ReflectionDistortion, 0.3f);
        if (m.HasProperty(ReflectionBlur)) m.SetFloat(ReflectionBlur, 0f);
        if (m.HasProperty(RefractionChromaticAberration)) m.SetFloat(RefractionChromaticAberration, 0.15f);
        if (m.HasProperty(FoamClipping)) m.SetFloat(FoamClipping, 0.5f);
        if (m.HasProperty(FoamCrestMinMaxHeight))
            m.SetVector(FoamCrestMinMaxHeight, new Vector4(whitecapHeight.x, Mathf.Max(whitecapHeight.x + 0.01f, whitecapHeight.y), 0f, 0f));
        if (m.HasProperty(IntersectionClipping)) m.SetFloat(IntersectionClipping, 0.75f);
        if (m.HasProperty(IntersectionLength)) m.SetFloat(IntersectionLength, 0.8f);
    }
}
