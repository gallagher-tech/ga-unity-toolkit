using UnityEngine;
using UnityEngine.Rendering.RenderGraphModule;

namespace GAToolkit.Rendering.PaintingTechniques
{
    /// <summary>
    /// Painting technique 5 (experiment): the anisotropic Kuwahara filter (Kyprianidis et al. 2009,
    /// with polynomial weights; the version popularised by Acerola) - the classic "oil painting
    /// filter". Flattens the image into passages of paint stretched along the forms while keeping
    /// edges sharp. Included for comparison: it tends towards the abstract look we steered away from.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Rendering/Painting Techniques/Anisotropic Kuwahara Camera")]
    public class AnisotropicKuwaharaCamera : PaintTechniqueCamera
    {
        [Header("Directions")]
        [Range(1, 4)] public int directionDownsample = 1;

        [Range(0.5f, 12f), Tooltip("How much the directions are smoothed, in pixels (at 1080p).")]
        public float directionSmoothing = 2f;

        [Range(-180f, 180f), Tooltip("Direction where the image is flat (open sky), in degrees on screen.")]
        public float flatAreaStrokeAngle = 10f;

        [Header("Filter")]
        [Range(1f, 12f), Tooltip("Filter radius, in pixels (at 1080p). Bigger = broader passages of paint (and slower).")]
        public float radius = 5f;

        [Range(0.1f, 4f), Tooltip("How much the filter stretches along the forms. Lower = more elongated.")]
        public float eccentricity = 1f;

        [Range(1f, 100f), Tooltip("How strongly uneven sectors are ignored.")]
        public float hardness = 8f;

        [Range(1f, 18f), Tooltip("How sharply the most even sector wins.")]
        public float sharpness = 8f;

        [Range(0.01f, 2f), Tooltip("Overlap of the 8 sectors (radians). Higher = smoother blending between sectors.")]
        public float zeroCrossing = 0.58f;

        protected override string ShaderName => "Hidden/GA/PaintTechniques/AnisotropicKuwahara";

        internal override PaintTechniquePass CreatePass(Material material) => new Pass(this, material);

        private class Pass : PaintTechniquePass
        {
            private static readonly int Kuwahara = Shader.PropertyToID("_GAT_Kuwahara");
            private static readonly int Kuwahara2 = Shader.PropertyToID("_GAT_Kuwahara2");

            private AnisotropicKuwaharaCamera S => (AnisotropicKuwaharaCamera)owner;

            public Pass(PaintTechniqueCamera owner, Material material) : base(owner, material) { }

            protected override TextureHandle Record(in Frame f)
            {
                var s = S;
                material.SetVector(Kuwahara, new Vector4(s.radius * f.resScale, s.eccentricity, s.hardness, s.sharpness));
                material.SetVector(Kuwahara2, new Vector4(s.zeroCrossing, 0f, 0f, 0f));

                TextureHandle flow = BuildFlow(f, s.directionDownsample, s.directionSmoothing, s.flatAreaStrokeAngle);
                TextureHandle output = CreateTexture(f, f.desc, "_GATKuwaharaOut");
                Blit(f, "GA Anisotropic Kuwahara", f.source, output, 3, new[] { (FlowTex, flow) });
                return output;
            }
        }
    }
}
