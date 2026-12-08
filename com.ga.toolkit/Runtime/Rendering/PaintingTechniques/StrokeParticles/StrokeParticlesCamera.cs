using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace GAToolkit.Rendering.PaintingTechniques
{
    /// <summary>
    /// Painting technique 4 (experiment): brush-stroke particles, after Meier (1996) and Aardman's
    /// 11-11: Memories Retold. The picture is re-painted with real brush-stroke quads drawn over a
    /// soft underpainting - big strokes everywhere, small ones on detail - each oriented along the
    /// forms, living for a while and then dissolving into a new one. Strokes never paint across a
    /// change in depth, so the ship stays clean against the sea and the sea against the sky.
    /// The most "hand-painted" of the techniques, and the heaviest.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Rendering/Painting Techniques/Stroke Particles Camera")]
    public class StrokeParticlesCamera : PaintTechniqueCamera
    {
        [Header("Directions")]
        [Range(1, 4)] public int directionDownsample = 2;

        [Range(0.5f, 12f)] public float directionSmoothing = 5f;

        [Range(-180f, 180f), Tooltip("Stroke direction where the image is flat (open sky), in degrees on screen.")]
        public float flatAreaStrokeAngle = 10f;

        [Header("Strokes")]
        [Range(4f, 40f), Tooltip("Spacing of the big strokes, in pixels (at 1080p).")]
        public float bigStrokeSpacing = 11f;

        [Range(2f, 20f), Tooltip("Spacing of the small detail strokes, in pixels (at 1080p).")]
        public float smallStrokeSpacing = 5f;

        [Range(1f, 5f), Tooltip("Stroke length, as a multiple of its spacing.")]
        public float strokeLength = 3f;

        [Range(0.5f, 3f), Tooltip("Stroke width, as a multiple of its spacing.")]
        public float strokeWidth = 1.5f;

        [Range(0f, 1f), Tooltip("How much edge/detail it takes before small strokes are added.")]
        public float detailThreshold = 0.12f;

        [Range(0f, 1f), Tooltip("Stroke opacity.")]
        public float opacity = 0.9f;

        [Range(2f, 16f), Tooltip("Bristle streaks across each stroke.")]
        public float bristles = 8f;

        [Range(0f, 0.3f), Tooltip("Small differences in value from stroke to stroke.")]
        public float colourJitter = 0.06f;

        [Header("Life")]
        [Range(0.2f, 20f), Tooltip("How long each stroke lives before it dissolves and is repainted, in seconds. Long = calm; short = the canvas 'boils'.")]
        public float strokeLifetime = 4f;

        [Header("Depth")]
        [Range(0.01f, 0.5f), Tooltip("How big a change in depth (fraction of distance) stops a stroke.")]
        public float depthTolerance = 0.08f;

        [Range(0f, 1f), Tooltip("Share of foreground strokes allowed to spill over their silhouette (0 = crisp edges).")]
        public float foregroundSpill = 0.15f;

        protected override string ShaderName => "Hidden/GA/PaintTechniques/StrokeParticles";

        internal override PaintTechniquePass CreatePass(Material material) => new Pass(this, material);

        private class Pass : PaintTechniquePass
        {
            private const int StrokesPass = 5;
            private static readonly int ColorLow = Shader.PropertyToID("_GAT_ColorLow");
            private static readonly int Particle = Shader.PropertyToID("_GAT_Particle");
            private static readonly int Particle2 = Shader.PropertyToID("_GAT_Particle2");
            private static readonly int Particle3 = Shader.PropertyToID("_GAT_Particle3");
            private static readonly int Grid = Shader.PropertyToID("_GAT_Grid");

            private readonly MaterialPropertyBlock bigLayer = new MaterialPropertyBlock();
            private readonly MaterialPropertyBlock smallLayer = new MaterialPropertyBlock();

            private StrokeParticlesCamera S => (StrokeParticlesCamera)owner;

            public Pass(PaintTechniqueCamera owner, Material material) : base(owner, material) { }

            private class StrokeData
            {
                public Material material;
                public TextureHandle flow;
                public TextureHandle low;
                public TextureHandle depth;
                public bool hasDepth;
                public MaterialPropertyBlock big;
                public MaterialPropertyBlock small;
                public int bigCount;
                public int smallCount;
            }

            private int SetupLayer(MaterialPropertyBlock block, in Frame f, float spacing, float layer)
            {
                var s = S;
                // Hard ceiling on stroke count, so a large screen can't flood the GPU: past it the
                // strokes simply get a little bigger.
                const int MaxSpots = 120000;
                spacing = Mathf.Max(spacing, Mathf.Sqrt((float)f.desc.width * f.desc.height / MaxSpots));
                int cols = Mathf.CeilToInt(f.desc.width / spacing);
                int rows = Mathf.CeilToInt(f.desc.height / spacing);
                block.SetVector(Particle, new Vector4(spacing, s.strokeLength, s.strokeWidth, layer));
                block.SetVector(Grid, new Vector4(cols, rows, 0f, 0f));
                return cols * rows * 2;   // two staggered strokes per spot
            }

            protected override TextureHandle Record(in Frame f)
            {
                var s = S;
                material.SetVector(Particle2, new Vector4(s.strokeLifetime, s.detailThreshold, s.depthTolerance, s.opacity));
                material.SetVector(Particle3, new Vector4(s.bristles, s.colourJitter, s.foregroundSpill, 0f));
                float big = Mathf.Max(3f, s.bigStrokeSpacing * f.resScale);
                float small = Mathf.Max(2f, Mathf.Min(s.smallStrokeSpacing * f.resScale, big));
                int bigCount = SetupLayer(bigLayer, f, big, 0f);
                int smallCount = SetupLayer(smallLayer, f, small, 1f);

                TextureHandle flow = BuildFlow(f, s.directionDownsample, s.directionSmoothing, s.flatAreaStrokeAngle);
                TextureHandle low = CreateTexture(f, Scaled(f.desc, 4), "_GATParticleColorLow");
                TextureHandle canvas = CreateTexture(f, f.desc, "_GATParticleCanvas");
                TextureHandle output = CreateTexture(f, f.desc, "_GATParticleOut");

                Blit(f, "GA Particles Downsample", f.source, low, 3);
                Blit(f, "GA Particles Underpaint", f.source, canvas, 4, new[] { (ColorLow, low) });

                using (var builder = f.graph.AddRasterRenderPass<StrokeData>("GA Particles Strokes", out var data))
                {
                    data.material = material;
                    data.flow = flow;
                    data.low = low;
                    data.depth = f.depth;
                    data.hasDepth = f.hasDepth;
                    data.big = bigLayer;
                    data.small = smallLayer;
                    data.bigCount = bigCount;
                    data.smallCount = smallCount;
                    builder.UseTexture(flow, AccessFlags.Read);
                    builder.UseTexture(low, AccessFlags.Read);
                    if (f.hasDepth) builder.UseTexture(f.depth, AccessFlags.Read);
                    builder.SetRenderAttachment(canvas, 0, AccessFlags.ReadWrite);
                    builder.SetRenderFunc((StrokeData d, RasterGraphContext ctx) =>
                    {
                        RTHandle flowHandle = d.flow;
                        RTHandle lowHandle = d.low;
                        d.material.SetTexture(FlowTex, flowHandle);
                        d.material.SetTexture(ColorLow, lowHandle);
                        if (d.hasDepth)
                        {
                            RTHandle depthHandle = d.depth;
                            d.material.SetTexture(DepthTex, depthHandle);
                        }
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, StrokesPass, MeshTopology.Triangles, 6, d.bigCount, d.big);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, StrokesPass, MeshTopology.Triangles, 6, d.smallCount, d.small);
                    });
                }

                Blit(f, "GA Particles Composite", canvas, output, 6);
                return output;
            }
        }
    }
}
