// OrbitalViewerLocomotion.cs  -  Meta XR Core SDK (OVRInput / OVRCameraRig)
// VR mode: the player sits on a sphere around a pivot and orbits it with the thumbsticks.
// Put this on the PARENT of OVRCameraRig.
//
//   Left stick       : orbit the spacecraft freely, a full 360 degrees (radius clamped)
//   Right stick Y    : zoom (change the orbit radius; push up = closer)
//   A / X            : recentre (pivot straight ahead at eye level from where you now stand and face)
//   Both sticks and A / X are ignored while a controller ray hovers a UI panel (UiHoverNav drives the UI then).
//   Desktop testing  : arrow keys orbit, PageUp / PageDown zoom, T = switch target, V = next viewpoint
//
// Viewpoints (SetViewMode, wrist iPad buttons):
//   Free              - stick orbit (above)
//   Earth-up, Earth   - Earth's north up, looking down past the spacecraft at the Earth
//   Earth-up, Sun     - Earth's north up, looking past the spacecraft toward the Sun
//   Body nadir        - spacecraft-fixed, looking along the body nadir axis (+Z body)
//   Body solar panel  - spacecraft-fixed, looking at the solar panel face
// The two spacecraft-fixed views turn with the spacecraft, so they are locked out (back to Free) while it
// spins faster than tumbleLockDegPerSec.
//
// Camera target (ToggleTarget / SetFollowSatellite, wired to the VR console button):
//   Follow Earth      - the pivot is the Earth's centre.
//   Follow Satellite  - the pivot is the satellite's POSITION only. The satellite's rotation is never read:
//                       the view direction changes only when you move the stick, so the satellite spins
//                       and tumbles in front of you while you stay steady (comfort requirement).
//
// The orbit direction is stored as a quaternion and turned about its own axes, so there is no pole,
// no clamp and no gimbal lock: stick right always moves you right, stick up always moves you up.

