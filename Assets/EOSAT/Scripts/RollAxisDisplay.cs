using UnityEngine;

namespace Eosat
{
    /// <summary>
    /// Puts live attitude on the body axes labels (client feedback: roll on the axis, no quaternion text):
    ///   X axis: "X ROLL  +12.4°  (+0.20°/s)"   Y axis: "Y PITCH  -1.0°"   Z axis: "Z YAW / NADIR  +3.1°"
    /// Angles are relative to LVLH (EciMath.LvlhEulerDeg): 0 / 0 / 0 = nominal nadir pointing. Roll rate = body X rate.
    /// Finds the TextMesh labels "X", "Y", "Z" under the spacecraft (or labels it renamed before).
    /// </summary>
    [DefaultExecutionOrder(170)]
    public class RollAxisDisplay : MonoBehaviour
    {
        public SpacecraftController spacecraft;
        [Tooltip("Optional: the labels. Found automatically by their text if empty.")]
        public TextMesh labelX, labelY, labelZ;
        public float refreshHz = 5f;

        float next;
        public Vector3 RollPitchYawDeg { get; private set; }
        public bool HasAttitude { get; private set; }

        void Awake()
        {
            if (!spacecraft) spacecraft = GetComponentInParent<SpacecraftController>();
            if (!spacecraft) spacecraft = GetComponent<SpacecraftController>();
            Find();
        }

        void Find()
        {
            if (labelX && labelY && labelZ) return;
            var root = spacecraft ? spacecraft.transform : transform;
            foreach (var tm in root.GetComponentsInChildren<TextMesh>(true))
            {
                string t = (tm.text ?? "").Trim();
                if (!labelX && (t == "X" || t.StartsWith("X ROLL") || t.StartsWith("X ROULIS"))) labelX = tm;
                else if (!labelY && (t == "Y" || t.StartsWith("Y PITCH") || t.StartsWith("Y TANGAGE"))) labelY = tm;
                else if (!labelZ && (t == "Z" || t.StartsWith("Z YAW") || t.StartsWith("Z LACET"))) labelZ = tm;
            }
            foreach (var tm in new[] { labelX, labelY, labelZ }) if (tm) tm.richText = true;
        }

        void LateUpdate()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 1f / Mathf.Max(0.5f, refreshHz);
            var s = spacecraft ? spacecraft.Latest : null;
            HasAttitude = s != null && s.hasVelEci;
            if (HasAttitude) RollPitchYawDeg = EciMath.LvlhEulerDeg(s.posEciKm, s.velEciKmS, s.qx, s.qy, s.qz, s.qw);

            string Ang(float d) => HasAttitude ? $"{d:+0.0;-0.0}°" : "--";
            string rollRate = s != null && s.hasRateBody ? $"  ({s.rateBodyDegS.x:+0.00;-0.00}°/s)" : "";
            if (labelX) Set(labelX, LocalizationManager.Tr("X ROLL") + "\n" + Ang(RollPitchYawDeg.x) + rollRate);
            if (labelY) Set(labelY, LocalizationManager.Tr("Y PITCH") + "\n" + Ang(RollPitchYawDeg.y));
            if (labelZ) Set(labelZ, LocalizationManager.Tr("Z YAW / NADIR") + "\n" + Ang(RollPitchYawDeg.z));
        }

        static void Set(TextMesh tm, string text) { if (tm.text != text) tm.text = text; }
    }
}
