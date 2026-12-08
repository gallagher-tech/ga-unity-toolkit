using UnityEngine;
using UnityEngine.Rendering.RenderGraphModule;

namespace GAToolkit.Rendering.PaintingTechniques
{
    /// <summary>
    /// Paint Filter (experiment): a real-time take on Simon Zhang's Blender "Paint Filter" compositor
    /// setup - a light sharpen, an anisotropic Kuwahara mixed with a much larger one, then a strong
    /// sharpen that gives every paint shape a crisp, dried-paint edge. The defaults are pulled back
    /// to be less impressionist than his examples, and the water is left out (Water Paint = 0) so it
    /// can stay photorealistic while the sky, ships and shore are painted.
    ///
    /// His settings, for reference (Blender sizes are pixels at ~1080p): pre-sharpen 0.3, Kuwahara
    /// size 8, uniformity 5, sharpness 1, eccentricity 0.8, second Kuwahara size 20 mixed 0.5,
    /// post-sharpen 1-2.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Rendering/Painting Techniques/Paint Filter Camera")]
    public class PaintFilterCamera : PaintTechniqueCamera
    {
        [Header("Paint")]
        [Range(0f, 1f), Tooltip("Overall: 0 = the plain render, 1 = fully painted.")]
        public float paintAmount = 1f;

        [Range(0f, 1f), Tooltip("Sharpen before the paint (Zhang: 0.3). Higher keeps more of the render's detail through the filter.")]
        public float preSharpen = 0.35f;

        [Range(1f, 16f), Tooltip("Brush size, in pixels at 1080p (Zhang: 8). Lower = less impressionist, closer to the render.")]
        public float brushSize = 6f;

        [Range(2f, 40f), Tooltip("Size of the second, larger brush (Zhang: 20) that gathers detail into bigger shapes.")]
        public float largeBrushSize = 14f;

        [Range(0f, 1f), Tooltip("How much of the large brush is mixed in (Zhang: 0.5). Lower = more detail.")]
        public float largeBrushMix = 0.35f;

        [Range(0f, 2.5f), Tooltip("Sharpen after the paint (Zhang: 1-2): crisp, slightly raised 'dried paint' edges on each shape.")]
        public float postSharpen = 1.2f;

        [Header("Kuwahara (as in Blender)")]
        [Range(0f, 0.95f), Tooltip("Blender's Eccentricity (Zhang: 0.8): how much shapes stretch along the forms.")]
        public float eccentricity = 0.8f;

        [Range(0f, 1f), Tooltip("Blender's Sharpness (Zhang: 1): how decisively each area picks one colour. Low = soft, CG-like.")]
        public float sharpness = 1f;

        [Range(0f, 10f), Tooltip("Blender's Uniformity (Zhang: 5): how smooth the stroke directions are.")]
        public float uniformity = 5f;

        [Range(1, 4), Tooltip("Directions are worked out at 1/this resolution.")]
        public int directionDownsample = 1;

        [Header("Water")]
        [Range(0f, 1f), Tooltip("How much the water is painted. 0 = the water stays exactly as rendered (photorealistic).")]
        public float waterPaint = 0f;

        [Range(0f, 0.05f), Tooltip("Also treats a thin band just above the horizon as water, so distant wave crests stay unpainted too.")]
        public float horizonLift = 0.01f;

        protected override string ShaderName => "Hidden/GA/PaintTechniques/PaintFilter";

        internal override PaintTechniquePass CreatePass(Material material) => new Pass(this, material);

        void Reset()
        {
            // A lighter finish than the other techniques: this look is mostly about the paint shapes.
            finish.contrast = 1.1f;
            finish.shadowTintStrength = 0.15f;
            finish.highlightTintStrength = 0.15f;
            finish.varnish = 0.05f;
            finish.haze = 0.15f;
            finish.canvas = 0.03f;
            finish.vignette = 0.3f;
        }

        private class Pass : PaintTechniquePass
        {
            private const int PreSharpenPass = 3;
            private const int KuwaharaPass = 4;
            private const int CompositePass = 5;

