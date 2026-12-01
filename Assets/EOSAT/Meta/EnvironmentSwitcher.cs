// EnvironmentSwitcher.cs  -  Meta XR Core SDK (OVRCameraRig / OVRPassthroughLayer / OVRInput)
// One scene, one OVRCameraRig, two modes. B or Y switches (V on the keyboard for desktop testing):
//
//   MR Tabletop (free space)                      VR Orbit (immersive)
//   Environment_MR on, Environment_VR off         Environment_VR on, Environment_MR off
//   Passthrough ON (CenterEye alpha 0, no sky)    Passthrough OFF (Skybox)
//   Rig back in plain room space, orbit OFF       OrbitalViewerLocomotion ON (rig locked to a sphere round Earth)
//   Thumbsticks -> TabletopZoom (globe scale)     VR: left stick orbit, right stick zoom
//
// Everything changes inside one fade-to-dark (0.15 s), so the rig move and the passthrough/skybox swap
// are never seen as a hard black<->white cut.

using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

namespace Eosat.Meta
{
    [DisallowMultipleComponent]
    public class EnvironmentSwitcher : MonoBehaviour
    {
        public enum Mode { VR, MR }

        [Header("Environment roots")]
        [SerializeField] GameObject environmentVR;
        [SerializeField] GameObject environmentMR;
        [SerializeField] Mode startMode = Mode.MR;

        [Header("Thumbstick owners (exactly one is enabled at a time)")]
        [Tooltip("VR: orbits the rig around the Earth (on the parent of OVRCameraRig).")]
        [SerializeField] OrbitalViewerLocomotion orbitalLocomotion;
        [Tooltip("MR: zooms the tabletop globe.")]
        [SerializeField] TabletopZoom tabletopZoom;
        [Tooltip("Shown only in VR (e.g. the VR control console).")]
        [SerializeField] GameObject[] vrOnlyObjects = Array.Empty<GameObject>();
        [Tooltip("Shown only in MR (e.g. the white platform), for objects that live outside Environment_MR.")]
        [SerializeField] GameObject[] mrOnlyObjects = Array.Empty<GameObject>();

        [Header("Camera / passthrough (auto-found if empty)")]
        [SerializeField] Camera centerEyeCamera;
        [SerializeField] OVRPassthroughLayer passthroughLayer;
        [Tooltip("Skybox used in VR. Lighting > Environment > Skybox Material must be None in the scene.")]
        [SerializeField] Material vrSkybox;
        [Tooltip("Shown in MR when there is no camera feed (desktop, or Link with passthrough off) instead of pure black.")]
        [SerializeField] Color noPassthroughBackground = new Color(0.30f, 0.30f, 0.32f, 1f);
        [Tooltip("Star-field sky for MR when there is no camera feed (replaces the grey). Made by EOSAT > Space Background for MR Tabletop.")]
        [SerializeField] Material mrSkybox;
        [Tooltip("Also show the space sky in MR when passthrough IS running (hides the real room). Toggled in MR by clicking either thumbstick.")]
        [SerializeField] bool mrSpaceEvenWithPassthrough;
        [Tooltip("MR floor platform (hidden automatically when real-room passthrough is visible so it does not cover your floor).")]
        [SerializeField] GameObject mrFloorPlatform;

        [Header("Input")]
        [Tooltip("B on the right controller (switches MR Tabletop <-> VR Orbit).")]
        [SerializeField] OVRInput.Button switchButton = OVRInput.Button.Two;
        [Tooltip("Y on the left controller (switches MR Tabletop <-> VR Orbit).")]
        [SerializeField] OVRInput.Button alternateButton = OVRInput.Button.Four;
        [Tooltip("Left thumbstick click: toggle Passthrough (real room) vs Space backdrop in MR Tabletop.")]
        [SerializeField] OVRInput.Button passthroughToggleButton = OVRInput.Button.PrimaryThumbstick;
        [Tooltip("Right thumbstick click: toggle Passthrough (real room) vs Space backdrop in MR Tabletop.")]
        [SerializeField] OVRInput.Button passthroughAlternateButton = OVRInput.Button.SecondaryThumbstick;
        [SerializeField] OVRInput.Controller controllers = OVRInput.Controller.Touch;
        [SerializeField] Key desktopKey = Key.V;
        [Tooltip("Not P: SimulatedSpacecraft uses P to deploy / stow the panels.")]
        [SerializeField] Key desktopPassthroughKey = Key.O;
        [SerializeField] float cooldownSeconds = 0.6f;

        [Header("Transition")]
        [SerializeField, Range(0f, 0.5f)] float fadeSeconds = 0.15f;
        [SerializeField] Color fadeColor = new Color(0.05f, 0.05f, 0.07f, 1f);

