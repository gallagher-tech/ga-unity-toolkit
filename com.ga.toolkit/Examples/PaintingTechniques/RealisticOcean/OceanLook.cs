using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace GAToolkit.Examples.RealisticOcean
{
    /// <summary>
    /// Camera finish for the Realistic Ocean sample: HDR with film-like (ACES) tonemapping so bright
    /// sun reflections roll off softly instead of clipping to flat white, a little bloom on the
    /// sun path, and light colour grading. Built while playing; nothing is saved.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Examples/Ocean Look")]
    [RequireComponent(typeof(Camera))]
    public class OceanLook : MonoBehaviour
    {
        [Range(-2f, 2f)] public float exposure = 0f;
        [Range(0f, 2f)] public float bloom = 0.35f;
        [Range(-50f, 50f)] public float contrast = 8f;
        [Range(-50f, 50f)] public float saturation = 5f;

        private Volume volume;
        private VolumeProfile profile;
        private ColorAdjustments grade;
        private Bloom glow;

        void OnEnable()
        {
            var cam = GetComponent<Camera>();
            cam.allowHDR = true;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;

            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.value = TonemappingMode.ACES;
            glow = profile.Add<Bloom>(true);
            glow.threshold.value = 1.1f;
            glow.scatter.value = 0.6f;
            grade = profile.Add<ColorAdjustments>(true);

            var go = new GameObject("Ocean Look (runtime)") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 50f;
            volume.sharedProfile = profile;
            Update();
        }

        void Update()
        {
            if (grade == null) return;
            grade.postExposure.value = exposure;
            grade.contrast.value = contrast;
            grade.saturation.value = saturation;
            glow.intensity.value = bloom;
        }

        void OnDisable()
        {
            if (volume != null) Destroy(volume.gameObject);
            if (profile != null) Destroy(profile);
        }
    }
}
