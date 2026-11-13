using UnityEngine;

namespace GAToolkit.Water
{
    /// <summary>
    /// Leaves a foam wake behind an object moving through the water (a boat, a swimmer, a
    /// floating crate pushed by waves). Uses its Rigidbody's speed if it has one, otherwise how far
    /// the transform moved. Only makes a wake while it is at the waterline.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Water/Water Wake")]
    [DisallowMultipleComponent]
    public class WaterWake : MonoBehaviour
    {
        [Min(0.05f), Tooltip("Width of the object at the waterline (metres).")]
        public float width = 1.5f;

        [Tooltip("Where the wake starts, in local space (usually the back of the object).")]
        public Vector3 sternOffset = new Vector3(0f, 0f, -1f);

        [Min(0f), Tooltip("Slowest speed (m/s) that leaves a wake.")]
        public float minSpeed = 0.4f;

        [Min(0.05f), Tooltip("Metres travelled between wake puffs. Smaller = denser wake.")]
        public float spacing = 0.6f;

        [Min(0f), Tooltip("How far above or below the water surface (metres) the stern can be and still make a wake.")]
        public float waterlineTolerance = 0.6f;

        [Tooltip("Leave empty to use the scene's WaterManager.")]
        public WaterManager waterManager;

        private Rigidbody body;
        private Vector3 lastPosition;
        private float travelled;

        void OnEnable()
        {
            if (waterManager == null) waterManager = WaterManager.Find();
            body = GetComponent<Rigidbody>();
            lastPosition = transform.position;
        }

        void Update()
        {
            if (waterManager == null || Time.deltaTime <= 0f) return;

            Vector3 pos = transform.position;
            Vector3 velocity = body != null ? body.linearVelocity : (pos - lastPosition) / Time.deltaTime;
            lastPosition = pos;

            velocity.y = 0f;
            float speed = velocity.magnitude;
            if (speed < minSpeed) { travelled = 0f; return; }

            Vector3 stern = transform.TransformPoint(sternOffset);
            float water = waterManager.GetHeight(stern);
            if (Mathf.Abs(stern.y - water) > waterlineTolerance) return;

            travelled += speed * Time.deltaTime;
            while (travelled >= spacing)
            {
                travelled -= spacing;
                waterManager.Wake(new Vector3(stern.x, water, stern.z), velocity, width);
            }
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 1f, 1f, 0.8f);
            Vector3 s = transform.TransformPoint(sternOffset);
            Gizmos.DrawLine(s - transform.right * width * 0.5f, s + transform.right * width * 0.5f);
        }
    }
}