using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Eosat.Meta
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(200)]            // after SpacecraftController / EarthController have moved things this frame
    public class OrbitalViewerLocomotion : MonoBehaviour
    {
        public enum Target { Earth, Satellite }
        public enum ViewMode { Free, EarthUpLookEarth, EarthUpLookSun, BodyNadir, BodySolar }

        [Header("Viewpoints")]
        [SerializeField] Target startTarget = Target.Satellite;
        [Tooltip("Spin rate source for the tumble lock. Auto-found on the satellite if empty.")]
        [SerializeField] SpacecraftController spacecraft;
        [Tooltip("Sun direction source. Auto-found under earthCenter if empty.")]
        [SerializeField] EarthController earth;
        [Tooltip("Spacecraft-fixed views are disabled above this spin rate (deg/s).")]
        [SerializeField] float tumbleLockDegPerSec = 10f;
        [Tooltip("Solar panel face normal in the spacecraft's local axes (Unity: x = body X, y = body Z / nadir, z = body Y). Default: zenith face.")]
        [SerializeField] Vector3 solarPanelNormalLocal = Vector3.down;
        [Tooltip("Side of the bus the deployed solar panel sticks out from (Unity local): +x = the big +X face.")]
        [SerializeField] Vector3 solarPanelSideLocal = Vector3.right;
        [Tooltip("Desktop key that cycles the viewpoints. Not V: V switches MR / VR (EnvironmentSwitcher).")]
        [SerializeField] Key desktopViewKey = Key.N;

        [Header("References")]
        [Tooltip("Centre of the Earth.")]
        [SerializeField] Transform earthCenter;
        [Tooltip("The satellite to follow in 'Follow Satellite' mode. Only its position is used.")]
        [SerializeField] Transform satellite;
        [Tooltip("CenterEyeAnchor of the OVRCameraRig that is a child of this object. Auto-found if empty.")]
        [SerializeField] Transform head;

        [Header("Orbit")]
        [Tooltip("Degrees per second at full stick (scaled down automatically when close).")]
        [SerializeField] float orbitSpeed = 45f;
        [SerializeField] float startYaw = 0f;
        [SerializeField] float startPitch = 15f;
        [SerializeField] bool invertYaw;
        [SerializeField] bool invertPitch;

        [Header("Zoom - Follow Earth (distance from the Earth's centre, scene units)")]
        [Tooltip("Earth radius in scene units (6.378 when 1 unit = 1000 km).")]
        [SerializeField] float earthRadius = 6.378f;
        [SerializeField] float earthStartRadius = 16f;
        [SerializeField] float earthMinRadius = 7.3f;
        [SerializeField] float earthMaxRadius = 60f;

        [Header("Zoom - Follow Satellite (distance from the satellite)")]
        [SerializeField] float satelliteStartRadius = 2.4f;
        [SerializeField] float satelliteMinRadius = 0.25f;
        [Tooltip("Zoom-out limit around the satellite. Looking up from below, the stay-above-ground clamp slides the eyes in.")]
        [SerializeField] float satelliteMaxRadius = 8f;
        [Tooltip("Entering a fixed viewpoint widens the distance to at least this, so the whole spacecraft is framed.")]
        [SerializeField] float fixedViewDefaultRadius = 2.8f;
        [Tooltip("Never let the eyes get closer than this to the Earth's surface (scene units). The satellite flies only 0.5 units up, so when the Earth is between you and it the view slides in along your line of sight instead of going underground.")]
        [SerializeField] float surfaceClearance = 0.08f;

        [Tooltip("How fast the distance doubles / halves per second at full stick.")]
        [SerializeField] float zoomSpeed = 1.2f;

        [Header("Feel")]
        [SerializeField, Range(0f, 0.5f)] float deadZone = 0.2f;
        [Tooltip("Seconds of smoothing on orbit and zoom (0 = instant).")]
        [SerializeField, Range(0f, 0.5f)] float smoothing = 0.12f;

        [Header("Input")]
        [SerializeField] OVRInput.Button recenterButton = OVRInput.Button.One;      // A
        [SerializeField] OVRInput.Button alternateButton = OVRInput.Button.Three;   // X
        [SerializeField] Key desktopTargetKey = Key.T;

        public Target CurrentTarget { get; private set; } = Target.Earth;
        public bool FollowingSatellite => CurrentTarget == Target.Satellite;
        public float Radius { get; private set; }
        /// <summary>Direction the orbit looks along (from you toward the pivot), world space.</summary>
        public Quaternion Orbit { get; private set; } = Quaternion.identity;
        public Transform Head => head;
        public event Action<Target> TargetChanged;
        public ViewMode Mode { get; private set; } = ViewMode.Free;
        public event Action<ViewMode> ViewModeChanged;
        /// <summary>Spacecraft spinning too fast for the spacecraft-fixed views.</summary>
        public bool BodyViewsLocked => spacecraft && spacecraft.VisualSpinDegPerSec > tumbleLockDegPerSec;
        static bool IsBodyMode(ViewMode m) => m == ViewMode.BodyNadir || m == ViewMode.BodySolar;

        /// <summary>UI buttons (int for UnityEvent wiring): 0 Free, 1 Earth-up look Earth, 2 Earth-up look Sun, 3 body nadir, 4 body solar.</summary>
        public void SetViewMode(int mode) => SetViewMode((ViewMode)Mathf.Clamp(mode, 0, 4));

        public void SetViewMode(ViewMode mode)
        {
            if (IsBodyMode(mode) && BodyViewsLocked)
            {
                Debug.Log($"[OrbitalViewerLocomotion] Tumble lock: spin {spacecraft.VisualSpinDegPerSec:0} deg/s > {tumbleLockDegPerSec:0} - spacecraft-fixed view refused.");
                return;
            }
            if (mode != ViewMode.Free && !satellite) return;
            if (mode != ViewMode.Free) SetTarget(Target.Satellite);
            if (mode == ViewMode.Free && Mode != ViewMode.Free) targetOrbit = Orbit;   // continue from where the fixed view was
            if (mode != ViewMode.Free) targetRadius = Mathf.Clamp(Mathf.Max(targetRadius, fixedViewDefaultRadius), MinRadius, MaxRadius);
            Mode = mode;
            ViewModeChanged?.Invoke(mode);
        }

        /// <summary>Spacecraft-local view direction of the NADIR / PANEL viewpoints (unit vector).</summary>
        public static Vector3 BodyViewForward(ViewMode m) => m == ViewMode.BodyNadir
            ? (Vector3.up * 0.95f + Vector3.forward * 0.31f).normalized
            : (Vector3.up * 0.75f - Vector3.forward * 0.66f).normalized;

        // Rotation that looks from the eye toward the satellite for the fixed viewpoints.
        Quaternion FixedOrbit()
        {
            Vector3 north = earthCenter ? earthCenter.up : Vector3.up;
            Vector3 fwd, up;
            switch (Mode)
            {
                case ViewMode.EarthUpLookEarth:
                    fwd = earthCenter ? earthCenter.position - satellite.position : Vector3.down; up = north; break;
                case ViewMode.EarthUpLookSun:
                    Vector3 sun = earth ? earth.SunDirUnity : Vector3.right;
                    fwd = earthCenter ? earthCenter.TransformDirection(sun) : sun; up = north; break;
                case ViewMode.BodyNadir:
                    // From the zenith side, looking down the payload boresight (+Z body = local +y) at the Earth,
                    // tipped ~15 deg cross-track so bus, payload arrow and Earth all show. Up = flight direction (+X).
                    fwd = satellite.rotation * (Vector3.up + Vector3.forward * 0.27f).normalized;
                    up = satellite.rotation * Vector3.right; break;
                default:
                    // Solar panel: oblique, from above the cells (cells face -solarPanelNormalLocal) and from the side
                    // opposite the panel, so the panel and its deck edge are framed face-on - clearly not the nadir view.
                    fwd = satellite.rotation * (-solarPanelNormalLocal + solarPanelSideLocal * 0.7f - Vector3.forward * 0.2f).normalized;
                    up = satellite.rotation * Vector3.forward; break;
            }
            if (Vector3.Cross(fwd.normalized, up.normalized).sqrMagnitude < 1e-3f) up = satellite.rotation * Vector3.right;
            return Quaternion.LookRotation(fwd, up);
        }

        Quaternion targetOrbit = Quaternion.identity;
        float targetRadius;
        float earthRadiusSaved, satelliteRadiusSaved;
        Vector3 anchorLocal;        // head position in this object's space when the view was (re)centred
        float anchorYaw;            // head yaw in this object's space at that moment
        bool needsCapture = true;
        Vector3 roomPos; Quaternion roomRot;

        bool HeadReady => head && (!UnityEngine.XR.XRSettings.isDeviceActive || head.localPosition.sqrMagnitude > 1e-4f);
        Transform Pivot => FollowingSatellite && satellite ? satellite : earthCenter;
        float SurfaceRadius => FollowingSatellite ? 0f : earthRadius;
        float MinRadius => FollowingSatellite ? satelliteMinRadius : earthMinRadius;
        float MaxRadius => FollowingSatellite ? satelliteMaxRadius : earthMaxRadius;

        void Awake()
        {
            if (!head)
            {
                var rig = GetComponentInChildren<OVRCameraRig>(true);
                if (rig) head = rig.centerEyeAnchor ? rig.centerEyeAnchor : rig.transform.Find("TrackingSpace/CenterEyeAnchor");
            }
            if (!head) Debug.LogWarning("[OrbitalViewerLocomotion] Make OVRCameraRig a child of this object.", this);
            roomPos = transform.position;
            roomRot = transform.rotation;
            earthRadiusSaved = earthStartRadius;
            satelliteRadiusSaved = satelliteStartRadius;
            if (!spacecraft && satellite) spacecraft = satellite.GetComponent<SpacecraftController>();
            if (!earth && earthCenter) earth = earthCenter.GetComponentInChildren<EarthController>();
            if (startTarget == Target.Satellite && satellite) CurrentTarget = Target.Satellite;
            ResetView();
        }

        TelemetryHub hub;
        Vector3 lastPivotPos;
        bool hasLastPivot, needsComfortSnap;

        void OnEnable()
        {
            needsCapture = true;
            if (!hub) hub = spacecraft && spacecraft.hub ? spacecraft.hub : FindAnyObjectByType<TelemetryHub>();
            if (hub) hub.SessionReset += OnSessionReset;
        }
        void OnDisable() { if (hub) hub.SessionReset -= OnSessionReset; }

        // New source / address: blink, then re-frame on the new satellite position (never carried across space with it).
        void OnSessionReset()
        {
            needsComfortSnap = true;
            var sw = EnvironmentSwitcher.Instance;
            if (FollowingSatellite && sw && isActiveAndEnabled) sw.RunBehindFade(() => { });
        }

        /// <summary>Space side of the satellite, a little off to one side, Earth below (same framing as Follow Satellite).</summary>
        void FrameSatellite()
        {
            Vector3 up = (satellite.position - earthCenter.position).normalized;
            Vector3 side = Vector3.Cross(up, Vector3.up);
            if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(up, Vector3.right);
            Vector3 back = (up + side.normalized * 0.7f).normalized;
            targetOrbit = Orbit = Quaternion.LookRotation(-back, up);
        }

        /// <summary>Back to the starting view of the current target.</summary>
        public void ResetView()
        {
            targetOrbit = Orbit = Quaternion.Euler(startPitch, startYaw, 0f);
            targetRadius = Radius = Mathf.Clamp(FollowingSatellite ? satelliteStartRadius : earthStartRadius, MinRadius, MaxRadius);
            needsCapture = true;
        }

        /// <summary>Re-align so the pivot is straight ahead at eye level from where you stand and face now.</summary>
        public void Recenter() { needsCapture = true; }

        /// <summary>MR: put the rig back in plain room space (call before disabling this component).</summary>
        public void ResetToRoom() { transform.SetPositionAndRotation(roomPos, roomRot); needsCapture = true; }

        /// <summary>UI button: Follow Earth <-> Follow Satellite.</summary>
        public void ToggleTarget() => SetTarget(FollowingSatellite ? Target.Earth : Target.Satellite);

        /// <summary>UI toggle (on = follow the satellite).</summary>
        public void SetFollowSatellite(bool follow) => SetTarget(follow ? Target.Satellite : Target.Earth);

        public void SetTarget(Target target)
        {
            if (target == CurrentTarget) return;
            if (target == Target.Satellite && !satellite) { Debug.LogWarning("[OrbitalViewerLocomotion] No satellite assigned."); return; }
            // The jump between pivots happens behind the switcher's short fade, never as a visible lurch.
            var sw = EnvironmentSwitcher.Instance;
            if (sw && isActiveAndEnabled) sw.RunBehindFade(() => ApplyTarget(target));
            else ApplyTarget(target);
        }

        void ApplyTarget(Target target)
        {
            if (FollowingSatellite) satelliteRadiusSaved = targetRadius; else earthRadiusSaved = targetRadius;
            CurrentTarget = target;
            if (target == Target.Earth && Mode != ViewMode.Free) { Mode = ViewMode.Free; ViewModeChanged?.Invoke(Mode); }
            // This runs behind the fade, so the view can be re-aimed without a visible lurch.
            if (FollowingSatellite && earthCenter) FrameSatellite();
            else targetOrbit = Orbit = Quaternion.Euler(startPitch, startYaw, 0f);
            targetRadius = Radius = Mathf.Clamp(FollowingSatellite ? satelliteRadiusSaved : earthRadiusSaved, MinRadius, MaxRadius);
            Debug.Log("[OrbitalViewerLocomotion] Camera target: " + (FollowingSatellite ? "Follow Satellite (position only)" : "Follow Earth"));
            TargetChanged?.Invoke(target);
        }

        void CaptureAnchor()
        {
            anchorLocal = transform.InverseTransformPoint(head.position);
            Vector3 f = transform.InverseTransformDirection(head.forward);
            f.y = 0f;
            anchorYaw = f.sqrMagnitude > 1e-4f ? Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg : 0f;
            needsCapture = false;
        }

        void LateUpdate()
        {
            if (!head || !Pivot) return;
            if (needsCapture) { if (!HeadReady) return; CaptureAnchor(); }

            float dt = Time.deltaTime;
            // Left (primary) stick orbits, right (secondary) stick Y zooms; both paused while a ray is on a UI panel.
            bool onUi = UiHoverNav.Hovering;
            Vector2 orbit = onUi ? Vector2.zero : DeadZone(OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.Touch));
            float zoom = onUi ? 0f : DeadZone(new Vector2(0f, OVRInput.Get(OVRInput.Axis2D.SecondaryThumbstick, OVRInput.Controller.Touch).y)).y;

            var kb = Keyboard.current;
            if (kb != null && !UiHoverNav.IsTextInputFocused())
            {
                if (kb.rightArrowKey.isPressed) orbit.x += 1f;
                if (kb.leftArrowKey.isPressed) orbit.x -= 1f;
                if (kb.upArrowKey.isPressed) orbit.y += 1f;
                if (kb.downArrowKey.isPressed) orbit.y -= 1f;
                if (kb.pageUpKey.isPressed) zoom += 1f;
                if (kb.pageDownKey.isPressed) zoom -= 1f;
                if (kb[desktopTargetKey].wasPressedThisFrame) ToggleTarget();
                if (kb[desktopViewKey].wasPressedThisFrame) SetViewMode(((int)Mode + 1) % 5);
            }
            if (!onUi && (OVRInput.GetDown(recenterButton, OVRInput.Controller.Touch) || OVRInput.GetDown(alternateButton, OVRInput.Controller.Touch)))
                CaptureAnchor();

            // Fixed viewpoints: the stick no longer orbits (zoom still works). Tumble lock drops back to Free.
            if (Mode != ViewMode.Free)
            {
                if (IsBodyMode(Mode) && BodyViewsLocked) SetViewMode(ViewMode.Free);
                else { targetOrbit = FixedOrbit(); orbit = Vector2.zero; }
            }

            // Slower angular speed when close, so the surface doesn't whip past.
            float height = Mathf.Max(0.05f, targetRadius - SurfaceRadius);
            float startHeight = Mathf.Max(0.01f, (FollowingSatellite ? satelliteStartRadius : earthStartRadius) - SurfaceRadius);
            float closeness = FollowingSatellite ? 1f : Mathf.Clamp(height / startHeight, 0.15f, 1f);
            float dYaw = -orbit.x * orbitSpeed * closeness * dt * (invertYaw ? -1f : 1f);     // stick right = you move right
            float dPitch = orbit.y * orbitSpeed * closeness * dt * (invertPitch ? -1f : 1f);  // stick up = you move up
            // Free rotation: turn about the orbit's OWN axes. No Mathf.Clamp, no pole, full 360 in every direction.
            if (dYaw != 0f || dPitch != 0f)
                targetOrbit = (targetOrbit * Quaternion.AngleAxis(dYaw, Vector3.up) * Quaternion.AngleAxis(dPitch, Vector3.right)).normalized;

            // Zoom acts on the height above the surface (or the distance to the satellite), so it feels even near and far.
            if (Mathf.Abs(zoom) > 0f)
                targetRadius = Mathf.Clamp(SurfaceRadius + height * Mathf.Pow(2f, -zoom * zoomSpeed * dt), MinRadius, MaxRadius);

            // The satellite teleported (new feed's first frame, replay jump > 500 km): cut to a fresh, safe framing
            // instead of keeping an old angle that may now look through the Earth.
            if (FollowingSatellite && earthCenter && satellite && (!spacecraft || spacecraft.HasData))
            {
                bool jumped = hasLastPivot && Vector3.Distance(Pivot.position, lastPivotPos) > 0.5f;
                if (needsComfortSnap || jumped) { needsComfortSnap = false; FrameSatellite(); }
                lastPivotPos = Pivot.position; hasLastPivot = true;
            }
            else hasLastPivot = false;

            float k = smoothing <= 0f ? 1f : 1f - Mathf.Exp(-dt / smoothing);
            Orbit = Quaternion.Slerp(Orbit, targetOrbit, k);
            Radius = Mathf.Lerp(Radius, targetRadius, k);
            Apply();
        }

        // Rig pose so that the anchored head position sits on the orbit sphere, looking at the pivot.
        // Only Pivot.position is read: the pivot's rotation (the satellite's spin) never reaches the camera.
        void Apply()
        {
            Quaternion rigRot = Orbit * Quaternion.Euler(0f, -anchorYaw, 0f);
            float dist = Radius;
            if (FollowingSatellite && earthCenter)
            {
                // The line from the satellite back to the eyes must not enter the Earth. If it would, stop just short:
                // a pure slide along the line of sight, so the satellite stays centred and nothing rotates.
                Vector3 back = -(Orbit * Vector3.forward);
                Vector3 m = Pivot.position - earthCenter.position;
                float minR = earthRadius + surfaceClearance;
                float b = Vector3.Dot(m, back);
                float c = m.sqrMagnitude - minR * minR;
                float disc = b * b - c;
                if (c > 0f && b < 0f && disc > 0f) dist = Mathf.Min(dist, Mathf.Max(0.1f, -b - Mathf.Sqrt(disc)));
            }
            Vector3 eye = Pivot.position - Orbit * Vector3.forward * dist;
            transform.SetPositionAndRotation(eye - rigRot * anchorLocal, rigRot);
        }

        Vector2 DeadZone(Vector2 v)
        {
            float m = v.magnitude;
            if (m < deadZone) return Vector2.zero;
            return v.normalized * Mathf.InverseLerp(deadZone, 1f, Mathf.Min(m, 1f));
        }
    }
}
