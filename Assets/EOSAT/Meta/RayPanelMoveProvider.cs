// RayPanelMoveProvider.cs - ISDK movement provider for LASER (ray) drags of a screen, like moving a desktop window:
//   - the grabbed point rides on the laser, so pointing left / right / up / down moves the screen there (full 3D)
//   - push / pull: hand travel along the laser x pushPullGain, or either thumbstick up / down
//   - distance from the hand stays within [minDistance, maxDistance]
// Rotation is decided by UprightPanelTransformer (never pitches or rolls). Replaces RayDepthOnlyProvider (depth only + tilt).

using Oculus.Interaction;
using UnityEngine;

namespace Eosat.Meta
{
    public class RayPanelMoveProvider : MonoBehaviour, IMovementProvider
    {
        [Tooltip("Hand moves 10 cm along the laser -> the screen moves 10 cm x this (on top of riding the laser).")]
        [Range(1f, 8f)] public float pushPullGain = 3f;
        [Tooltip("Thumbstick up / down while holding: distance changes by this fraction of the current distance per second.")]
        [Range(0f, 4f)] public float stickSpeed = 1.2f;
        [Range(0f, 0.5f)] public float stickDeadZone = 0.2f;
        [Tooltip("Closest / farthest the screen can get from the hand along the laser (m).")]
        public float minDistance = 0.45f;
        public float maxDistance = 2.2f;

        public IMovement CreateMovement() => new Movement(this);

        class Movement : IMovement
        {
            readonly RayPanelMoveProvider cfg;
            Pose source = Pose.identity, origin0 = Pose.identity;
            Vector3 offsetInRay;            // grab point relative to the ray at grab time (ray-local)
            float stickOffset, currentDistance;

            public Movement(RayPanelMoveProvider cfg) { this.cfg = cfg; }

            public Pose Pose { get; private set; } = Pose.identity;
            public bool Stopped => true;

            public void StopAndSetPose(Pose pose) { Pose = source = pose; }

            public void MoveTo(Pose target)
            {
                origin0 = target;
                offsetInRay = Quaternion.Inverse(target.rotation) * (source.position - target.position);
                currentDistance = offsetInRay.z;
                stickOffset = 0f;
                UpdateTarget(target);
            }

            public void UpdateTarget(Pose target)
            {
                float push = Vector3.Dot(target.position - origin0.position, origin0.forward) * (cfg.pushPullGain - 1f);
                float wanted = offsetInRay.z + push + stickOffset;
                float lo = Mathf.Min(cfg.minDistance, offsetInRay.z), hi = Mathf.Max(cfg.maxDistance, offsetInRay.z);
                float d = Mathf.Clamp(wanted, lo, hi);
                stickOffset += d - wanted;                          // don't wind up past the limits
                currentDistance = d;
                Vector3 off = offsetInRay; off.z = d;
                // The grabbed point rides on the laser (sideways and vertical moves follow the pointer).
                Pose = new Pose(target.position + target.rotation * off, source.rotation);
            }

            public void Tick()
            {
                float a = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.Touch).y;
                float b = OVRInput.Get(OVRInput.Axis2D.SecondaryThumbstick, OVRInput.Controller.Touch).y;
                float y = Mathf.Abs(a) > Mathf.Abs(b) ? a : b;
                if (Mathf.Abs(y) < cfg.stickDeadZone) return;
                y = Mathf.Sign(y) * Mathf.InverseLerp(cfg.stickDeadZone, 1f, Mathf.Abs(y));
                stickOffset += y * cfg.stickSpeed * Mathf.Max(0.5f, currentDistance) * Time.deltaTime;
            }
        }
    }
}
