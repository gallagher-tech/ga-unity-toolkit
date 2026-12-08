using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace GAToolkit.Rendering.PaintingTechniques
{
    /// <summary>
    /// Painting technique 1 (experiment): flow-based oil paint filtering, after Semmo et al. (2015/16).
    /// The render is smoothed across and then along the forms (following the flow lines, so strokes
    /// curve with the waves and clouds), pulled towards a painter's palette and a few value steps,
    /// and given a paint surface of bristle streaks that the scene's sun lights.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Rendering/Painting Techniques/Flow Oil Paint Camera")]
    public class FlowOilPaintCamera : PaintTechniqueCamera
    {
        [Header("Directions")]
        [Range(1, 4), Tooltip("Form directions are worked out at 1/this resolution.")]
        public int directionDownsample = 2;

        [Range(0.5f, 12f), Tooltip("How much the directions are smoothed, in pixels (at 1080p). Higher = longer, calmer flow.")]
        public float directionSmoothing = 4f;

        [Range(-180f, 180f), Tooltip("Stroke direction where the image is flat (open sky), in degrees on screen.")]
        public float flatAreaStrokeAngle = 10f;

        [Header("Paint")]
        [Range(0f, 40f), Tooltip("Length of the smoothing along the forms, in pixels (at 1080p) - how long the strokes read.")]
        public float strokeLength = 16f;

        [Range(0f, 8f), Tooltip("Edge-preserving smoothing across the forms, in pixels (at 1080p). Cleans noise without blurring contours.")]
        public float acrossSmoothing = 3f;

        [Range(1f, 10f), Tooltip("Width of the bristle streaks, in pixels (at 1080p).")]
        public float streakSize = 2.5f;

        [Range(0f, 1f), Tooltip("How strongly the bristle streaks show in the paint surface.")]
        public float streaks = 0.5f;

        [Range(0f, 2f), Tooltip("How much the paint surface stands up from the canvas when lit by the sun.")]
        public float paintRelief = 0.6f;

        [Range(0f, 1f), Tooltip("Oily sheen where the paint faces the sun.")]
        public float sheen = 0.25f;

        [Header("Palette")]
        [Range(0, 12), Tooltip("Value steps the tones are pulled into (0 = off). Few steps = broad, flat passages of paint.")]
        public int valueLevels = 7;

        [Range(0f, 1f), Tooltip("How soft the steps between values are.")]
        public float valueSoftness = 0.6f;

        [Range(0f, 1f), Tooltip("How far colours are pulled towards the nearest palette colour (brightness is kept).")]
        public float paletteStrength = 0.35f;

        [Tooltip("The painter's palette (up to 8). Defaults lean on Aivazovsky's storms: deep sea-green, emerald light through the waves, storm grey-violet, ochre light, cream foam, umber.")]
        public Color[] palette =
        {
            new Color(0.05f, 0.18f, 0.17f),
            new Color(0.25f, 0.55f, 0.42f),
            new Color(0.32f, 0.30f, 0.36f),
            new Color(0.95f, 0.80f, 0.52f),
            new Color(0.96f, 0.93f, 0.84f),
            new Color(0.14f, 0.10f, 0.07f),
        };

        protected override string ShaderName => "Hidden/GA/PaintTechniques/FlowOilPaint";

        internal override PaintTechniquePass CreatePass(Material material) => new Pass(this, material);

        private class Pass : PaintTechniquePass
        {
            private static readonly int Oil = Shader.PropertyToID("_GAT_Oil");
            private static readonly int OilLight = Shader.PropertyToID("_GAT_OilLight");
            private static readonly int PaletteInfo = Shader.PropertyToID("_GAT_PaletteInfo");
            private static readonly int Palette = Shader.PropertyToID("_GAT_Palette");
            private readonly Vector4[] paletteBuffer = new Vector4[8];

            private FlowOilPaintCamera S => (FlowOilPaintCamera)owner;

            public Pass(PaintTechniqueCamera owner, Material material) : base(owner, material) { }

            protected override TextureHandle Record(in Frame f)
            {
                var s = S;
                material.SetVector(Oil, new Vector4(s.strokeLength * f.resScale, s.acrossSmoothing * f.resScale,
                                                    Mathf.Max(1f, s.streakSize * f.resScale), s.streaks));
                material.SetVector(OilLight, new Vector4(s.paintRelief, s.sheen, 0f, 0f));

                int count = s.palette == null ? 0 : Mathf.Min(8, s.palette.Length);
                for (int i = 0; i < 8; i++)
                    paletteBuffer[i] = i < count ? (Vector4)s.palette[i].linear : Vector4.zero;
                material.SetVectorArray(Palette, paletteBuffer);
                material.SetVector(PaletteInfo, new Vector4(count, s.paletteStrength, s.valueLevels, s.valueSoftness));

                TextureHandle flow = BuildFlow(f, s.directionDownsample, s.directionSmoothing, s.flatAreaStrokeAngle);
                TextureHandle across = CreateTexture(f, f.desc, "_GATOilAcross");
                TextureHandle paint = CreateTexture(f, f.desc, "_GATOilPaint", GraphicsFormat.R16G16B16A16_SFloat);
                TextureHandle output = CreateTexture(f, f.desc, "_GATOilOut");

                var flowInput = new[] { (FlowTex, flow) };
                Blit(f, "GA Oil Smooth Across", f.source, across, 3, flowInput);
                Blit(f, "GA Oil Flow Paint", across, paint, 4, flowInput);
                Blit(f, "GA Oil Composite", paint, output, 5);
                return output;
            }
        }
    }
}
