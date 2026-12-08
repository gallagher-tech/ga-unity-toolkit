using GAToolkit.Examples.CozyDesignerV2;
using GAToolkit.Examples.StylizedWater3DesignerV2;
using UnityEngine;

namespace GAToolkit.Examples.ComboDesignerV2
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
