using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAToolkit.Rendering.PaintingTechniques
{
    /// <summary>
    /// Graphic look (experiment): thick, hand-drawn black outlines from depth and normals - the ship
    /// against the sea, hull and sail edges, the waterline - plus lines around the bright foam on the
    /// wave crests, under a mild finishing grade. Optionally adds a bloom that only catches the very
    /// brightest things (lightning, lamps), so the dark storm stays un-bloomed.
    /// Needs the camera's Post Processing on for the bloom.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Rendering/Painting Techniques/Graphic Outline Camera")]
    public class GraphicOutlineCamera : PaintTechniqueCamera
    {
        [Header("Lines")]
        [Range(0.5f, 8f), Tooltip("Line thickness, in pixels (at 1080p).")]
        public float thickness = 2.5f;

        [Range(0f, 1f), Tooltip("Line opacity.")]
        public float opacity = 0.95f;

        public Color lineColor = new Color(0.03f, 0.03f, 0.035f, 1f);

        [Range(0f, 4f), Tooltip("How much the line wanders, in pixels - a hand-drawn wobble.")]
        public float wobble = 1f;

        [Range(0f, 1f), Tooltip("How much the line swells and thins along its length.")]
        public float thicknessVariation = 0.4f;

        [Header("What gets a line")]
        [Range(0.01f, 2f), Tooltip("Change in distance (log scale) that makes a line. Lower = more lines.")]
        public float depthThreshold = 0.25f;

        [Range(0.01f, 1f), Tooltip("Change in surface direction that makes a line (creases, hull edges). Lower = more lines.")]
        public float normalThreshold = 0.35f;

        [Range(0.01f, 1f), Tooltip("Change in brightness on the water that makes a line (foam on the crests against dark water).")]
        public float crestThreshold = 0.18f;

        [Range(0f, 1f), Tooltip("How strongly wave crests are outlined.")]
        public float crestStrength = 0.8f;

        [Tooltip("Draw a line along the horizon (where the sea meets the sky).")]
        public bool horizonLine = false;

        [Tooltip("Lines start fading at x metres and are gone by y metres.")]
        public Vector2 lineFadeDistance = new Vector2(80f, 400f);

        [Header("Highlight bloom")]
        [Tooltip("Add a bloom that only catches the brightest things (lightning, lamps). Needs the camera's Post Processing on.")]
        public bool highlightBloom = true;

        [Range(0.5f, 5f), Tooltip("Brightness a pixel needs before it glows. High = only lightning and lights glow.")]
        public float bloomThreshold = 1.6f;

        [Range(0f, 10f)] public float bloomIntensity = 2f;

        [Range(0f, 1f)] public float bloomScatter = 0.55f;

        private GameObject bloomObject;
        private VolumeProfile bloomProfile;
        private Bloom bloom;
        private bool warnedPostProcessing;

        protected override string ShaderName => "Hidden/GA/PaintTechniques/GraphicOutline";

        internal override PaintTechniquePass CreatePass(Material material) => new Pass(this, material);

        protected override void OnEnable()
        {
            base.OnEnable();
            warnedPostProcessing = false;
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            RemoveBloom();
        }

        protected override void Update()
        {
            base.Update();
            UpdateBloom();
        }

        // A hidden global volume with a high-threshold bloom, made at runtime so no profile asset is needed.
        private void UpdateBloom()
        {
            if (!highlightBloom)
            {
                RemoveBloom();
                return;
            }

            if (bloomObject == null)
            {
                bloomObject = new GameObject("GA Highlight Bloom (runtime)") { hideFlags = HideFlags.HideAndDontSave };
                var volume = bloomObject.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 100f;
                bloomProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                bloomProfile.hideFlags = HideFlags.HideAndDontSave;
                bloom = bloomProfile.Add<Bloom>(true);
                volume.sharedProfile = bloomProfile;
            }

            bloom.threshold.Override(bloomThreshold);
            bloom.intensity.Override(bloomIntensity);
            bloom.scatter.Override(bloomScatter);

            if (!warnedPostProcessing && Application.isPlaying)
            {
                var data = GetComponent<Camera>().GetUniversalAdditionalCameraData();
                if (data != null && !data.renderPostProcessing)
                {
                    warnedPostProcessing = true;
                    Debug.LogWarning("[GraphicOutlineCamera] Highlight bloom is on but this camera's Post Processing is off, so it won't show.", this);
                }
            }
        }

        private void RemoveBloom()
        {
            if (bloomObject != null) CoreUtils.Destroy(bloomObject);
            if (bloomProfile != null) CoreUtils.Destroy(bloomProfile);
            bloomObject = null;
            bloomProfile = null;
            bloom = null;
        }

        private class Pass : PaintTechniquePass
        {
            private static readonly int NormalsTex = Shader.PropertyToID("_GAT_NormalsTex");
            private static readonly int HasNormals = Shader.PropertyToID("_GAT_HasNormals");
            private static readonly int Outline = Shader.PropertyToID("_GAT_Outline");
            private static readonly int OutlineEdge = Shader.PropertyToID("_GAT_OutlineEdge");
            private static readonly int OutlineFade = Shader.PropertyToID("_GAT_OutlineFade");
            private static readonly int OutlineColor = Shader.PropertyToID("_GAT_OutlineColor");

            private GraphicOutlineCamera S => (GraphicOutlineCamera)owner;

            internal override ScriptableRenderPassInput RequiredInputs =>
                ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal;

            public Pass(PaintTechniqueCamera owner, Material material) : base(owner, material) { }

            protected override TextureHandle Record(in Frame f)
            {
                var s = S;
                material.SetVector(Outline, new Vector4(Mathf.Max(0.5f, s.thickness * f.resScale), s.opacity, s.wobble * f.resScale, s.thicknessVariation));
                material.SetVector(OutlineEdge, new Vector4(s.depthThreshold, s.normalThreshold, s.crestThreshold, s.crestStrength));
                material.SetVector(OutlineFade, new Vector4(s.lineFadeDistance.x, Mathf.Max(s.lineFadeDistance.x + 1f, s.lineFadeDistance.y), s.horizonLine ? 1f : 0f, 0f));
                material.SetColor(OutlineColor, s.lineColor.linear);

                TextureHandle normals = f.resources.cameraNormalsTexture;
                bool hasNormals = normals.IsValid();
                material.SetFloat(HasNormals, hasNormals ? 1f : 0f);
                if (!hasNormals) material.SetTexture(NormalsTex, Texture2D.blackTexture);

                TextureHandle output = CreateTexture(f, f.desc, "_GATOutlineOut");
                Blit(f, "GA Graphic Outline", f.source, output, 0, hasNormals ? new[] { (NormalsTex, normals) } : null);
                return output;
            }
        }
    }
}