            private static readonly int SmallTex = Shader.PropertyToID("_GAT_SmallTex");
            private static readonly int LargeTex = Shader.PropertyToID("_GAT_LargeTex");
            private static readonly int PassTexel = Shader.PropertyToID("_GAT_PassTexel");
            private static readonly int Kuwahara = Shader.PropertyToID("_GAT_Kuwahara");
            private static readonly int Kuwahara2 = Shader.PropertyToID("_GAT_Kuwahara2");
            private static readonly int Sharpen = Shader.PropertyToID("_GAT_Sharpen");
            private static readonly int PaintMix = Shader.PropertyToID("_GAT_PaintMix");
            private static readonly int PaintMix2 = Shader.PropertyToID("_GAT_PaintMix2");

            private PaintFilterCamera S => (PaintFilterCamera)owner;

            public Pass(PaintTechniqueCamera owner, Material material) : base(owner, material) { }

            protected override TextureHandle Record(in Frame f)
            {
                var s = S;
                // Blender: (1 - eccentricity) * 10 is the ellipse constant; sharpness maps to how hard
                // the most uniform sector wins.
                float alpha = Mathf.Max(0.05f, (1f - Mathf.Min(s.eccentricity, 0.95f)) * 10f);
                float hardness = Mathf.Lerp(1f, 8f, s.sharpness);
                float q = Mathf.Lerp(2f, 8f, s.sharpness);
                material.SetVector(Kuwahara2, new Vector4(0.58f, 0f, 0f, 0f));
                material.SetVector(PaintMix, new Vector4(s.largeBrushMix, s.waterPaint, s.horizonLift, 0f));
                material.SetVector(PaintMix2, new Vector4(s.paintAmount, 0f, 0f, 0f));

                var full = f.desc;
                var half = Scaled(f.desc, 2);
                var fullTexel = new Vector4(1f / full.width, 1f / full.height, 0f, 0f);
                var halfTexel = new Vector4(1f / half.width, 1f / half.height, 0f, 0f);

                TextureHandle flow = BuildFlow(f, s.directionDownsample, 0.5f + s.uniformity, 0f);
                TextureHandle pre = CreateTexture(f, full, "_GATPaintPre");
                TextureHandle small = CreateTexture(f, full, "_GATPaintSmall");
                TextureHandle preHalf = CreateTexture(f, half, "_GATPaintPreHalf");
                TextureHandle large = CreateTexture(f, half, "_GATPaintLarge");
                TextureHandle output = CreateTexture(f, full, "_GATPaintOut");

                var flowInput = new[] { (FlowTex, flow) };
                Blit(f, "GA Paint Filter Pre-sharpen", f.source, pre, PreSharpenPass, null,
                     new[] { (PassTexel, fullTexel), (Sharpen, new Vector4(s.preSharpen, s.postSharpen, 0f, 0f)) });
                Blit(f, "GA Paint Filter Kuwahara", pre, small, KuwaharaPass, flowInput,
                     new[] { (PassTexel, fullTexel), (Kuwahara, new Vector4(s.brushSize * f.resScale, alpha, hardness, q)) });
                Blit(f, "GA Paint Filter Half", pre, preHalf, PreSharpenPass, null,
                     new[] { (PassTexel, fullTexel), (Sharpen, new Vector4(0f, s.postSharpen, 0f, 0f)) });
                Blit(f, "GA Paint Filter Kuwahara Large", preHalf, large, KuwaharaPass, flowInput,
                     new[] { (PassTexel, halfTexel), (Kuwahara, new Vector4(s.largeBrushSize * 0.5f * f.resScale, alpha, hardness, q)) });
                Blit(f, "GA Paint Filter Composite", f.source, output, CompositePass,
                     new[] { (SmallTex, small), (LargeTex, large) },
                     new[] { (Sharpen, new Vector4(s.preSharpen, s.postSharpen, 0f, 0f)) });
                return output;
            }
        }
    }
}
