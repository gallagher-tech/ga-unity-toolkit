using GAToolkit.Examples.CozyDesigner;
using GAToolkit.Examples.StylizedWater3Designer;
using UnityEngine;

namespace GAToolkit.Examples.ComboDesigner
{
    /// <summary>
    /// A weather environment and a water environment that belong together. The two parts stay
    /// their own assets: each can still be used on its own (in the weather or water designer, or
    /// another scene). Whether rain ripples follow the weather's rain is part of the water (Follow the rain).
    /// </summary>
    [CreateAssetMenu(menuName = "GA Toolkit/Weather + Water Environment", fileName = "New Weather Water Environment")]
    public class WeatherWaterEnvironment : ScriptableObject
    {
        public CozyEnvironment weather;
        public WaterEnvironment water;
    }
}
