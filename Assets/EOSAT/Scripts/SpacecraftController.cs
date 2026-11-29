using UnityEngine;

namespace Eosat
{
    /// <summary>
    /// Turns 1 Hz telemetry into smooth 60+ fps motion.
    /// - Each new sample starts a segment from where the model IS to where the data says it should be,
    ///   so the model never teleports (no visible jumps, even after a long dropout).
    /// - If data is late, it keeps moving using the last observed rates (simple extrapolation, not orbit propagation).
    /// - After stallTimeoutSec without data the feed is flagged as stalled (HUD dims and warns).
    /// - Visual spin is rate-limited and flagged when it exceeds a comfort threshold.
    /// </summary>
    public class SpacecraftController : MonoBehaviour
    {
        public TelemetryHub hub;
        public DeployablesAnimator deployables;
        [Tooltip("Everything visible on the spacecraft; hidden until the first packet arrives.")]
        public GameObject visualRoot;
        public TrailRenderer trail;

        [Tooltip("Scene scale: 1 Unity unit = 1000 km.")]
        public float unitsPerKm = 0.001f;

        [Header("Data loss handling")]
        public float stallTimeoutSec = 3f;
        [Tooltip("Max time to keep propagating the orbit after the last packet (continues from the last known trajectory).")]
        public float maxPredictionSec = 5400f;   // keep propagating the orbit through a whole ~94 min gap between passes
        [Tooltip("Attitude is extrapolated from the last spin rate for at most this long, then held.")]
        public float maxAttitudePredictionSec = 60f;
        [Tooltip("If the new sample is this far (units) from where the model is, blend over catchUpDurationSec instead of 1 s.")]
        public float catchUpDistanceUnits = 0.3f;
        public float catchUpDurationSec = 3f;

        [Header("Motion sickness")]
        public float spinWarningDegPerSec = 30f;
        public bool limitVisualSpin = true;
        public float maxVisualSpinDegPerSec = 45f;

        public bool HasData { get; private set; }
        public bool Stalled => HasData && SecondsSinceData > stallTimeoutSec;
        public bool Predicting { get; private set; }
        public float SecondsSinceData => HasData ? Time.time - lastSampleReal : 0f;
        public double DisplayUnix { get; private set; }
        // Uses the simulator's own Earth radius when it sends one (client uses 6371 km), so altitude matches its alt_km.
        public float AltitudeKm => dispPos.magnitude / unitsPerKm
            - (latest != null && latest.earthRadiusKm > 0f ? latest.earthRadiusKm : (float)EciMath.EarthRadiusKm);
        /// <summary>Most recent accepted sample (mode, phase, ground station...). Null before first packet.</summary>
        public TelemetrySample Latest => latest;
        public float VisualSpinDegPerSec { get; private set; }
        public float PhysicalSpinDegPerSec { get; private set; }
        public bool SpinWarning => VisualSpinDegPerSec > spinWarningDegPerSec;
        public bool InEclipse { get; private set; }
        /// <summary>Orbit pole (Unity axes) and angular rate from the last two samples: used by OrbitPredictor.</summary>
        public Vector3 OrbitAxis => posAxis;
        public float OrbitRateDegPerSec => timeRate > 1e-3f ? posRateDeg / timeRate : posRateDeg;   // per SIM second
        /// <summary>Simulator seconds per real second (Training x1, x10...).</summary>
        public float TimeRate => timeRate;

        TelemetrySample latest;
        Vector3 startPos, endPos, dispPos;
        Quaternion startRot, endRot, dispRot = Quaternion.identity;
        Quaternion physRot = Quaternion.identity;       // true interpolated / predicted attitude (dispRot only chases it)
        double startT, endT;
        float segStart, segDur = 1f, lastSampleReal, avgInterval = 1f;
        Vector3 posAxis = Vector3.up, rotAxis = Vector3.up;
        float posRateDeg, rotRateDeg, timeRate = 1f;
        bool rejoin;

        void Awake()
        {
            if (visualRoot) visualRoot.SetActive(false);
            if (trail) trail.emitting = false;
        }

