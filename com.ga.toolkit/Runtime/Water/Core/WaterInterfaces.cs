using UnityEngine;

namespace GAToolkit.Water
{
    /// <summary>Shows the blended water each frame with some package (e.g. Stylized Water 3).</summary>
    public interface IWaterAdapter
    {
        void ApplyWater(in ResolvedWater water);
    }

    /// <summary>
    /// Answers "how high is the water here?" so things can float. A package adapter that knows its
    /// own wave maths implements this. Return false when the point is not over this water.
    /// </summary>
    public interface IWaterHeightProvider
    {
        bool TryGetHeight(Vector3 worldPosition, out float height);
    }

    /// <summary>
    /// Adjusts the blended water before adapters see it (e.g. the weather link: wind builds the
    /// waves, rain adds ripples). Lower Order runs first.
    /// </summary>
    public interface IWaterModifier
    {
        int Order { get; }
        void ModifyWater(ref ResolvedWater water);
    }

    /// <summary>
    /// Draws splashes and wakes. Rain ripples are drawn from ResolvedWater.RainRipples.
    /// The toolkit's own WaterEffects implements this; a package add-on (e.g. SW3 Dynamic Effects)
    /// can replace it by implementing it too. The most recently enabled one is used.
    /// </summary>
    public interface IWaterEffects
    {
        /// <param name="strength">0-1, roughly how hard the object hit the water.</param>
        void Splash(Vector3 position, float strength);

        /// <param name="velocity">The object's velocity across the water.</param>
        /// <param name="width">Width of the object at the waterline, in metres.</param>
        void Wake(Vector3 position, Vector3 velocity, float width);
    }
}
