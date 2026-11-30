using UnityEngine;

namespace MockupBleLink
{
    // View navigation only. No raycasts, physical-key handlers or model button actions.
    [ExecuteAlways]
    public sealed class MockupOrbitCamera : MonoBehaviour
    {
        public Vector3 target = new Vector3(0.4f, 0.9f, -0.3f);
        public float distance = 5.5f, yaw = -130f, pitch = 22f;
        public float minDist = 0.4f, maxDist = 30f;

        void LateUpdate()
        {
            if (Application.isPlaying)
            {
                var delta = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
                if (Input.GetMouseButton(1))
                {
                    yaw += delta.x * 4f;
                    pitch = Mathf.Clamp(pitch - delta.y * 4f, -5f, 85f);
                }
                if (Input.GetMouseButton(2))
                    target += (transform.right * -delta.x + transform.up * -delta.y) * distance * 0.02f;
                distance = Mathf.Clamp(distance * Mathf.Pow(0.88f, Input.mouseScrollDelta.y), minDist, maxDist);
            }
            var rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.SetPositionAndRotation(target + rotation * new Vector3(0, 0, -distance), rotation);
        }
    }
}
