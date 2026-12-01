// IpadReplaySlideLayout.cs - VR wrist iPad: Replay takes over the main spot in front of the left hand, and the normal
// iPad slides to its right (angled 12 deg inward) so viewpoints, Camera Target, Recenter View and the Replay toggle stay
// one laser click away. Replay off: the iPad slides back. 0.2 s ease, unscaled time.
// Hierarchy: Wrist iPad (VR, left wrist) > Content Root (this) > Canvas (iPad), Replay (VR, main spot)

using UnityEngine;

namespace Eosat.MR
{
    public class IpadReplaySlideLayout : MonoBehaviour
    {
        public ReplayController replay;
        [Tooltip("The normal iPad canvas (slides aside while Replay is on).")]
        public Transform ipad;
        [Tooltip("Metres the iPad slides right while Replay is on (iPad width + 1.5 cm).")]
        public float slideRight = 0.345f;
        public float inwardYaw = -12f, seconds = 0.2f;

        Vector3 homePos;
        Quaternion homeRot;
        float t, target;

        void Awake() { if (ipad) { homePos = ipad.localPosition; homeRot = ipad.localRotation; } }
        void OnEnable() { if (replay) replay.ReplayChanged += OnReplay; target = replay && replay.Replaying ? 1f : 0f; t = target; Apply(); }
        void OnDisable() { if (replay) replay.ReplayChanged -= OnReplay; }
        void OnReplay(bool on) => target = on ? 1f : 0f;

        void Update()
        {
            if (Mathf.Approximately(t, target)) return;
            t = Mathf.MoveTowards(t, target, Time.unscaledDeltaTime / Mathf.Max(0.01f, seconds));
            Apply();
        }

        void Apply()
        {
            if (!ipad) return;
            float e = Mathf.SmoothStep(0f, 1f, t);
            ipad.localPosition = homePos + Vector3.right * (slideRight * e);
            ipad.localRotation = homeRot * Quaternion.Euler(0f, inwardYaw * e, 0f);
        }

    }
}