        [Header("Start menu")]
        [Tooltip("Show nothing and ignore B / Y / V until BeginSession is called (the MR Start Menu).")]
        [SerializeField] bool waitForStartMenu;
        [Tooltip("Globe Anchor spawner: placed on the user's gaze the first time MR is shown (Start Menu or first VR -> MR switch).")]
        [SerializeField] EyeLevelSpawner mrPlacement;
        [Tooltip("Hidden while the Start Menu is open, shown in both modes after (e.g. the command banner).")]
        [SerializeField] GameObject[] sessionObjects = Array.Empty<GameObject>();
        [Tooltip("RECENTER VIEW also re-snaps these in front of the eyes (command banner).")]
        [SerializeField] ComfortPlacement[] recenterSnaps = Array.Empty<ComfortPlacement>();

        [Header("Events")]
        public UnityEvent<bool> onSwitched;   // true = MR

        /// <summary>False while the Start Menu is open: mode switches are ignored.</summary>
        public bool ReadyToSwitch { get; private set; }
        bool mrNeedsFirstPlacement;

        public Mode Current { get; private set; }
        public bool IsMR => Current == Mode.MR;
        public bool PassthroughRunning => UnityEngine.XR.XRSettings.isDeviceActive && OVRManager.IsInsightPassthroughInitialized();
        /// <summary>True when MR mode is currently displaying real-room passthrough (not the space starfield).</summary>
        public bool PassthroughActive => Current == Mode.MR && PassthroughRunning && !mrSpaceEvenWithPassthrough;
        public static event Action<Mode> ModeChanged;
        public static event Action<bool> PassthroughChanged;
        public static EnvironmentSwitcher Instance { get; private set; }

        static readonly Color Transparent = new Color(0f, 0f, 0f, 0f);
        float lastSwitch = -10f;
        float lastPassthroughToggle = -10f;
        bool busy, started;
        Renderer fadeQuad;
        Material fadeMat;

        void Awake()
        {
            Instance = this;
            if (!centerEyeCamera)
            {
                var rig = FindAnyObjectByType<OVRCameraRig>();
                if (rig) centerEyeCamera = rig.centerEyeAnchor.GetComponent<Camera>();
            }
            if (!passthroughLayer) passthroughLayer = FindAnyObjectByType<OVRPassthroughLayer>(FindObjectsInactive.Include);
            if (!mrFloorPlatform && environmentMR)
            {
                var fp = environmentMR.transform.Find("White Platform (MR floor)");
                if (fp) mrFloorPlatform = fp.gameObject;
            }
            if (!orbitalLocomotion) orbitalLocomotion = FindAnyObjectByType<OrbitalViewerLocomotion>(FindObjectsInactive.Include);
            if (!tabletopZoom) tabletopZoom = FindAnyObjectByType<TabletopZoom>(FindObjectsInactive.Include);

            // Only one script may own clear flags / skybox, otherwise they fight on every switch.
            foreach (var pt in FindObjectsByType<PassthroughToggle>(FindObjectsInactive.Include)) pt.enabled = false;

            // Nothing moves the player until Start has picked the mode.
            if (orbitalLocomotion) orbitalLocomotion.enabled = false;
            if (tabletopZoom) tabletopZoom.enabled = false;
            BuildFadeQuad();
        }

        IEnumerator Start()
        {
            yield return null;               // let OVRManager / XR start first
            started = true;
            if (waitForStartMenu)
            {
                // Start Menu: passthrough only, no environments / panels until a mode is launched.
                Current = Mode.MR;
                foreach (var go in vrOnlyObjects) if (go) go.SetActive(false);
                foreach (var go in mrOnlyObjects) if (go) go.SetActive(false);
                foreach (var go in sessionObjects) if (go) go.SetActive(false);
                if (environmentVR) environmentVR.SetActive(false);
                if (environmentMR) environmentMR.SetActive(false);
                if (passthroughLayer) { passthroughLayer.enabled = true; passthroughLayer.hidden = false; }
                ApplyMrBackground();
                mrNeedsFirstPlacement = true;
                yield break;
            }
            Apply(startMode);
            ReadyToSwitch = true;
        }

        /// <summary>Start Menu launch: show the session objects and enter the mode. MR is placed on the gaze now; after a VR start,
        /// on the first switch to MR (after the rig is back in room space).</summary>
        public void BeginSession(Mode mode)
        {
            if (!started || ReadyToSwitch) return;
            ReadyToSwitch = true;
            lastSwitch = Time.unscaledTime;
            StartCoroutine(FadeAction(() =>
            {
                foreach (var go in sessionObjects) if (go) go.SetActive(true);
                Apply(mode);
            }));
        }

        void OnDestroy() { if (Instance == this) Instance = null; if (fadeMat) Destroy(fadeMat); }

