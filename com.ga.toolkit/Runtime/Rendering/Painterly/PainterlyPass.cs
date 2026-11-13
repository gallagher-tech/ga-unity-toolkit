using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAToolkit.Rendering
{
    /// <summary>
    /// The render-graph passes behind PainterlyCamera. Runs before URP's post-processing (so bloom
    /// and tonemapping still apply on top) and swaps the camera colour for the painted result:
    ///   1. stroke directions (structure tensor) at reduced resolution
    ///   2. a soft quarter-resolution copy - feeds the glow
    ///   3. the painting: blended paint, glow, grade, haze, canvas, vignette
    /// </summary>
    internal class PainterlyPass : ScriptableRenderPass
    {
        private const int OrientationPass = 0;
        private const int CompositePass = 1;
        private const int DownsamplePass = 2;

        private static readonly int SourceSize = Shader.PropertyToID("_GAP_SourceSize");
        private static readonly int Downsample = Shader.PropertyToID("_GAP_Downsample");
        private static readonly int TensorTex = Shader.PropertyToID("_GAP_TensorTex");
        private static readonly int ColorLow = Shader.PropertyToID("_GAP_ColorLow");
        private static readonly int DepthTex = Shader.PropertyToID("_GAP_DepthTex");
        private static readonly int HasDepth = Shader.PropertyToID("_GAP_HasDepth");

        private static readonly int Focus = Shader.PropertyToID("_GAP_Focus");
        private static readonly int FocusDetail = Shader.PropertyToID("_GAP_FocusDetail");
        private static readonly int Blend = Shader.PropertyToID("_GAP_Blend");
        private static readonly int Detail = Shader.PropertyToID("_GAP_Detail");
        private static readonly int BrushGrain = Shader.PropertyToID("_GAP_BrushGrain");
        private static readonly int GrainSize = Shader.PropertyToID("_GAP_GrainSize");
        private static readonly int StrokeAngle = Shader.PropertyToID("_GAP_StrokeAngle");
        private static readonly int Impasto = Shader.PropertyToID("_GAP_Impasto");
        private static readonly int LightDir = Shader.PropertyToID("_GAP_LightDir");

        private static readonly int Glow = Shader.PropertyToID("_GAP_Glow");
        private static readonly int GlowThreshold = Shader.PropertyToID("_GAP_GlowThreshold");
        private static readonly int GlowRadius = Shader.PropertyToID("_GAP_GlowRadius");
        private static readonly int GlowTint = Shader.PropertyToID("_GAP_GlowTint");
        private static readonly int HazeTint = Shader.PropertyToID("_GAP_HazeTint");
        private static readonly int Haze = Shader.PropertyToID("_GAP_Haze");
        private static readonly int HazeRange = Shader.PropertyToID("_GAP_HazeRange");

        private static readonly int VarnishTint = Shader.PropertyToID("_GAP_VarnishTint");
        private static readonly int Varnish = Shader.PropertyToID("_GAP_Varnish");
        private static readonly int ShadowTint = Shader.PropertyToID("_GAP_ShadowTint");
        private static readonly int Shadow = Shader.PropertyToID("_GAP_Shadow");
        private static readonly int HighlightTint = Shader.PropertyToID("_GAP_HighlightTint");
        private static readonly int Highlight = Shader.PropertyToID("_GAP_Highlight");
        private static readonly int Saturation = Shader.PropertyToID("_GAP_Saturation");
        private static readonly int Contrast = Shader.PropertyToID("_GAP_Contrast");
        private static readonly int Canvas = Shader.PropertyToID("_GAP_Canvas");
        private static readonly int CanvasScale = Shader.PropertyToID("_GAP_CanvasScale");
        private static readonly int Vignette = Shader.PropertyToID("_GAP_Vignette");

        private readonly PainterlyCamera settings;
        private readonly Material material;

        private class BlitData
        {
            public TextureHandle source;
            public Material material;
            public int pass;
        }

        private class CompositeData
        {
            public TextureHandle source;
            public TextureHandle tensor;
            public TextureHandle colorLow;
            public TextureHandle depth;
            public bool hasDepth;
            public Material material;
        }

        public PainterlyPass(PainterlyCamera settings, Material material)
        {
            this.settings = settings;
            this.material = material;
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            requiresIntermediateTexture = true;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resources = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            if (material == null || settings == null) return;
            if (resources.isActiveTargetBackBuffer)
            {
                settings.MarkSkipped("The camera is drawing straight to the screen at that point (no intermediate texture), so there's nothing to paint over.");
                return;
            }

            TextureHandle source = resources.activeColorTexture;
            if (!source.IsValid())
            {
                settings.MarkSkipped("The camera's colour texture wasn't available.");
                return;
            }
            settings.MarkRendered();

            var desc = cameraData.cameraTargetDescriptor;
            desc.msaaSamples = 1;
            desc.depthStencilFormat = GraphicsFormat.None;
            desc.depthBufferBits = 0;

            int ds = Mathf.Clamp(settings.directionDownsample, 1, 4);
            var tensorDesc = Scaled(desc, ds);
            tensorDesc.graphicsFormat = GraphicsFormat.R16G16B16A16_SFloat;
            var lowDesc = Scaled(desc, 4);

            TextureHandle tensor = UniversalRenderer.CreateRenderGraphTexture(renderGraph, tensorDesc, "_GAPainterlyTensor", false, FilterMode.Bilinear);
            TextureHandle colorLow = UniversalRenderer.CreateRenderGraphTexture(renderGraph, lowDesc, "_GAPainterlyColorLow", false, FilterMode.Bilinear);
            TextureHandle painted = UniversalRenderer.CreateRenderGraphTexture(renderGraph, desc, "_GAPainterlyColor", false, FilterMode.Bilinear);

            // The depth texture drives distance haze; without it (depth texture off) haze simply doesn't apply.
            TextureHandle depth = resources.cameraDepthTexture;
            bool hasDepth = depth.IsValid();

            PushSettings(desc, ds, cameraData.camera, hasDepth);

            AddBlit(renderGraph, "GA Painterly Orientation", source, tensor, OrientationPass);
            AddBlit(renderGraph, "GA Painterly Downsample", source, colorLow, DownsamplePass);

            using (var builder = renderGraph.AddRasterRenderPass<CompositeData>("GA Painterly Composite", out var data))
            {
                data.source = source;
                data.tensor = tensor;
                data.colorLow = colorLow;
                data.depth = depth;
                data.hasDepth = hasDepth;
                data.material = material;
                builder.UseTexture(source, AccessFlags.Read);
                builder.UseTexture(tensor, AccessFlags.Read);
                builder.UseTexture(colorLow, AccessFlags.Read);
                if (hasDepth) builder.UseTexture(depth, AccessFlags.Read);
                builder.SetRenderAttachment(painted, 0, AccessFlags.Write);
                builder.SetRenderFunc((CompositeData d, RasterGraphContext ctx) =>
                {
                    RTHandle tensorHandle = d.tensor;
                    RTHandle lowHandle = d.colorLow;
                    d.material.SetTexture(TensorTex, tensorHandle);
                    d.material.SetTexture(ColorLow, lowHandle);
                    if (d.hasDepth)
                    {
                        RTHandle depthHandle = d.depth;
                        d.material.SetTexture(DepthTex, depthHandle);
                    }
                    else
                    {
                        d.material.SetTexture(DepthTex, Texture2D.blackTexture);
                    }
                    Blitter.BlitTexture(ctx.cmd, d.source, new Vector4(1f, 1f, 0f, 0f), d.material, CompositePass);
                });
            }

            resources.cameraColor = painted;
        }

        private static RenderTextureDescriptor Scaled(RenderTextureDescriptor desc, int divisor)
        {
            desc.width = Mathf.Max(1, desc.width / divisor);
            desc.height = Mathf.Max(1, desc.height / divisor);
            return desc;
        }

        private void AddBlit(RenderGraph renderGraph, string name, TextureHandle source, TextureHandle destination, int pass)
        {
            using (var builder = renderGraph.AddRasterRenderPass<BlitData>(name, out var data))
            {
                data.source = source;
                data.material = material;
                data.pass = pass;
                builder.UseTexture(source, AccessFlags.Read);
                builder.SetRenderAttachment(destination, 0, AccessFlags.Write);
                builder.SetRenderFunc((BlitData d, RasterGraphContext ctx) =>
                    Blitter.BlitTexture(ctx.cmd, d.source, new Vector4(1f, 1f, 0f, 0f), d.material, d.pass));
            }
        }

        private void PushSettings(RenderTextureDescriptor desc, int ds, Camera camera, bool hasDepth)
        {
            var s = settings;
            var m = material;
            float resScale = desc.height / 1080f;

            m.SetVector(SourceSize, new Vector4(desc.width, desc.height, 1f / desc.width, 1f / desc.height));
            m.SetFloat(Downsample, ds);
            m.SetFloat(HasDepth, hasDepth ? 1f : 0f);

            Vector2 focus = s.FocusOnScreen(camera);
            m.SetVector(Focus, new Vector4(focus.x, focus.y, s.focusRadius, Mathf.Max(0.01f, s.focusSoftness)));
            m.SetFloat(FocusDetail, s.focusDetail);

            m.SetFloat(Blend, s.paintBlend * resScale);
            m.SetFloat(Detail, s.edgeDetail);
            m.SetFloat(BrushGrain, s.brushGrain);
            m.SetFloat(GrainSize, Mathf.Max(1f, s.brushGrainSize * resScale));
            m.SetFloat(StrokeAngle, s.flatAreaStrokeAngle * Mathf.Deg2Rad);
            m.SetFloat(Impasto, s.impasto);
            float a = s.impastoLightAngle * Mathf.Deg2Rad;
            m.SetVector(LightDir, new Vector4(Mathf.Cos(a), Mathf.Sin(a), 0.8f, 0f));

            m.SetFloat(Glow, s.glow);
            m.SetFloat(GlowThreshold, s.glowThreshold);
            m.SetFloat(GlowRadius, s.glowRadius);
            m.SetColor(GlowTint, s.glowTint.linear);

            m.SetColor(HazeTint, s.hazeTint.linear);
            m.SetFloat(Haze, s.haze);
            m.SetVector(HazeRange, new Vector4(s.hazeDistance.x, Mathf.Max(s.hazeDistance.x + 1f, s.hazeDistance.y), 0f, 0f));

            m.SetColor(VarnishTint, s.varnishTint.linear);
            m.SetFloat(Varnish, s.varnish);
            m.SetColor(ShadowTint, s.shadowTint.linear);
            m.SetFloat(Shadow, s.shadowTintStrength);
            m.SetColor(HighlightTint, s.highlightTint.linear);
            m.SetFloat(Highlight, s.highlightTintStrength);
            m.SetFloat(Saturation, s.saturation);
            m.SetFloat(Contrast, s.contrast);
            m.SetFloat(Canvas, s.canvasStrength);
            m.SetFloat(CanvasScale, s.canvasThreads);
            m.SetFloat(Vignette, s.vignette);
        }
    }
}
