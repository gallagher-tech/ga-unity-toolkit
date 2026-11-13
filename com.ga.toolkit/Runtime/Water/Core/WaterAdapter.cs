using UnityEngine;

namespace GAToolkit.Water
{
    /// <summary>
    /// Base class for water adapter components. Connects itself to the WaterManager while enabled:
    /// the one assigned in the inspector, or else the scene's WaterManager. Also implement
    /// IWaterHeightProvider on the subclass to answer height queries; registration picks it up.
    /// </summary>
    public abstract class WaterAdapter : MonoBehaviour, IWaterAdapter
    {
        [SerializeField, Tooltip("Leave empty to use the scene's WaterManager.")]
        protected WaterManager waterManager;

        protected WaterManager Manager => waterManager;

        protected virtual void OnEnable()
        {
            if (waterManager == null)
                waterManager = WaterManager.Find();

            if (waterManager != null)
                waterManager.Register(this);
            else
                Debug.LogWarning($"[{GetType().Name}] No WaterManager found in the scene.", this);
        }

        protected virtual void OnDisable()
        {
            if (waterManager != null)
                waterManager.Unregister(this);
        }

        public abstract void ApplyWater(in ResolvedWater water);
    }
}