        void Update()
        {
            if (!started) return;

            // Passthrough may finish starting a moment later: space / grey -> real room once it is up.
            // Also re-asserts the star field if another script (e.g. the desktop preview) painted the camera grey.
            if (Current == Mode.MR && centerEyeCamera && !busy &&
                (MrSpace != mrSpaceApplied || (mrSpaceApplied && (centerEyeCamera.clearFlags != CameraClearFlags.Skybox || RenderSettings.skybox != mrSkybox))))
                ApplyMrBackground();

            bool pressed = OVRInput.GetDown(switchButton, controllers) || OVRInput.GetDown(alternateButton, controllers);
            var kb = Keyboard.current;
            if (kb != null && !UiHoverNav.IsTextInputFocused() && kb[desktopKey].wasPressedThisFrame) pressed = true;
            if (pressed && ReadyToSwitch) Switch();

            // Thumbstick click (left or right) toggles Passthrough (real room) <-> Space starfield while in MR mode.
            // Not while the Start Menu is open; ignore stick clicks while a stick is tilted (zoom / push-pull / UI nav press it by accident).
            if (Current == Mode.MR && ReadyToSwitch && !busy)
            {
                bool tilted = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, controllers).magnitude > 0.5f
                           || OVRInput.Get(OVRInput.Axis2D.SecondaryThumbstick, controllers).magnitude > 0.5f;
                bool ptPressed = !tilted && (OVRInput.GetDown(passthroughToggleButton, controllers) || OVRInput.GetDown(passthroughAlternateButton, controllers));
                if (kb != null && !UiHoverNav.IsTextInputFocused() && kb[desktopPassthroughKey].wasPressedThisFrame) ptPressed = true;
                if (ptPressed && Time.unscaledTime - lastPassthroughToggle >= cooldownSeconds)
                {
                    lastPassthroughToggle = Time.unscaledTime;
                    TogglePassthrough();
                }
            }
        }

        /// <summary>Toggle MR background between real-room Passthrough and the space starfield.</summary>
        public void TogglePassthrough() => SetPassthrough(mrSpaceEvenWithPassthrough);

        /// <summary>Enable (true = real room when available) or disable (false = space starfield) MR passthrough.</summary>
        public void SetPassthrough(bool on)
        {
            mrSpaceEvenWithPassthrough = !on;
            if (Current == Mode.MR) ApplyMrBackground();
            Debug.Log("[EnvironmentSwitcher] MR passthrough toggled: " + (PassthroughActive ? "ON (real room)" : "OFF (space backdrop)"));
            PassthroughChanged?.Invoke(PassthroughActive);
        }

        /// <summary>Flip VR <-> MR. Public so a tablet button can call it.</summary>
        public void Switch() => SetMode(Current == Mode.VR ? Mode.MR : Mode.VR);

        /// <summary>RECENTER VIEW (MR Telemetry screen, VR iPad). MR: globe + screens + replay console + floor on the gaze.
        /// VR: orbit view recentred. Both: HUD / banner re-snapped in front of the eyes.</summary>
        public void RecenterCurrentView()
        {
            if (!ReadyToSwitch || busy) return;
            if (Current == Mode.MR) { if (mrPlacement) mrPlacement.Place(); }
            else if (orbitalLocomotion) orbitalLocomotion.Recenter();
            foreach (var p in recenterSnaps) if (p) p.Snap();
        }

        /// <summary>For a UI Toggle (on = MR).</summary>
        public void SetMR(bool mr) => SetMode(mr ? Mode.MR : Mode.VR);

        public void SetMode(Mode mode)
        {
            if (!started || !ReadyToSwitch || busy || mode == Current) return;
            if (Time.unscaledTime - lastSwitch < cooldownSeconds) return;
            lastSwitch = Time.unscaledTime;
            StartCoroutine(FadeAction(() => Apply(mode)));
        }

        /// <summary>Run something that moves the view (e.g. changing the orbit target) hidden behind the short fade.</summary>
        public void RunBehindFade(Action action)
        {
            if (action == null) return;
            if (busy || !isActiveAndEnabled) { action(); return; }
            StartCoroutine(FadeAction(action));
        }

        IEnumerator FadeAction(Action action)
        {
            busy = true;
            if (fadeSeconds > 0f && fadeQuad) yield return Fade(0f, 1f);
            action();
            yield return null;                // one fully covered frame while the new environment appears
            if (fadeSeconds > 0f && fadeQuad) yield return Fade(1f, 0f);
            busy = false;
        }

        IEnumerator Fade(float from, float to)
        {
            fadeQuad.enabled = true;
            for (float t = 0f; t < fadeSeconds; t += Time.unscaledDeltaTime)
            {
                SetFadeAlpha(Mathf.Lerp(from, to, t / fadeSeconds));
                yield return null;
            }
            SetFadeAlpha(to);
            fadeQuad.enabled = to > 0.001f;
        }

