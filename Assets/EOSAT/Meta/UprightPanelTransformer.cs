// UprightPanelTransformer.cs - ISDK transformer for floating screens: moves in full 3D (up / down, left / right,
// closer / farther) following the grab point, but NEVER pitches or rolls - the screen stays upright like a window.
// Yaw turns smoothly so the screen keeps facing the user as it is carried around them (faceUser).
// Set as both the One Grab and Two Grab Transformer on the screen's Grabbable (EosatCombinedSceneBuilder does this).

using Oculus.Interaction;
using UnityEngine;

namespace Eosat.Meta
{
    public class UprightPanelTransformer : MonoBehaviour, ITransformer
    {
        [Tooltip("Keep facing the user while being moved (yaw only). Off = keep the yaw it had when grabbed.")]
        public bool faceUser = true;
        [Tooltip("Eyes. Auto: the main camera.")]
        public Transform head;

        IGrabbable grabbable;
        Vector3 offset;          // object position - grab point, world
        float yawOffset, fixedYaw;
        Vector3 lockedScale;

        public void Initialize(IGrabbable g) => grabbable = g;

        Vector3 GrabPoint()
        {
            var pts = grabbable.GrabPoints;
            if (pts.Count == 0) return grabbable.Transform.position;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < pts.Count; i++) sum += pts[i].position;
            return sum / pts.Count;
        }

        static float Yaw(Vector3 dir) => Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;

        public void BeginTransform()
        {
            var t = grabbable.Transform;
            if (!head && Camera.main) head = Camera.main.transform;
            offset = t.position - GrabPoint();
            lockedScale = t.localScale;
            Vector3 f = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            fixedYaw = f.sqrMagnitude > 1e-6f ? Yaw(f) : t.eulerAngles.y;
            if (head)
            {
                Vector3 toPanel = Vector3.ProjectOnPlane(t.position - head.position, Vector3.up);
                yawOffset = toPanel.sqrMagnitude > 1e-6f ? Mathf.DeltaAngle(Yaw(toPanel), fixedYaw) : 0f;
            }
        }

        public void UpdateTransform()
        {
            var t = grabbable.Transform;
            Vector3 pos = GrabPoint() + offset;
            float yaw = fixedYaw;
            if (faceUser && head)
            {
                Vector3 toPanel = Vector3.ProjectOnPlane(pos - head.position, Vector3.up);
                if (toPanel.sqrMagnitude > 1e-6f) yaw = Yaw(toPanel) + yawOffset;
            }
            t.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));      // pitch = roll = 0, always
            t.localScale = lockedScale;
        }

        public void EndTransform() { }
    }
}
