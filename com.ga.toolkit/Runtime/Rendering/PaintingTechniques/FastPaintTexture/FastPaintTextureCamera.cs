using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace GAToolkit.Rendering.PaintingTechniques
{
    /// <summary>
    /// Painting technique 2 (experiment): stroke-based painting with a lit paint surface, after
    /// Hertzmann (1998 multi-size strokes, 2002 Fast Paint Texture). The picture is re-painted with
    /// actual brush strokes laid along the forms - big strokes everywhere, small ones where there's
    /// detail - and every stroke's paint thickness is lit by the scene's sun.
    /// Strokes are placed on the screen, so they hold still while the image moves under them.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Rendering/Painting Techniques/Fast Paint Texture Camera")]
    public class FastPaintTextureCamera : PaintTechniqueCamera
    {
        [Header("Directions")]
        [Range(1, 4)] public int directionDownsample = 2;

        [Range(0.5f, 12f), Tooltip("How much the directions are smoothed, in pixels (at 1080p).")]
        public float directionSmoothing = 5f;

        [Range(-180f, 180f), Tooltip("Stroke direction where the image is flat (open sky), in degrees on screen.")]
        public float flatAreaStrokeAngle = 10f;

        [Header("Strokes")]
        [Range(4f, 40f), Tooltip("Spacing of the big strokes, in pixels (at 1080p).")]
        public float bigStrokeSpacing = 12f;

        [Range(2f, 20f), Tooltip("Spacing of the small detail strokes, in pixels (at 1080p).")]
        public float smallStrokeSpacing = 5f;

        [Range(1f, 4f), Tooltip("Stroke length, as a multiple of its spacing.")]
        public float strokeLength = 3.2f;

        [Range(0.5f, 2.5f), Tooltip("Stroke width, as a multiple of its spacing.")]
        public float strokeWidth = 1.4f;

        [Range(0f, 1f), Tooltip("How much edge/detail it takes before small strokes are laid on top.")]
        public float detailThreshold = 0.12f;

        [Range(2f, 16f), Tooltip("Bristle ridges across each stroke.")]
        public float bristles = 7f;

        [Range(0f, 0.3f), Tooltip("Small differences in value from stroke to stroke, like re-loading the brush.")]
        public float colourJitter = 0.06f;

        [Range(0.5f, 4f), Tooltip("Softness of the stroke edges, in pixels.")]
        public float edgeSoftness = 1.2f;

        [Header("Paint surface")]
        [Range(0f, 2f), Tooltip("How much the paint stands up from the canvas when lit by the sun.")]
        public float paintRelief = 0.7f;

        [Range(0f, 1f), Tooltip("Oily sheen where the paint faces the sun.")]
        public float sheen = 0.3f;

        protected override string ShaderName => "Hidden/GA/PaintTechniques/FastPaintTexture";

        internal override PaintTechniquePass CreatePass(Material material) => new Pass(this, material);

        private class Pass : PaintTechniquePass
        {
            private static readonly int ColorLow = Shader.PropertyToID("_GAT_ColorLow");
            private static readonly int Stroke = Shader.PropertyToID("_GAT_Stroke");
            private static readonly int Stroke2 = Shader.PropertyToID("_GAT_Stroke2");
            private static readonly int StrokeLight = Shader.PropertyToID("_GAT_StrokeLight");

            private FastPaintTextureCamera S => (FastPaintTextureCamera)owner;

            public Pass(PaintTechniqueCamera owner, Material material) : base(owner, material) { }

            protected override TextureHandle Record(in Frame f)
            {
                var s = S;
                float big = Mathf.Max(3f, s.bigStrokeSpacing * f.resScale);
                float small = Mathf.Max(2f, Mathf.Min(s.smallStrokeSpacing * f.resScale, big));
                material.SetVector(Stroke, new Vector4(big, small, s.strokeLength, s.strokeWidth));
                material.SetVector(Stroke2, new Vector4(s.detailThreshold, s.bristles, s.colourJitter, s.edgeSoftness * f.resScale));
                material.SetVector(StrokeLight, new Vector4(s.paintRelief, s.sheen, 0f, 0f));

                TextureHandle flow = BuildFlow(f, s.directionDownsample, s.directionSmoothing, s.flatAreaStrokeAngle);
                TextureHandle low = CreateTexture(f, Scaled(f.desc, 4), "_GATStrokeColorLow");
                TextureHandle strokes = CreateTexture(f, f.desc, "_GATStrokes", GraphicsFormat.R16G16B16A16_SFloat);
                TextureHandle output = CreateTexture(f, f.desc, "_GATStrokeOut");

                Blit(f, "GA Strokes Downsample", f.source, low, 3);
                Blit(f, "GA Strokes Paint", f.source, strokes, 4, new[] { (FlowTex, flow), (ColorLow, low) });
                Blit(f, "GA Strokes Composite", strokes, output, 5);
                return output;
            }
        }
    }
}