        void Apply(Mode mode)
        {
            Current = mode;
            bool mr = mode == Mode.MR;

            // 1) MR: rig back at its room pose FIRST (orbit off), so nothing MR ever appears or gets placed in VR orbit space.
            if (mr && orbitalLocomotion)
            {
                orbitalLocomotion.enabled = false;
                orbitalLocomotion.ResetToRoom();
            }

            // 2) Environments.
            if (environmentVR) environmentVR.SetActive(!mr);
            if (environmentMR) environmentMR.SetActive(mr);
            foreach (var go in vrOnlyObjects) if (go) go.SetActive(!mr);
            foreach (var go in mrOnlyObjects) if (go) go.SetActive(mr);

            // 3) VR: zoom OFF, orbit ON (it places the rig on the sphere around the Earth). MR: sticks zoom the globe.
            if (tabletopZoom) tabletopZoom.enabled = mr;
            if (!mr && orbitalLocomotion)
            {
                orbitalLocomotion.ResetView();      // Earth straight ahead at eye level, starting distance
                orbitalLocomotion.enabled = true;
            }

            // 4) First MR of the session: place globe + screens + platform on the gaze now. Later switches keep wherever they were dragged.
            if (mr && mrNeedsFirstPlacement && mrPlacement)
            {
                mrNeedsFirstPlacement = false;
                mrPlacement.Place();
            }

            // 3) Passthrough + camera background.
            if (passthroughLayer)
            {
                if (mr && !passthroughLayer.enabled) passthroughLayer.enabled = true;
                passthroughLayer.hidden = !mr;
            }
            if (centerEyeCamera)
            {
                if (mr)
                {
                    ApplyMrBackground();
                }
                else
                {
                    centerEyeCamera.clearFlags = vrSkybox ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                    if (!vrSkybox) centerEyeCamera.backgroundColor = Color.black;
                }
            }
            if (!mr) RenderSettings.skybox = vrSkybox;      // MR sets its own (null over passthrough, star field without it)

            Debug.Log("[EnvironmentSwitcher] " + (mr
                ? "MR tabletop: " + (MrSpace ? "space background" : PassthroughRunning ? "passthrough on" : "passthrough not running (grey stand-in)")
                : "VR orbit: skybox, left stick = orbit, right stick = zoom"));
            onSwitched?.Invoke(mr);
            ModeChanged?.Invoke(mode);
        }

        bool MrSpace => mrSkybox && (mrSpaceEvenWithPassthrough || !PassthroughRunning);
        bool mrSpaceApplied;

        // MR background: real room (alpha 0 -> Underlay passthrough), or the star field when there is no camera feed.
        void ApplyMrBackground()
        {
            mrSpaceApplied = MrSpace;
            bool showPassthrough = !mrSpaceApplied && PassthroughRunning;
            if (passthroughLayer)
            {
                if (showPassthrough && !passthroughLayer.enabled) passthroughLayer.enabled = true;
                passthroughLayer.hidden = !showPassthrough;
            }
            // Hide the opaque white floor disc while real-room passthrough is active so it does not cover the real floor.
            if (mrFloorPlatform && environmentMR && environmentMR.activeInHierarchy)
                mrFloorPlatform.SetActive(!showPassthrough);
            if (!centerEyeCamera) return;
            if (mrSpaceApplied)
            {
                centerEyeCamera.clearFlags = CameraClearFlags.Skybox;
                RenderSettings.skybox = mrSkybox;
            }
            else
            {
                centerEyeCamera.clearFlags = CameraClearFlags.SolidColor;
                centerEyeCamera.backgroundColor = showPassthrough ? Transparent : noPassthroughBackground;
                RenderSettings.skybox = null;               // a skybox would paint over the passthrough
            }
        }

        // A small dark quad just in front of the eyes; drawn last, ignores depth.
        void BuildFadeQuad()
        {
            if (!centerEyeCamera) return;
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "EnvironmentSwitcher Fade";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(centerEyeCamera.transform, false);
            float d = Mathf.Max(centerEyeCamera.nearClipPlane * 1.5f, 0.06f);
            go.transform.localPosition = new Vector3(0f, 0f, d);
            go.transform.localScale = Vector3.one * d * 6f;           // covers the whole field of view
            fadeMat = new Material(Shader.Find("UI/Default"));         // alpha-blended, stereo-safe, ZTest settable
            fadeMat.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);   // draw over everything
            fadeMat.renderQueue = 5000;
            fadeQuad = go.GetComponent<Renderer>();
            fadeQuad.sharedMaterial = fadeMat;
            fadeQuad.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            fadeQuad.receiveShadows = false;
            SetFadeAlpha(0f);
            fadeQuad.enabled = false;
        }

        void SetFadeAlpha(float a)
        {
            if (!fadeMat) return;
            var c = fadeColor; c.a = a;
            fadeMat.color = c;
        }
    }
}
