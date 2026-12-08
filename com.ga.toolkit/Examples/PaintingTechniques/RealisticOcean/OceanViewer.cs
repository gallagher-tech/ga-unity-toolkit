using UnityEngine;
using UnityEngine.InputSystem;

namespace GAToolkit.Examples.RealisticOcean
{
    /// <summary>
    /// Looking around the Realistic Ocean sample.
    /// Hold the right mouse button to look; WASD to move, Q/E down/up, Shift faster.
    /// 1 = sunset, 2 = morning, 3 = midday (moves the sun).
    /// </summary>
    [AddComponentMenu("GA Toolkit/Examples/Ocean Viewer")]
    public class OceanViewer : MonoBehaviour
    {
        [SerializeField] private Light sun;
        [SerializeField, Min(0.01f)] private float lookSensitivity = 0.12f;
        [SerializeField, Min(0.1f)] private float moveSpeed = 6f;
        [SerializeField, Tooltip("Sun angles (elevation, direction) for keys 1, 2, 3.")]
        private Vector2[] sunPresets = { new Vector2(5f, 250f), new Vector2(22f, 110f), new Vector2(60f, 160f) };

        private float yaw, pitch;

        void Start()
        {
            var e = transform.eulerAngles;
            yaw = e.y;
            pitch = e.x > 180f ? e.x - 360f : e.x;
            if (sun == null) sun = RenderSettings.sun;
        }

        void Update()
        {
            var mouse = Mouse.current;
            var keys = Keyboard.current;
            if (mouse != null && mouse.rightButton.isPressed)
            {
                Vector2 d = mouse.delta.ReadValue() * lookSensitivity;
                yaw += d.x;
                pitch = Mathf.Clamp(pitch - d.y, -85f, 85f);
                transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
            }
            if (keys == null) return;

            Vector3 move = Vector3.zero;
            if (keys.wKey.isPressed) move += transform.forward;
            if (keys.sKey.isPressed) move -= transform.forward;
            if (keys.dKey.isPressed) move += transform.right;
            if (keys.aKey.isPressed) move -= transform.right;
            if (keys.eKey.isPressed) move += Vector3.up;
            if (keys.qKey.isPressed) move -= Vector3.up;
            float speed = moveSpeed * (keys.leftShiftKey.isPressed ? 4f : 1f);
            transform.position += move * (speed * Time.deltaTime);

            if (sun == null) return;
            if (keys.digit1Key.wasPressedThisFrame) SetSun(0);
            if (keys.digit2Key.wasPressedThisFrame) SetSun(1);
            if (keys.digit3Key.wasPressedThisFrame) SetSun(2);
        }

        private void SetSun(int i)
        {
            if (i >= sunPresets.Length) return;
            sun.transform.rotation = Quaternion.Euler(sunPresets[i].x, sunPresets[i].y, 0f);
            DynamicGI.UpdateEnvironment();
        }
    }
}
