using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace GAToolkit.Rendering.PaintingTechniques
{
    /// <summary>
    /// Base render pass for the painting techniques. Runs before URP post-processing (bloom and
    /// tonemapping still apply on top), hands the technique the camera colour, depth and the shared
    /// settings, and swaps the camera colour for whatever the technique returns.
    /// </summary>
    internal abstract class PaintTechniquePass : ScriptableRenderPass
    {
        // ---- Shared shader properties (GAPaintCommon.hlsl).
        protected static readonly int SourceSize = Shader.PropertyToID("_GAT_SourceSize");
        protected static readonly int DepthTex = Shader.PropertyToID("_GAT_DepthTex");
        private static readonly int HasDepth = Shader.PropertyToID("_GAT_HasDepth");
        private static readonly int FocusPos = Shader.PropertyToID("_GAT_FocusPos");
        private static readonly int FocusShape = Shader.PropertyToID("_GAT_FocusShape");
        private static readonly int Sea = Shader.PropertyToID("_GAT_Sea");
        private static readonly int SunDir = Shader.PropertyToID("_GAT_SunDir");
        private static readonly int SunDirView = Shader.PropertyToID("_GAT_SunDirView");
        private static readonly int SunColor = Shader.PropertyToID("_GAT_SunColor");
        private static readonly int Finish = Shader.PropertyToID("_GAT_Finish");
        private static readonly int FinishGrade = Shader.PropertyToID("_GAT_FinishGrade");
        private static readonly int ShadowTint = Shader.PropertyToID("_GAT_ShadowTint");
        private static readonly int HighlightTint = Shader.PropertyToID("_GAT_HighlightTint");
        private static readonly int VarnishTint = Shader.PropertyToID("_GAT_VarnishTint");
        private static readonly int HazeTint = Shader.PropertyToID("_GAT_HazeTint");
        private static readonly int HazeRange = Shader.PropertyToID("_GAT_HazeRange");
        private static readonly int CanvasVignette = Shader.PropertyToID("_GAT_CanvasVignette");
        protected static readonly int BlurDir = Shader.PropertyToID("_GAT_BlurDir");
        protected static readonly int FlowTex = Shader.PropertyToID("_GAT_FlowTex");
        protected static readonly int FlowParams = Shader.PropertyToID("_GAT_FlowParams");
        protected static readonly int TensorScale = Shader.PropertyToID("_GAT_TensorScale");

        protected readonly PaintTechniqueCamera owner;
        protected readonly Material material;

        /// <summary>What the technique needs URP to produce for it (depth, normals).</summary>
        internal virtual ScriptableRenderPassInput RequiredInputs => ScriptableRenderPassInput.Depth;

        protected PaintTechniquePass(PaintTechniqueCamera owner, Material material)
        {
            this.owner = owner;
            this.material = material;
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            requiresIntermediateTexture = true;
        }

        /// <summary>Everything a technique gets for a frame.</summary>
        protected struct Frame
        {
            public RenderGraph graph;
            public UniversalResourceData resources;
            public UniversalCameraData cameraData;
            public TextureHandle source;
            public TextureHandle depth;
            public bool hasDepth;
            public RenderTextureDescriptor desc;   // full resolution, no MSAA, colour only
            public float resScale;                 // screen height / 1080
        }

        /// <summary>Records the technique's passes and returns the painted texture.</summary>
        protected abstract TextureHandle Record(in Frame frame);

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resources = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            if (material == null || owner == null) return;
            if (resources.isActiveTargetBackBuffer)
            {
                owner.MarkSkipped("The camera is drawing straight to the screen at that point (no intermediate texture), so there's nothing to paint over.");
                return;
            }

            TextureHandle source = resources.activeColorTexture;
            if (!source.IsValid())
            {
                owner.MarkSkipped("The camera's colour texture wasn't available.");
                return;
            }

            var desc = cameraData.cameraTargetDescriptor;
            desc.msaaSamples = 1;
            desc.depthStencilFormat = GraphicsFormat.None;
            desc.depthBufferBits = 0;

            TextureHandle depth = resources.cameraDepthTexture;
            var frame = new Frame
            {
                graph = renderGraph,
                resources = resources,
                cameraData = cameraData,
                source = source,
                depth = depth,
                hasDepth = depth.IsValid(),
                desc = desc,
                resScale = desc.height / 1080f,
            };

            PushShared(frame);
            TextureHandle painted = Record(frame);
            if (!painted.IsValid()) return;

            owner.MarkRendered();
            resources.cameraColor = painted;
        }

        // ------------------------------------------------------------------ helpers for techniques

        protected static RenderTextureDescriptor Scaled(RenderTextureDescriptor desc, int divisor)
        {
            desc.width = Mathf.Max(1, desc.width / divisor);
            desc.height = Mathf.Max(1, desc.height / divisor);
            return desc;
        }

        protected static TextureHandle CreateTexture(in Frame f, RenderTextureDescriptor desc, string name, GraphicsFormat format = GraphicsFormat.None)
        {
            if (format != GraphicsFormat.None) desc.graphicsFormat = format;
            return UniversalRenderer.CreateRenderGraphTexture(f.graph, desc, name, false, FilterMode.Bilinear);
        }

        private class BlitData
        {
            public TextureHandle source;
            public Material material;
            public int pass;
            public readonly List<(int id, TextureHandle tex)> inputs = new List<(int, TextureHandle)>();
            public readonly List<(int id, Vector4 value)> vectors = new List<(int, Vector4)>();
        }

        /// <summary>
        /// A fullscreen pass: reads <paramref name="source"/> as _BlitTexture plus any extra textures,
        /// writes <paramref name="destination"/>. The scene depth is always bound when it exists.
        /// Vectors are set when the pass runs, so the same property can differ between passes.
        /// </summary>
        protected void Blit(in Frame f, string name, TextureHandle source, TextureHandle destination, int pass,
                            (int id, TextureHandle tex)[] inputs = null, (int id, Vector4 value)[] vectors = null)
        {
            using (var builder = f.graph.AddRasterRenderPass<BlitData>(name, out var data))
            {
                data.source = source;
                data.material = material;
                data.pass = pass;
                data.inputs.Clear();
                data.vectors.Clear();
                builder.UseTexture(source, AccessFlags.Read);
                if (f.hasDepth)
                {
                    builder.UseTexture(f.depth, AccessFlags.Read);
                    data.inputs.Add((DepthTex, f.depth));
                }
                if (inputs != null)
                {
                    foreach (var input in inputs)
                    {
                        if (!input.tex.IsValid()) continue;
                        builder.UseTexture(input.tex, AccessFlags.Read);
                        data.inputs.Add(input);
                    }
                }
                if (vectors != null) data.vectors.AddRange(vectors);
                builder.SetRenderAttachment(destination, 0, AccessFlags.Write);
                builder.SetRenderFunc((BlitData d, RasterGraphContext ctx) =>
                {
                    foreach (var input in d.inputs)
                    {
                        RTHandle handle = input.tex;
                        d.material.SetTexture(input.id, handle);
                    }
                    foreach (var v in d.vectors) d.material.SetVector(v.id, v.value);
                    Blitter.BlitTexture(ctx.cmd, d.source, new Vector4(1f, 1f, 0f, 0f), d.material, d.pass);
                });
            }
        }

        /// <summary>
        /// The usual "which way do the forms run" chain: structure tensor at 1/downsample resolution,
        /// a separable blur, then the stroke-direction field (bent to the wave crests on the sea).
        /// Uses the shader's passes 0 (tensor), 1 (blur) and 2 (flow). Bind the result as _GAT_FlowTex.
        /// </summary>
        protected TextureHandle BuildFlow(in Frame f, int downsample, float blurPixels, float fallbackAngleDegrees)
        {
            int ds = Mathf.Clamp(downsample, 1, 4);
            var desc = Scaled(f.desc, ds);
            TextureHandle raw = CreateTexture(f, desc, "_GATTensorRaw", GraphicsFormat.R16G16B16A16_SFloat);
            TextureHandle blurH = CreateTexture(f, desc, "_GATTensorH", GraphicsFormat.R16G16B16A16_SFloat);
            TextureHandle blurred = CreateTexture(f, desc, "_GATTensor", GraphicsFormat.R16G16B16A16_SFloat);
            TextureHandle flow = CreateTexture(f, desc, "_GATFlow", GraphicsFormat.R16G16B16A16_SFloat);

            var scale = new Vector4(ds, 0f, 0f, 0f);
            float sigma = Mathf.Max(0.5f, blurPixels * f.resScale / ds);
            Blit(f, "GA Paint Tensor", f.source, raw, 0, null, new[] { (TensorScale, scale) });
            Blit(f, "GA Paint Tensor Blur H", raw, blurH, 1, null,
                 new[] { (BlurDir, new Vector4(1f / desc.width, 0f, sigma, 0f)) });
            Blit(f, "GA Paint Tensor Blur V", blurH, blurred, 1, null,
                 new[] { (BlurDir, new Vector4(0f, 1f / desc.height, sigma, 0f)) });
            Blit(f, "GA Paint Flow", blurred, flow, 2, null,
                 new[] { (FlowParams, new Vector4(fallbackAngleDegrees * Mathf.Deg2Rad, 0f, 0f, 0f)) });
            return flow;
        }

        // ------------------------------------------------------------------ shared settings

        private void PushShared(in Frame f)
        {
            var m = material;
            var o = owner;
            var camera = f.cameraData.camera;
            m.SetVector(SourceSize, new Vector4(f.desc.width, f.desc.height, 1f / f.desc.width, 1f / f.desc.height));
            m.SetFloat(HasDepth, f.hasDepth ? 1f : 0f);
            if (!f.hasDepth) m.SetTexture(DepthTex, Texture2D.blackTexture);

            // Focus: world position (the shader projects it, so it lines up whatever the platform's
            // texture orientation); w = 0 when there's no focus or it's behind the camera.
            bool hasFocus = o.focus != null &&
                            Vector3.Dot(o.focus.position - camera.transform.position, camera.transform.forward) > 0f;
            Vector3 fp = hasFocus ? o.focus.position : Vector3.zero;
            m.SetVector(FocusPos, new Vector4(fp.x, fp.y, fp.z, hasFocus ? 1f : 0f));
            m.SetVector(FocusShape, new Vector4(o.focusRadius, Mathf.Max(0.01f, o.focusSoftness), o.focusDetail, 0f));

            float yaw = o.seaStrokeYaw * Mathf.Deg2Rad;
            m.SetVector(Sea, new Vector4(o.hasSea ? 1f : 0f, o.seaLevel, yaw, o.seaStrokesFromWaves));

            Light sun = o.FindSun();
            Vector3 toSun = sun != null ? -sun.transform.forward : new Vector3(0.3f, 0.6f, 0.4f).normalized;
            Vector3 toSunView = camera.worldToCameraMatrix.MultiplyVector(toSun);
            Color sunColor = sun != null ? sun.color.linear * Mathf.Max(0f, sun.intensity) : Color.white;
            m.SetVector(SunDir, new Vector4(toSun.x, toSun.y, toSun.z, 0f));
            // View space has -z into the screen; the painted canvas faces the viewer (+z), so a sun
            // in front of the camera lights the canvas grazingly from its screen direction.
            m.SetVector(SunDirView, new Vector4(toSunView.x, toSunView.y, Mathf.Abs(toSunView.z) * 0.5f + 0.35f, 0f));
            m.SetColor(SunColor, sunColor);

            var fin = o.finish;
            m.SetVector(Finish, new Vector4(fin.enabled ? 1f : 0f, fin.saturation, fin.contrast, fin.varnish));
            m.SetVector(FinishGrade, new Vector4(fin.shadowTintStrength, fin.highlightTintStrength, fin.haze, 0f));
            m.SetColor(ShadowTint, fin.shadowTint.linear);
            m.SetColor(HighlightTint, fin.highlightTint.linear);
            m.SetColor(VarnishTint, fin.varnishTint.linear);
            m.SetColor(HazeTint, fin.hazeTint.linear);
            m.SetVector(HazeRange, new Vector4(fin.hazeDistance.x, Mathf.Max(fin.hazeDistance.x + 1f, fin.hazeDistance.y), 0f, 0f));
            m.SetVector(CanvasVignette, new Vector4(fin.canvas, fin.canvasThreads, fin.vignette, 0f));
        }
    }
}
