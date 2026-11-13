using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GAToolkit.Rendering
{
    /// <summary>
    /// Finishes what a camera sees like a realistic Romantic oil painting - the sublime seascapes
    /// of Aivazovsky or Turner: real forms, smoothly blended paint, luminous light, deep darks.
    /// Everything is restyled at once (sky, water, weather, models), so nothing needs re-texturing.
    ///
    /// Fine detail is blended along the forms, so busy texture becomes flowing paint while edges
    /// stay crisp (the focus, e.g. the ship, keeps the most detail). Brush marks are faint; thick
    /// paint appears only on the brightest passages. Bright sky and foam glow, shadows go cool and
    /// lights warm, distance softens into haze, and a deep vignette frames it. Screen-space UI
    /// (overlay canvases) stays crisp.
    ///
    /// Add it to the camera; no renderer or project settings need changing. URP only.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Rendering/Painterly Camera")]
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    [ExecuteAlways]
    public class PainterlyCamera : MonoBehaviour
    {
        #region Inspector

        [Tooltip("The painterly shader (Hidden/GA/Painterly). Filled in automatically; keep it assigned so builds include it.")]
        [SerializeField] private Shader shader;

        [Header("Focus (kept most detailed)")]
        [Tooltip("What the painting is 'about' - it keeps the most detail (e.g. the ship). Empty = the centre of the screen.")]
        public Transform focus;

        [Range(0f, 1f), Tooltip("Size of the detailed area, as a fraction of the screen height.")]
        public float focusRadius = 0.15f;

        [Range(0.01f, 1f), Tooltip("How gradually the focus blends into the rest.")]
        public float focusSoftness = 0.25f;

        [Range(0f, 1f), Tooltip("How much less paint-blending the focus gets. 1 = the focus keeps all its render detail.")]
        public float focusDetail = 0.6f;

        [Header("Paint")]
        [Range(0f, 30f), Tooltip("How far fine detail is blended along the forms, in pixels (at 1080p). Turns busy texture (water ripples, noise) into smooth, flowing oil paint while edges stay crisp. 0 = the raw render.")]
        public float paintBlend = 10f;

        [Range(0f, 2f), Tooltip("Re-sharpens the real edges of forms (wave crests, cloud edges, hulls), like a painter's clean contours.")]
        public float edgeDetail = 0.6f;

        [Range(0f, 1f), Tooltip("Faint brush marks running along the forms.")]
        public float brushGrain = 0.35f;

        [Range(2f, 30f), Tooltip("Size of the brush marks, in pixels (at 1080p).")]
        public float brushGrainSize = 7f;

        [Range(-180f, 180f), Tooltip("Direction of the brush marks where the image is flat (open sky, calm water), in degrees.")]
        public float flatAreaStrokeAngle = 15f;

        [Range(0f, 1f), Tooltip("Thick paint on the brightest passages (foam, lit cloud) - highlights laid on with a loaded brush.")]
        public float impasto = 0.5f;

        [Range(-180f, 180f), Tooltip("Direction the thick paint is lit from, in degrees (0 = from the right, 90 = from above).")]
        public float impastoLightAngle = 125f;

        [Header("Light")]
        [Range(0f, 2f), Tooltip("Luminous glow spreading from bright sky and foam - light breaking through the storm.")]
        public float glow = 0.6f;

        [Range(0f, 1f), Tooltip("How bright something must be to glow.")]
        public float glowThreshold = 0.55f;

        [Range(0.01f, 0.2f), Tooltip("How far the glow spreads, as a fraction of the screen height.")]
        public float glowRadius = 0.06f;

        [Tooltip("Colour of the glow (warm sunlight through cloud).")]
        public Color glowTint = new Color(1f, 0.9f, 0.72f, 1f);

        [Header("Colour")]
        [Tooltip("Colour the shadows lean towards (cool sea-green blue in storm paintings).")]
        public Color shadowTint = new Color(0.16f, 0.3f, 0.32f, 1f);

        [Range(0f, 1f), Tooltip("How far the shadows lean towards the shadow tint.")]
        public float shadowTintStrength = 0.35f;

        [Tooltip("Colour the lights lean towards (warm cream).")]
        public Color highlightTint = new Color(1f, 0.93f, 0.78f, 1f);

        [Range(0f, 1f), Tooltip("How far the lights lean towards the highlight tint.")]
        public float highlightTintStrength = 0.35f;

        [Tooltip("Colour of an aged varnish over everything.")]
        public Color varnishTint = new Color(1f, 0.93f, 0.8f, 1f);

        [Range(0f, 1f), Tooltip("How much the varnish tints the whole picture.")]
        public float varnish = 0.1f;

        [Range(0f, 2f), Tooltip("1 = unchanged. Below 1 = muted colour.")]
        public float saturation = 0.95f;

        [Range(0.5f, 2f), Tooltip("1 = unchanged. Above 1 = deeper darks and brighter lights (chiaroscuro).")]
        public float contrast = 1.3f;

        [Header("Atmosphere")]
        [Tooltip("Colour distance softens into.")]
        public Color hazeTint = new Color(0.8f, 0.85f, 0.82f, 1f);

        [Range(0f, 1f), Tooltip("How much distance softens into haze (needs the camera's depth texture, on by default in URP).")]
        public float haze = 0.35f;

        [Tooltip("Haze starts at x metres from the camera and is full by y metres.")]
        public Vector2 hazeDistance = new Vector2(30f, 300f);

        [Header("Canvas and frame")]
        [Range(0f, 1f), Tooltip("How much the canvas weave shows through.")]
        public float canvasStrength = 0.05f;

        [Range(50f, 800f), Tooltip("Threads across the screen height.")]
        public float canvasThreads = 320f;

        [Range(0f, 1f), Tooltip("Darkening towards the corners (both reference paintings have deep, dark edges).")]
        public float vignette = 0.55f;

        [Header("Quality")]
        [Range(1, 4), Tooltip("Form directions are worked out at 1/this resolution. Higher = faster, smoother flow.")]
        public int directionDownsample = 2;

        [Tooltip("Also paint the Scene view (handy while setting up).")]
        public bool showInSceneView = false;

        #endregion

        private Camera cam;
        private Material material;
        private PainterlyPass pass;

        // Diagnostics: so a look that silently isn't drawing says why in the Console.
        private int lastRecordedFrame = -1000;
        private float enabledAt;
        private bool warnedNotRendering;
        private string skipReason;

        /// <summary>True when the painting was drawn in the last couple of frames.</summary>
        public bool IsRendering => Time.frameCount - lastRecordedFrame <= 2;

        /// <summary>Called by the pass each frame it paints.</summary>
        internal void MarkRendered() => lastRecordedFrame = Time.frameCount;

        /// <summary>Called by the pass when it can't paint this frame, with the reason.</summary>
        internal void MarkSkipped(string reason) => skipReason = reason;

        void Update()
        {
            if (!Application.isPlaying || warnedNotRendering || IsRendering) return;
            if (Time.unscaledTime - enabledAt < 1f) return;
            warnedNotRendering = true;
            Debug.LogWarning("[PainterlyCamera] The painting look is on but hasn't drawn anything. " +
                (skipReason ?? (material == null
                    ? "Its shader is missing."
                    : "Its pass never ran - check this is a URP camera with a URP renderer (Render Graph on).")), this);
        }

        /// <summary>Where the focus is on screen (0-1, bottom-left origin), for the camera being rendered.</summary>
        internal Vector2 FocusOnScreen(Camera rendering)
        {
            if (focus == null || rendering == null) return new Vector2(0.5f, 0.5f);
            Vector3 v = rendering.WorldToViewportPoint(focus.position);
            return v.z > 0f ? new Vector2(v.x, v.y) : new Vector2(0.5f, 0.5f);
        }

        /// <summary>Turns the look on or off (for a UI button's On Click).</summary>
        public void Toggle() => enabled = !enabled;

        void OnEnable()
        {
            cam = GetComponent<Camera>();
            if (shader == null) shader = Shader.Find("Hidden/GA/Painterly");
            if (shader == null)
            {
                Debug.LogWarning("[PainterlyCamera] Shader 'Hidden/GA/Painterly' not found.", this);
                return;
            }
            if (!shader.isSupported)
                Debug.LogError("[PainterlyCamera] The shader 'Hidden/GA/Painterly' failed to compile or isn't supported on this GPU. " +
                               "Select it in the Project window to see its errors.", shader);
            material = CoreUtils.CreateEngineMaterial(shader);
            pass = new PainterlyPass(this, material);
            enabledAt = Time.unscaledTime;
            warnedNotRendering = false;
            skipReason = null;
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        }

        void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            CoreUtils.Destroy(material);
            material = null;
            pass = null;
        }

        void OnValidate()
        {
            if (shader == null) shader = Shader.Find("Hidden/GA/Painterly");
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
        {
            if (pass == null || material == null) return;
            bool isOurs = rendering == cam;
            bool isSceneView = showInSceneView && rendering.cameraType == CameraType.SceneView;
            if (!isOurs && !isSceneView) return;

            var data = rendering.GetUniversalAdditionalCameraData();
            if (data == null || data.scriptableRenderer == null) return;
            data.scriptableRenderer.EnqueuePass(pass);
        }
    }
}
