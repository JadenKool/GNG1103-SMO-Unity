// ComfortPlacement.cs - puts a panel at a comfortable reading distance instead of pinning it to the head.
//   - On enable it appears straight ahead (yaw only, level), distance / height / side offset as set, facing the eyes.
//   - follow = true : lazy follow. It stays put until it drifts more than followAngle from where you look, then glides back.
//   - follow = false: placed once; after that it stays where it is (grab its bar to move it).
//   - anchorAbove   : if that object is visible (e.g. the MR globe), float above it instead, facing you.
//   - onlyWhileActive: hide the canvas while that object is inactive (e.g. VR guide in MR mode).
// Parent it under the rig's TrackingSpace so it moves with the user in the VR orbit view.

using UnityEngine;

namespace Eosat.Meta
{
    // Runs after OrbitalViewerLocomotion (200) moves the rig and before Billboard (300): no 1-frame lag or jitter.
    // Works in the parent's (TrackingSpace's) local space, so "up" is always the USER's up - even when the VR orbit rig
    // is tilted, upside down over a pole, or following the satellite. World Vector3.up turned the banner sideways there.
    [DefaultExecutionOrder(250)]
    public class ComfortPlacement : MonoBehaviour
    {
        public Transform head;
        [Range(0.4f, 1.5f)] public float distance = 0.8f;
        [Tooltip("Metres above (+) / below (-) eye level.")]
        public float up;
        [Tooltip("Metres to the right (+) / left (-).")]
        public float right;
        public bool follow;
        [Range(5f, 60f)] public float followAngle = 22f;
        [Range(0.5f, 10f)] public float followSpeed = 3f;
        public Transform anchorAbove;
        public float aboveHeight = 0.6f;
        public GameObject onlyWhileActive;

        Canvas[] canvases;
        bool gliding;

        Transform Frame => transform.parent;

        void OnEnable()
        {
            canvases = GetComponentsInChildren<Canvas>(true);
            if (!head && Camera.main) head = Camera.main.transform;
            Snap();
        }

        public void Snap()
        {
            if (!head) return;
            Target(out var p, out var r);
            transform.localPosition = p; transform.localRotation = r;
        }

        Vector3 PointToLocal(Vector3 w) => Frame ? Frame.InverseTransformPoint(w) : w;
        Vector3 DirToLocal(Vector3 w) => Frame ? Frame.InverseTransformDirection(w) : w;

        /// <summary>Target pose in the parent's local space (local +y = the user's up).</summary>
        void Target(out Vector3 pos, out Quaternion rot)
        {
            Vector3 hp = PointToLocal(head.position);
            if (anchorAbove && anchorAbove.gameObject.activeInHierarchy)
            {
                pos = PointToLocal(anchorAbove.position) + Vector3.up * (aboveHeight / Mathf.Max(1e-4f, Frame ? Frame.lossyScale.y : 1f));
            }
            else
            {
                Vector3 fwd = Vector3.ProjectOnPlane(DirToLocal(head.forward), Vector3.up);
                if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(DirToLocal(head.up), Vector3.up);   // looking straight up / down
                if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
                fwd.Normalize();
                pos = hp + fwd * distance + Vector3.up * up + Vector3.Cross(Vector3.up, fwd) * right;
            }
            Vector3 look = pos - hp;
            rot = look.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(look, Vector3.up) : Quaternion.identity;
        }

        void LateUpdate()
        {
            if (onlyWhileActive && canvases != null)
                foreach (var c in canvases) if (c) c.enabled = onlyWhileActive.activeInHierarchy;
            if (!follow || !head) return;

            Target(out var p, out var r);
            Vector3 hp = PointToLocal(head.position);
            float off = Vector3.Angle(transform.localPosition - hp, p - hp);
            if (off > followAngle) gliding = true;
            if (!gliding) return;
            float k = 1f - Mathf.Exp(-followSpeed * Time.unscaledDeltaTime);
            transform.localPosition = Vector3.Lerp(transform.localPosition, p, k);
            transform.localRotation = Quaternion.Slerp(transform.localRotation, r, k);
            if (off < 1.5f) gliding = false;
        }
    }
}
