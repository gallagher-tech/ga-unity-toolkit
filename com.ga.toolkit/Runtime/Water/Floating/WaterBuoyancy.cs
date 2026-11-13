using UnityEngine;

namespace GAToolkit.Water
{
    /// <summary>
    /// Makes a Rigidbody float on the water and ride the waves.
    ///
    /// The water is sampled at a few float points around the object. Each point under water pushes
    /// up, so the object bobs, tilts with the waves and settles. Splashes when it drops in.
    /// Works with any water that answers height queries (e.g. the Stylized Water 3 adapter); with
    /// none, it floats on the WaterManager's fallback level.
    /// </summary>
    [AddComponentMenu("GA Toolkit/Water/Water Buoyancy")]
    [RequireComponent(typeof(Rigidbody))]
    [DisallowMultipleComponent]
    public class WaterBuoyancy : MonoBehaviour
    {
        #region Inspector

        [Tooltip("Points (in this object's local space) where the water is sampled. Leave empty to use the four bottom corners of the object's colliders.")]
        public Vector3[] floatPoints = new Vector3[0];

        [Range(0.5f, 5f), Tooltip("How strongly it floats. 1 = only just floats (float points sink to Full Force Depth). 2 = they sink half as far. Higher = rides higher.")]
        public float floatiness = 2f;

        [Min(0.01f), Tooltip("Depth (metres) at which a float point pushes with full force. Smaller = stiffer, bouncier bobbing.")]
        public float fullForceDepth = 0.5f;

        [Range(0f, 10f), Tooltip("How quickly bobbing up and down dies away.")]
        public float settle = 1.5f;

        [Range(0f, 10f), Tooltip("How quickly rocking and spinning dies away. Lower = rocks more.")]
        public float rockDamping = 1f;

        [Range(0f, 5f), Tooltip("Drag on sliding across the water.")]
        public float waterDrag = 0.5f;

        [Header("Splashes")]
        [Tooltip("Splash when it drops into the water.")]
        public bool splashOnEntry = true;

        [Min(0f), Tooltip("Downward speed (m/s) needed to splash.")]
        public float splashSpeed = 1.5f;

        [Tooltip("Leave empty to use the scene's WaterManager.")]
        public WaterManager waterManager;

        #endregion

        private Rigidbody body;
        private Vector3[] points;
        private bool wasInWater;
        private float lastSplashTime = -10f;

        /// <summary>0-1: how much of the object is under water (by float points).</summary>
        public float Submerged { get; private set; }

        /// <summary>True when any float point is under water.</summary>
        public bool InWater => Submerged > 0f;

        void Awake()
        {
            body = GetComponent<Rigidbody>();
            points = floatPoints != null && floatPoints.Length > 0 ? floatPoints : CornersFromColliders();
        }

        void OnEnable()
        {
            if (waterManager == null) waterManager = WaterManager.Find();
        }

        /// <summary>Four bottom corners of the colliders' bounds, in local space.</summary>
        private Vector3[] CornersFromColliders()
        {
            var colliders = GetComponentsInChildren<Collider>();
            if (colliders.Length == 0) return new[] { Vector3.zero };

            Bounds b = colliders[0].bounds;
            for (int i = 1; i < colliders.Length; i++) b.Encapsulate(colliders[i].bounds);

            Vector3 c = transform.InverseTransformPoint(b.center);
            Vector3 e = transform.InverseTransformVector(b.extents);
            e = new Vector3(Mathf.Abs(e.x), Mathf.Abs(e.y), Mathf.Abs(e.z)) * 0.8f;
            float y = c.y - e.y;
            return new[]
            {
                new Vector3(c.x - e.x, y, c.z - e.z), new Vector3(c.x + e.x, y, c.z - e.z),
                new Vector3(c.x - e.x, y, c.z + e.z), new Vector3(c.x + e.x, y, c.z + e.z),
            };
        }

        void FixedUpdate()
        {
            if (waterManager == null) return;

            float share = 1f / points.Length;
            float submergedSum = 0f;
            Vector3 lowest = transform.position;
            Vector3 up = -Physics.gravity;

            for (int i = 0; i < points.Length; i++)
            {
                Vector3 p = transform.TransformPoint(points[i]);
                float depth = waterManager.GetHeight(p) - p.y;
                if (depth <= 0f) continue;

                float under = Mathf.Clamp01(depth / fullForceDepth);
                submergedSum += under;
                if (p.y < lowest.y) lowest = p;

                // Lift: enough at 'floatiness' 1 to just hold the weight when fully under.
                body.AddForceAtPosition(up * (body.mass * floatiness * under * share), p, ForceMode.Force);

                // Settle: damp the vertical motion of this point.
                Vector3 v = body.GetPointVelocity(p);
                body.AddForceAtPosition(Vector3.up * (-v.y * settle * body.mass * under * share), p, ForceMode.Force);
            }

            Submerged = submergedSum * share;

            if (Submerged > 0f)
            {
                Vector3 flat = body.linearVelocity; flat.y = 0f;
                body.AddForce(-flat * (waterDrag * body.mass * Submerged), ForceMode.Force);
                body.AddTorque(-body.angularVelocity * (rockDamping * body.mass * Submerged), ForceMode.Force);
            }

            bool inWater = Submerged > 0f;
            if (inWater && !wasInWater && splashOnEntry && Time.time - lastSplashTime > 0.5f)
            {
                float down = -body.linearVelocity.y;
                if (down >= splashSpeed)
                {
                    lastSplashTime = Time.time;
                    Vector3 at = new Vector3(transform.position.x, waterManager.GetHeight(transform.position), transform.position.z);
                    waterManager.Splash(at, Mathf.Clamp01(down / (splashSpeed * 4f)));
                }
            }
            wasInWater = inWater;
        }

        void OnDrawGizmosSelected()
        {
            var pts = Application.isPlaying && points != null ? points : floatPoints;
            if (pts == null) return;
            Gizmos.color = new Color(0.2f, 0.7f, 1f);
            foreach (var p in pts) Gizmos.DrawWireSphere(transform.TransformPoint(p), 0.08f);
        }
    }
}
