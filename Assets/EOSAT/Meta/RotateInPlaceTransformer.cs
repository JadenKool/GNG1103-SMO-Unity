// RotateInPlaceTransformer.cs  -  Meta Interaction SDK (ITransformer)
// MR globe: grab (hand or laser) to SPIN the Earth about its own polar axis. Nothing else moves:
// the globe parent, the orbit, the spacecraft and the miniature Sun stay exactly where they are.
//   Case A - near-hand grab on the surface: the grabbed point's angle around the polar axis x swingGain.
//   Case B - laser grab (grab point starts at / near the centre, see RayGlobeSpinProvider): sideways sweep of the
//            grab point across the view x raySpinDegPerMetre (25 cm sweep = 60 deg at 240).
// The spin is added to EarthController.userSpinDeg; without an EarthController the grabbed object turns about its axis.
// Set as both the One Grab and Two Grab Transformer on the globe's Grabbable (the builder does this).

using Oculus.Interaction;
using UnityEngine;

namespace Eosat.Meta
{
    public class RotateInPlaceTransformer : MonoBehaviour, ITransformer
    {
        [Tooltip("1 = the grabbed point follows the hand exactly; higher spins further per hand movement.")]
        [SerializeField, Range(0.5f, 6f)] float swingGain = 1.5f;
        [Tooltip("Laser grab: degrees of spin per metre the grab point sweeps sideways.")]
        [SerializeField] float raySpinDegPerMetre = 240f;
        [Tooltip("Earth whose body spins (userSpinDeg). Empty = spin the grabbed object about its own up axis.")]
        [SerializeField] EarthController earth;
        [Tooltip("CenterEyeAnchor: 'sideways' for a laser sweep. Empty = main camera.")]
        [SerializeField] Transform viewer;

        IGrabbable grabbable;
        Vector3 lockedPos, lockedScale, startDir, startGrabPos;
        Quaternion lockedRot;
        float startSpin;

        public void Initialize(IGrabbable g) => grabbable = g;

        Vector3 PolarAxis => earth && earth.earthBody && earth.earthBody.parent ? earth.earthBody.parent.up : lockedRot * Vector3.up;

        Vector3 ViewForward
        {
            get
            {
                if (viewer) return viewer.forward;
                var cam = Camera.main;
                return cam ? cam.transform.forward : Vector3.forward;
            }
        }

        public void BeginTransform()
        {
            var t = grabbable.Transform;
            lockedPos = t.position; lockedScale = t.localScale; lockedRot = t.rotation;
            startSpin = earth ? earth.userSpinDeg : 0f;
            startGrabPos = grabbable.GrabPoints.Count > 0 ? grabbable.GrabPoints[0].position : lockedPos;
            startDir = startGrabPos - lockedPos;
        }

        public void UpdateTransform()
        {
            var t = grabbable.Transform;
            float deg = grabbable.GrabPoints.Count > 0 ? SpinDegrees(grabbable.GrabPoints[0].position) : 0f;

            if (earth) { earth.userSpinDeg = Mathf.Repeat(startSpin + deg + 180f, 360f) - 180f; t.SetPositionAndRotation(lockedPos, lockedRot); }
            else t.SetPositionAndRotation(lockedPos, Quaternion.AngleAxis(deg, PolarAxis) * lockedRot);
            t.localScale = lockedScale;    // fixed size, fixed place
        }

        /// <summary>Spin (deg) for the grab point now at curPos, relative to the grab start.</summary>
        public float SpinDegrees(Vector3 curPos)
        {
            Vector3 axis = PolarAxis;
            if (Vector3.ProjectOnPlane(startDir, axis).sqrMagnitude >= 0.01f)          // A: surface point >= 10 cm off the axis
                return SpinAngle(startDir, curPos - lockedPos, axis) * swingGain;
            Vector3 right = Vector3.Cross(axis, ViewForward);                          // B: sideways sweep across the view
            if (right.sqrMagnitude < 1e-6f) right = Vector3.Cross(axis, Vector3.forward);
            return -Vector3.Dot(curPos - startGrabPos, right.normalized) * raySpinDegPerMetre;
        }

        public void EndTransform() { }

        /// <summary>Signed angle (deg) from a to b measured around axis, ignoring the components along the axis.</summary>
        public static float SpinAngle(Vector3 a, Vector3 b, Vector3 axis)
        {
            Vector3 pa = Vector3.ProjectOnPlane(a, axis), pb = Vector3.ProjectOnPlane(b, axis);
            if (pa.sqrMagnitude < 1e-8f || pb.sqrMagnitude < 1e-8f) return 0f;   // grabbed right at a pole
            return Vector3.SignedAngle(pa, pb, axis);
        }
    }
}
