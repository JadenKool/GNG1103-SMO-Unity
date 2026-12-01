// WristTablet.cs  -  Meta XR Core SDK (OVRCameraRig / OVRInput)
// Keeps the UI tablet on the left hand at all times, like holding a real tablet.
// Hierarchy: OVRCameraRig > TrackingSpace > LeftHandAnchor > Wrist Tablet (this) > Tablet Canvas
// LeftHandAnchor follows the left hand when hands are tracked and the left controller otherwise,
// so the tablet works with both.
//
// Rigid mount (default, Face User OFF): the tablet sits at Rigid Local Position / Rotation relative to LeftHandAnchor
//   and turns with the hand: raise the hand to read it. Light smoothing removes hand tremor.
//   Tune the two values in the Inspector while wearing the headset (Quest 2 / Pro / 3 controllers differ slightly).
// Face User ON: the tablet floats above the wrist and always turns toward your eyes.

using UnityEngine;

namespace Eosat.Meta
{
    [DisallowMultipleComponent]
    public class WristTablet : MonoBehaviour
    {
        [Tooltip("LeftHandAnchor. Defaults to this object's parent.")]
        [SerializeField] Transform wristAnchor;
        [Tooltip("CenterEyeAnchor. Auto-found if empty.")]
        [SerializeField] Transform head;

        [Header("Face User (billboard above the wrist)")]
        [SerializeField] bool faceUser;
        [Tooltip("Metres above the wrist / controller grip (along your own 'up').")]
        [SerializeField] float liftAboveWrist = 0.12f;
        [Tooltip("Metres pulled toward your eyes, so the hand never covers it.")]
        [SerializeField] float towardEyes = 0.02f;

        [Header("Rigid mount (Face User off)")]
        [Tooltip("Controller-local metres: 22 cm above, 9 cm ahead. iPad 0.385 x 0.287 m (IpadPx 0.00035): with the 36 deg tilt the bottom bezel sits at y ~ +0.10 m, clear of the tracking ring.")]
        [SerializeField] Vector3 rigidLocalPosition = new Vector3(0.03f, 0.22f, 0.09f);
        [Tooltip("Screen tilted 36 deg back toward the eyes when the controller points forward, like a clipboard.")]
        [SerializeField] Vector3 rigidLocalEuler = new Vector3(36f, 0f, 0f);

        public Vector3 RigidLocalPosition => rigidLocalPosition;
        [Tooltip("Exponential smoothing rates (1/s, unscaled time). Higher = stiffer.")]
        [SerializeField] float positionSmooth = 18f, rotationSmooth = 16f;

        [Header("Visibility")]
        [Tooltip("Hidden while the left hand / controller is not tracked (otherwise it would sit at the floor origin).")]
        [SerializeField] GameObject[] content = System.Array.Empty<GameObject>();

        bool shown = true, snapNext = true;

        public bool FaceUser => faceUser;

        void Awake()
        {
            if (!wristAnchor) wristAnchor = transform.parent;
            if (!head)
            {
                var rig = FindAnyObjectByType<OVRCameraRig>();
                if (rig) head = rig.centerEyeAnchor ? rig.centerEyeAnchor : rig.transform.Find("TrackingSpace/CenterEyeAnchor");
            }
        }

        void LateUpdate()
        {
            if (!UnityEngine.XR.XRSettings.isDeviceActive) return;   // desktop preview pins the canvas to the view instead

            bool tracked = OVRInput.GetControllerPositionValid(OVRInput.Controller.LHand)
                        || OVRInput.GetControllerPositionValid(OVRInput.Controller.LTouch);
            if (tracked != shown)
            {
                shown = tracked;
                foreach (var go in content) if (go) go.SetActive(tracked);
                snapNext = true;                                     // re-acquired: no glide in from the old spot
            }
            if (!tracked || !wristAnchor) return;

            Vector3 pos; Quaternion rot;
            if (faceUser && head)
            {
                // "Up" is the player's own up (the rig is tilted while orbiting in VR).
                Vector3 up = wristAnchor.parent ? wristAnchor.parent.up : Vector3.up;
                pos = wristAnchor.position + up * liftAboveWrist;
                Vector3 toEyes = head.position - pos;
                if (toEyes.sqrMagnitude > 1e-6f) pos += toEyes.normalized * towardEyes;
                // A canvas is read from its -Z side: point +Z away from the eyes.
                rot = Quaternion.LookRotation(pos - head.position, up);
            }
            else
            {
                pos = wristAnchor.TransformPoint(rigidLocalPosition);
                rot = wristAnchor.rotation * Quaternion.Euler(rigidLocalEuler);
            }

            // Smooth in TrackingSpace (the hand's parent), not world space: the VR orbit moves the whole rig, and the tablet must
            // ride along with it rigidly; only the hand's own tremor is filtered.
            Transform space = wristAnchor.parent;
            Vector3 lp = space ? space.InverseTransformPoint(pos) : pos;
            Quaternion lr = space ? Quaternion.Inverse(space.rotation) * rot : rot;
            if (snapNext) { smoothPos = lp; smoothRot = lr; snapNext = false; }
            else
            {
                float dt = Time.unscaledDeltaTime;
                smoothPos = Vector3.Lerp(smoothPos, lp, 1f - Mathf.Exp(-positionSmooth * dt));
                smoothRot = Quaternion.Slerp(smoothRot, lr, 1f - Mathf.Exp(-rotationSmooth * dt));
            }
            transform.SetPositionAndRotation(space ? space.TransformPoint(smoothPos) : smoothPos, space ? space.rotation * smoothRot : smoothRot);
        }

        Vector3 smoothPos;
        Quaternion smoothRot = Quaternion.identity;
    }
}
