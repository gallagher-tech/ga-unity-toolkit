using UnityEngine;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAToolkit.Rendering.PaintingTechniques
{
    /// <summary>
    /// Painting technique 3 (experiment): painterly patches plus world-space strokes, after
    /// tantaneity's painterly URP shader. The picture is broken into stretched patches of single
    /// colours that never leak across a silhouette (they check depth and normals), then short strokes
    /// anchored in the world are laid along the line between light and shadow. Known limitation:
    /// the world-anchored strokes slide over moving things, including the animated waves.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Rendering/Painting Techniques/World Patches Camera")]
    public class WorldPatchesCamera : PaintTechniqueCamera
    {
        [Header("Directions")]
        [Range(1, 4)] public int directionDownsample = 2;

        [Range(0.5f, 12f)] public float directionSmoothing = 5f;

        [Range(-180f, 180f), Tooltip("Stroke direction where the image is flat (open sky), in degrees on screen.")]
        public float flatAreaStrokeAngle = 10f;

        [Header("Patches")]
        [Range(3f, 40f), Tooltip("Size of a patch, in pixels (at 1080p).")]
        public float patchSize = 10f;

        [Range(1f, 4f), Tooltip("How long patches are compared to their width.")]
        public float patchStretch = 2.2f;

        [Range(0f, 1f), Tooltip("0 = patches lie in random directions (the original technique), 1 = they lie along the forms.")]
        public float stretchFollowsForms = 0.7f;

        [Range(0.5f, 10f), Tooltip("How softly neighbouring patches blend at their border, in pixels.")]
        public float borderSoftness = 2f;

        [Range(0f, 0.4f), Tooltip("Small differences in value from patch to patch.")]
        public float valueJitter = 0.08f;

        [Range(0, 10), Tooltip("Light bands: a few soft value steps (0 = off).")]
        public int lightBands = 0;

        [Range(0f, 1f)] public float lightBandSoftness = 0.6f;

        [Range(0.001f, 0.1f), Tooltip("How far off the pixel's surface a patch centre may be (fraction of distance) and still share its colour.")]
        public float sameSurfaceTolerance = 0.02f;

        [Header("World strokes")]
        [Range(2f, 40f), Tooltip("Stroke size, in pixels (converted to metres at each distance, snapped so strokes stay put in the world).")]
        public float strokeSize = 14f;

        [Range(0f, 1f), Tooltip("How strongly the strokes show.")]
        public float strokeStrength = 0.35f;

        [Range(1f, 5f), Tooltip("Stroke length, as a multiple of its size.")]
        public float strokeLength = 2.5f;

        [Range(0f, 180f), Tooltip("Random rotation of each stroke away from the terminator, in degrees.")]
        public float strokeRotation = 30f;

        [Header("Edges")]
        [Range(0f, 1f), Tooltip("Faint broken contour lines (paintings rarely outline, so keep this low).")]
        public float edgeStrength = 0.2f;

        [Range(0f, 2f)] public float depthEdgeSensitivity = 1f;
        [Range(0f, 2f)] public float colourEdgeSensitivity = 0.6f;

        protected override string ShaderName => "Hidden/GA/PaintTechniques/WorldPatches";

        internal override PaintTechniquePass CreatePass(Material material) => new Pass(this, material);

        private class Pass : PaintTechniquePass
        {
            private static readonly int ColorLow = Shader.PropertyToID("_GAT_ColorLow");
            private static readonly int NormalsTex = Shader.PropertyToID("_GAT_NormalsTex");
            private static readonly int HasNormals = Shader.PropertyToID("_GAT_HasNormals");
            private static readonly int Patch = Shader.PropertyToID("_GAT_Patch");
            private static readonly int Patch2 = Shader.PropertyToID("_GAT_Patch2");
            private static readonly int WStroke = Shader.PropertyToID("_GAT_WStroke");
            private static readonly int Edge = Shader.PropertyToID("_GAT_Edge");
            private static readonly int PixelAngle = Shader.PropertyToID("_GAT_PixelAngle");

            private WorldPatchesCamera S => (WorldPatchesCamera)owner;

            internal override ScriptableRenderPassInput RequiredInputs =>
                ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal;

            public Pass(PaintTechniqueCamera owner, Material material) : base(owner, material) { }

            protected override TextureHandle Record(in Frame f)
            {
                var s = S;
                material.SetVector(Patch, new Vector4(Mathf.Max(2f, s.patchSize * f.resScale), s.patchStretch,
                                                      s.borderSoftness * f.resScale, s.valueJitter));
                material.SetVector(Patch2, new Vector4(s.stretchFollowsForms, s.lightBands, s.lightBandSoftness, s.sameSurfaceTolerance));
                material.SetVector(WStroke, new Vector4(s.strokeSize * f.resScale, s.strokeStrength, s.strokeLength, s.strokeRotation * Mathf.Deg2Rad));
                material.SetVector(Edge, new Vector4(s.edgeStrength, s.depthEdgeSensitivity, s.colourEdgeSensitivity, 0f));
                var camera = f.cameraData.camera;
                material.SetFloat(PixelAngle, 2f * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, f.desc.height));

                TextureHandle normals = f.resources.cameraNormalsTexture;
                bool hasNormals = normals.IsValid();
                material.SetFloat(HasNormals, hasNormals ? 1f : 0f);
                if (!hasNormals) material.SetTexture(NormalsTex, Texture2D.blackTexture);

                TextureHandle flow = BuildFlow(f, s.directionDownsample, s.directionSmoothing, s.flatAreaStrokeAngle);
                TextureHandle low = CreateTexture(f, Scaled(f.desc, 4), "_GATPatchColorLow");
                TextureHandle patches = CreateTexture(f, f.desc, "_GATPatches");
                TextureHandle output = CreateTexture(f, f.desc, "_GATPatchesOut");

                Blit(f, "GA Patches Downsample", f.source, low, 3);
                Blit(f, "GA Patches", f.source, patches, 4,
                     hasNormals ? new[] { (FlowTex, flow), (ColorLow, low), (NormalsTex, normals) }
                                : new[] { (FlowTex, flow), (ColorLow, low) });
                Blit(f, "GA Patches Strokes", patches, output, 5,
                     hasNormals ? new[] { (NormalsTex, normals) } : null);
                return output;
            }
        }
    }
}