        // Re-enabled after being switched off (MR <-> VR): the stored pose is stale. Hold it and SNAP to the next
        // sample instead of gliding/extrapolating from the old one (that smeared trails and the flight map).
        bool resnap;
        void OnEnable() { if (hub) { hub.SampleReceived += OnSample; hub.Resynced += Resnap; } if (HasData) resnap = true; }
        void OnDisable() { if (hub) { hub.SampleReceived -= OnSample; hub.Resynced -= Resnap; } }
        /// <summary>Snap to the next sample (replay scrub, back to live) instead of gliding to it.</summary>
        public void Resnap() { if (HasData) resnap = true; }

        void OnSample(TelemetrySample s)
        {
            float now = Time.time;
            Vector3 p = EciMath.EciToUnity(s.posEciKm) * unitsPerKm;
            Quaternion q = EciMath.EciQuatToUnity(s.qw, s.qx, s.qy, s.qz);
            double t = s.hasTime ? s.unixTime : EciMath.UnixNow();
            latest = s;

            if (!HasData || resnap)
            {
                resnap = false;
                HasData = true;
                startPos = endPos = dispPos = p;
                startRot = endRot = dispRot = physRot = q;
                startT = endT = t;
                DisplayUnix = t;
                segStart = now; segDur = 1f; lastSampleReal = now;
                if (visualRoot) visualRoot.SetActive(true);
                Apply();
                if (trail) { trail.Clear(); trail.emitting = true; }
                return;
            }

            bool afterGap = now - lastSampleReal > stallTimeoutSec;     // data came back after a loss
            float interval = now - lastSampleReal;                      // wall clock; ~0 when a replay bursts several packets in one frame
            // Same attitude, opposite quaternion sign: stay in one hemisphere or Slerp would take the long way round.
            if (Quaternion.Dot(endRot, q) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            ComputeRates(endPos, p, endRot, q, endT, t, interval, s);
            if (interval >= 0.05f && interval < 3f) avgInterval = Mathf.Lerp(avgInterval, interval, 0.3f);

            // Glide from the TRUE pose (never from the comfort-limited dispRot: feeding a lagging pose back in reversed the spin).
            if (Quaternion.Dot(physRot, q) < 0f) physRot = new Quaternion(-physRot.x, -physRot.y, -physRot.z, -physRot.w);
            startPos = dispPos; startRot = physRot; startT = DisplayUnix;
            endPos = p; endRot = q; endT = t;
            segStart = now;
            segDur = Mathf.Clamp(avgInterval, 0.2f, 2f);
            float expectedStep = posRateDeg * Mathf.Deg2Rad * p.magnitude * segDur;
            // Re-join (design D/E): glide from the predicted pose to the real one over catchUpDurationSec, smoothstep + Slerp.
            rejoin = afterGap || Vector3.Distance(startPos, endPos) > catchUpDistanceUnits + expectedStep * 1.5f;
            if (rejoin) segDur = Mathf.Max(segDur, catchUpDurationSec);
            lastSampleReal = now;
        }

        void ComputeRates(Vector3 a, Vector3 b, Quaternion qa, Quaternion qb, double ta, double tb, float interval, TelemetrySample s)
        {
            double dtSim = tb - ta;
            // Simulator seconds per real second. Burst frames (interval ~0) and long gaps say nothing about the speed: keep the old value.
            if (dtSim > 1e-3 && interval >= 0.1f && interval < 10f) timeRate = Mathf.Lerp(timeRate, (float)(dtSim / interval), 0.5f);

            // ---- Orbit: straight from the velocity vector when the feed sends it ----
            if (s.hasVelEci)
            {
                Vector3 posU = EciMath.EciToUnity(s.posEciKm), velU = EciMath.EciToUnity(s.velEciKmS);
                Vector3 axis = Vector3.Cross(posU, velU);
                if (axis.sqrMagnitude > 1e-6f)
                {
                    posAxis = axis.normalized;
                    float rateSim = velU.magnitude / Mathf.Max(1f, posU.magnitude) * Mathf.Rad2Deg;   // deg per sim second
                    posRateDeg = rateSim * timeRate;
                }
            }
            else if (dtSim > 1e-3)
            {
                Quaternion.FromToRotation(a, b).ToAngleAxis(out float ang, out Vector3 ax);
                Normalize(ref ang, ref ax);
                posAxis = ax; posRateDeg = (float)(ang / dtSim) * timeRate;
            }

            // ---- Spin: body rates from the feed, else the change between the two quaternions over SIM time ----
            if (s.hasRateBody)
            {
                Vector3 w = s.rateBodyDegS;
                PhysicalSpinDegPerSec = w.magnitude;
                if (PhysicalSpinDegPerSec > 1e-5f) rotAxis = qb * EciMath.BodyRateAxisToUnityLocal(w).normalized;   // parent-space axis
            }
            else if (dtSim > 1e-3)
            {
                (qb * Quaternion.Inverse(qa)).ToAngleAxis(out float rang, out Vector3 rax);
                Normalize(ref rang, ref rax);
                rotAxis = rax;
                PhysicalSpinDegPerSec = (float)(rang / dtSim);
            }
            rotRateDeg = PhysicalSpinDegPerSec * timeRate;
            VisualSpinDegPerSec = rotRateDeg;
        }

        static void Normalize(ref float angle, ref Vector3 axis)
        {
            if (float.IsNaN(axis.x) || float.IsInfinity(axis.x) || axis.sqrMagnitude < 1e-6f) { angle = 0f; axis = Vector3.up; return; }
            if (angle > 180f) { angle = 360f - angle; axis = -axis; }
        }

        void Update()
        {
            if (!HasData || resnap) return;
            float now = Time.time;
            float a = (now - segStart) / segDur;
            Vector3 p; Quaternion r; double t;

            if (a <= 1f)
            {
                float e = rejoin ? Mathf.SmoothStep(0f, 1f, a) : a;
                p = Vector3.Slerp(startPos, endPos, e);
                r = Quaternion.Slerp(startRot, endRot, e);
                t = startT + (endT - startT) * a;
                Predicting = false;
            }
            else
            {
                float extra = Mathf.Min(now - segStart - segDur, maxPredictionSec);
                p = Quaternion.AngleAxis(posRateDeg * extra, posAxis) * endPos;
                r = Quaternion.AngleAxis(rotRateDeg * Mathf.Min(extra, maxAttitudePredictionSec), rotAxis) * endRot;
                t = endT + timeRate * extra;
                Predicting = SecondsSinceData > segDur * 1.5f;
            }

            dispPos = p;
            physRot = r;
            // Comfort limit only for a real fast tumble (> spinWarningDegPerSec of SIM time); a sped-up replay follows exactly.
            // If the limited view falls far behind, catch up at once instead of letting the shortest arc flip direction.
            bool limit = limitVisualSpin && PhysicalSpinDegPerSec > spinWarningDegPerSec;
            if (!limit || Quaternion.Angle(dispRot, r) > 120f) dispRot = r;
            else dispRot = Quaternion.RotateTowards(dispRot, r, maxVisualSpinDegPerSec * Time.deltaTime);
            DisplayUnix = t;
            Apply();
        }

        void Apply()
        {
            transform.localPosition = dispPos;
            transform.localRotation = dispRot;

            if (latest != null)
            {
                if (latest.hasEclipse) InEclipse = latest.eclipse;
                else
                {
                    Vector3 sunU = EciMath.EciToUnity(EciMath.SunDirectionEci(EciMath.JulianDate(DisplayUnix)));
                    InEclipse = EciMath.InEarthShadow(dispPos / unitsPerKm, sunU);
                }
                if (deployables)
                {
                    if (latest.hasWings)
                    {
                        deployables.SetWingFractions(latest.wingPyFraction, latest.wingMyFraction);
                        deployables.SetTargets(PanelState.Unknown, latest.antenna);
                    }
                    else deployables.SetTargets(latest.panels, latest.antenna);
                }
            }
        }
    }
}
