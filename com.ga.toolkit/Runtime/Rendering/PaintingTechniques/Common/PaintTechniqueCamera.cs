using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GAToolkit.Rendering.PaintingTechniques
{
    /// <summary>
    /// The finishing grade every painting technique shares, so the techniques can be compared
    /// fairly: same colour treatment, only the paint handling differs.
    /// </summary>
    [Serializable]
    public class PaintFinish
    {
        [Tooltip("Apply the finishing grade (tints, contrast, haze, canvas, vignette).")]
        public bool enabled = true;

        [Range(0f, 2f), Tooltip("1 = unchanged. Below 1 = muted colour.")]
        public float saturation = 0.95f;

        [Range(0.5f, 2f), Tooltip("1 = unchanged. Above 1 = deeper darks and brighter lights (chiaroscuro).")]
        public float contrast = 1.25f;

        [Tooltip("Colour the shadows lean towards (cool sea-green in storm paintings).")]
        public Color shadowTint = new Color(0.16f, 0.3f, 0.32f, 1f);

        [Range(0f, 1f)] public float shadowTintStrength = 0.35f;

        [Tooltip("Colour the lights lean towards (warm cream).")]
        public Color highlightTint = new Color(1f, 0.93f, 0.78f, 1f);

        [Range(0f, 1f)] public float highlightTintStrength = 0.35f;

        [Tooltip("Colour of an aged varnish over everything.")]
        public Color varnishTint = new Color(1f, 0.93f, 0.8f, 1f);

        [Range(0f, 1f)] public float varnish = 0.1f;

        [Tooltip("Colour distance softens into.")]
        public Color hazeTint = new Color(0.8f, 0.85f, 0.82f, 1f);

        [Range(0f, 1f), Tooltip("How much distance softens into haze (needs the camera depth texture).")]
        public float haze = 0.3f;

        [Tooltip("Haze starts at x metres and is full by y metres.")]
        public Vector2 hazeDistance = new Vector2(30f, 300f);

        [Range(0f, 1f), Tooltip("How much the canvas weave shows through.")]
        public float canvas = 0.05f;

        [Range(50f, 800f), Tooltip("Canvas threads across the screen height.")]
        public float canvasThreads = 320f;

        [Range(0f, 1f), Tooltip("Darkening towards the corners.")]
        public float vignette = 0.5f;
    }

    /// <summary>
    /// Shared plumbing for the painting-technique experiments: finds the shader, makes the material,
    /// injects the technique's render pass into this camera (URP Render Graph), and fills in what the
    /// techniques have in common - the focus, the sea surface, the sun from COZY (or whatever the
    /// scene's sun is), and the finishing grade.
    ///
    /// The sea: Stylized Water 3 is transparent, so the camera depth texture holds the seabed, not the
    /// water. Every technique therefore treats the sea as a flat plane at <see cref="seaLevel"/>
    /// wherever that plane is nearer than the depth texture - good enough for distance, haze and
    /// stroke direction.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [ExecuteAlways]
    public abstract class PaintTechniqueCamera : MonoBehaviour
    {
        [Tooltip("The technique's shader. Filled in automatically; keep it assigned so builds include it.")]
        [SerializeField] protected Shader shader;

        [Header("Scene")]
        [Tooltip("What the painting is 'about' - it keeps the most detail (e.g. the ship). Empty = no focus.")]
        public Transform focus;

        [Range(0f, 1f), Tooltip("Size of the detailed area, as a fraction of the screen height.")]
        public float focusRadius = 0.15f;

        [Range(0.01f, 1f), Tooltip("How gradually the focus blends into the rest.")]
        public float focusSoftness = 0.25f;

        [Range(0f, 1f), Tooltip("How much finer the paint is in the focus. 1 = the focus keeps all its render detail.")]
        public float focusDetail = 0.6f;

        [Tooltip("Treat a flat plane at Sea Level as the water surface (Stylized Water 3 doesn't write depth).")]
        public bool hasSea = true;

        [Tooltip("Height of the water surface, in metres.")]
        public float seaLevel = 0f;

        [Range(-180f, 180f), Tooltip("Direction the wave crests run across the sea, in degrees (world yaw; 0 = along +X). Strokes on the water follow it.")]
        public float seaStrokeYaw = 0f;

        [Range(0f, 1f), Tooltip("On the water: 0 = strokes follow the image (ripples), 1 = strokes follow the wave crests. The painters' sea is laid in long strokes along the swell.")]
        public float seaStrokesFromWaves = 0.8f;

        [Tooltip("The sun. Empty = the scene's sun (COZY's), or the brightest directional light.")]
        public Light sun;

        public PaintFinish finish = new PaintFinish();

        [Tooltip("Also paint the Scene view (handy while setting up). Needs Paint In Edit Mode outside Play mode.")]
        public bool showInSceneView = false;

        [Tooltip("Paint the Game and Scene views without pressing Play. Off by default: some techniques are heavy, " +
                 "and running them as soon as a scene opens can hang the GPU.")]
        public bool paintInEditMode = false;

        /// <summary>Name of the technique's shader, for Shader.Find.</summary>
        protected abstract string ShaderName { get; }

        /// <summary>Makes the technique's render pass (called on enable).</summary>
        internal abstract PaintTechniquePass CreatePass(Material material);

        private Camera cam;
        private Material material;
        private PaintTechniquePass pass;
        private Light cachedSun;
        private float nextSunSearch;

        private int lastRecordedFrame = -1000;
        private float enabledAt;
        private bool warnedNotRendering;
        private string skipReason;

        /// <summary>True when the painting was drawn in the last couple of frames.</summary>
        public bool IsRendering => Time.frameCount - lastRecordedFrame <= 2;

        internal void MarkRendered() => lastRecordedFrame = Time.frameCount;
        internal void MarkSkipped(string reason) => skipReason = reason;

        /// <summary>Turns the look on or off (for a UI button's On Click).</summary>
        public void Toggle() => enabled = !enabled;

        protected virtual void OnEnable()
        {
            cam = GetComponent<Camera>();
            if (shader == null) shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                Debug.LogWarning($"[{GetType().Name}] Shader '{ShaderName}' not found.", this);
                return;
            }
            if (!shader.isSupported)
                Debug.LogError($"[{GetType().Name}] The shader '{ShaderName}' failed to compile or isn't supported on this GPU. " +
                               "Select it in the Project window to see its errors.", shader);
            material = CoreUtils.CreateEngineMaterial(shader);
            pass = CreatePass(material);
            enabledAt = Time.unscaledTime;
            warnedNotRendering = false;
            skipReason = null;
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        }

        protected virtual void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            CoreUtils.Destroy(material);
            material = null;
            pass = null;
        }

        protected virtual void OnValidate()
        {
            if (shader == null) shader = Shader.Find(ShaderName);
        }

        protected virtual void Update()
        {
            if (!Application.isPlaying || warnedNotRendering || IsRendering) return;
            if (Time.unscaledTime - enabledAt < 1f) return;
            warnedNotRendering = true;
            Debug.LogWarning($"[{GetType().Name}] The painting look is on but hasn't drawn anything. " +
                (skipReason ?? (material == null
                    ? "Its shader is missing."
                    : "Its pass never ran - check this is a URP camera with a URP renderer (Render Graph on).")), this);
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera rendering)
        {
            if (pass == null || material == null) return;
            if (!Application.isPlaying && !paintInEditMode) return;
            bool isOurs = rendering == cam;
            bool isSceneView = showInSceneView && rendering.cameraType == CameraType.SceneView;
            if (!isOurs && !isSceneView) return;

            var data = rendering.GetUniversalAdditionalCameraData();
            if (data == null || data.scriptableRenderer == null) return;
            pass.ConfigureInput(pass.RequiredInputs);
            data.scriptableRenderer.EnqueuePass(pass);
        }

        /// <summary>The sun lighting the scene: the assigned one, else RenderSettings.sun, else the brightest directional light.</summary>
        internal Light FindSun()
        {
            if (sun != null) return sun;
            if (RenderSettings.sun != null && RenderSettings.sun.isActiveAndEnabled) return RenderSettings.sun;
            if (cachedSun != null && cachedSun.isActiveAndEnabled && Time.unscaledTime < nextSunSearch) return cachedSun;

            nextSunSearch = Time.unscaledTime + 1f;
            cachedSun = null;
            float best = -1f;
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l.type != LightType.Directional || !l.isActiveAndEnabled) continue;
                if (l.intensity > best) { best = l.intensity; cachedSun = l; }
            }
            return cachedSun;
        }
    }
}
