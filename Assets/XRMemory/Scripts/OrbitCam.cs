// 간단한 궤도 카메라: 우클릭 드래그 회전, 휠 확대·축소, 가운데 버튼 드래그 이동. 시점 전환(FlyTo)은 부드럽게 이동.
using UnityEngine;

namespace XRMemory
{
    public class OrbitCam : MonoBehaviour
    {
        public Vector3 target = new Vector3(0.4f, 0.9f, -0.3f);
        public float distance = 5.5f, yaw = -130f, pitch = 22f;
        public float minDist = 0.4f, maxDist = 30f;

        Vector3 flyTarget; float flyDist, flyYaw, flyPitch, flyK = 1f;

        public void Set(Vector3 t, float dist, float yawDeg, float pitchDeg, bool smooth)
        {
            if (!smooth) { target = t; distance = dist; yaw = yawDeg; pitch = pitchDeg; flyK = 1f; Apply(); return; }
            flyTarget = t; flyDist = dist; flyYaw = yawDeg; flyPitch = pitchDeg; flyK = 0f;
        }

        void LateUpdate()
        {
            if (flyK < 1f)
            {
                flyK = Mathf.Min(1f, flyK + Time.unscaledDeltaTime * 1.6f);
                float e = 1f - Mathf.Pow(1f - flyK, 3f);
                target = Vector3.Lerp(target, flyTarget, e);
                distance = Mathf.Lerp(distance, flyDist, e);
                yaw = Mathf.LerpAngle(yaw, flyYaw, e);
                pitch = Mathf.Lerp(pitch, flyPitch, e);
            }
            var d = InputCompat.MouseDelta;
            if (InputCompat.RightHeld) { yaw += d.x * 4f; pitch = Mathf.Clamp(pitch - d.y * 4f, -5f, 85f); flyK = 1f; }
            if (InputCompat.MiddleHeld)
            {
                var r = transform.right * (-d.x * distance * 0.02f) + transform.up * (-d.y * distance * 0.02f);
                target += r; flyK = 1f;
            }
            var s = InputCompat.Scroll;
            if (Mathf.Abs(s) > 0.001f) { distance = Mathf.Clamp(distance * Mathf.Pow(0.88f, s), minDist, maxDist); flyK = 1f; }
            Apply();
        }

        void Apply()
        {
            var rot = Quaternion.Euler(pitch, yaw, 0f);
            transform.position = target + rot * new Vector3(0f, 0f, -distance);
            transform.rotation = rot;
        }
    }
}
