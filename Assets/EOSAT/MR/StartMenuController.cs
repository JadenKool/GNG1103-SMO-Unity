// StartMenuController.cs - minimal MR launch card shown on startup (EN / FR, data source, START TABLETOP / START ORBIT).
// Nothing else is visible until a mode is launched: EnvironmentSwitcher (waitForStartMenu) keeps both environments,
// the screens, iPad, HUD and banner off and ignores B / Y / V. Launching hands over to EnvironmentSwitcher.BeginSession,
// which places the MR tabletop on the user's gaze at that moment (MR now, or on the first VR -> MR switch).
// Hierarchy: OVRCameraRig > TrackingSpace > Start Menu (MR launch card) [Canvas + ComfortPlacement + this]

using System.Collections;
using Eosat.Meta;
using UnityEngine;
using UnityEngine.UI;

namespace Eosat.MR
{
    public class StartMenuController : MonoBehaviour
    {
        public TelemetryHub hub;
        public EnvironmentSwitcher switcher;
        [Tooltip("Places the card 1 m in front of the eyes, once.")]
        public ComfortPlacement placement;
        public Button simulationButton, tcpButton;
        public Text sourceStatus;
        public Color idleColor = new Color(0.25f, 0.28f, 0.33f, 1f), activeColor = new Color(0.2f, 0.75f, 1f, 1f);

        void OnEnable() { LocalizationManager.LanguageChanged += Refresh; Refresh(); }
        void OnDisable() => LocalizationManager.LanguageChanged -= Refresh;

        [Tooltip("Card height above the TrackingSpace floor is kept in this band (m): never on the floor or in the ceiling.")]
        public Vector2 eyeHeightBand = new Vector2(1.15f, 1.85f);

        IEnumerator Start()
        {
            // First XR frames: zero head pose, then the origin may still switch Device -> Floor. Wait until the head
            // has been tracked and steady (< 5 cm / frame vertically) for 0.4 s, at most 5 s, then place once.
            var head = placement ? placement.head : null;
            float until = Time.unscaledTime + 5f, steady = 0f;
            Vector3 last = head ? head.localPosition : Vector3.zero;
            while (UnityEngine.XR.XRSettings.isDeviceActive && head && steady < 0.4f && Time.unscaledTime < until)
            {
                yield return null;
                Vector3 p = head.localPosition;
                bool ok = p.sqrMagnitude > 1e-4f && Mathf.Abs(p.y - last.y) < 0.05f;
                steady = ok ? steady + Time.unscaledDeltaTime : 0f;
                last = p;
            }
            Recenter();
        }

        void Awake() => OVRManager.HMDMounted += OnMounted;
        void OnDestroy() => OVRManager.HMDMounted -= OnMounted;
        // Headset put on while the menu is up: level it again once it has settled on the head.
        void OnMounted() { if (isActiveAndEnabled) { CancelInvoke(nameof(Recenter)); Invoke(nameof(Recenter), 0.5f); } }

        /// <summary>RECENTER button (and start-up): card 1 m ahead of the eyes, height clamped to the eye band.</summary>
        public void Recenter()
        {
            if (!placement) return;
            placement.Snap();
            var lp = transform.localPosition;                // parent = TrackingSpace: local y = height above the floor
            lp.y = Mathf.Clamp(lp.y, eyeHeightBand.x, eyeHeightBand.y);
            transform.localPosition = lp;
        }

        public void UseSimulation() { if (hub) hub.SwitchDataSource(DataSource.SimulatedLocal); Refresh(); }

        /// <summary>LIVE TCP: state / power / requests from the simulator at hub.host (8100 / 8102 / 8104).</summary>
        public void UseTcpLive() { if (hub) hub.SwitchDataSource(DataSource.Tcp8100); Refresh(); }

        public void StartTabletop() => Launch(EnvironmentSwitcher.Mode.MR);
        public void StartOrbit() => Launch(EnvironmentSwitcher.Mode.VR);

        void Launch(EnvironmentSwitcher.Mode mode)
        {
            if (switcher) switcher.BeginSession(mode);
            gameObject.SetActive(false);                     // gone for the rest of the session
        }

        void Refresh()
        {
            bool tcp = hub && hub.source == DataSource.Tcp8100;
            Tint(simulationButton, !tcp);
            Tint(tcpButton, tcp);
            if (sourceStatus)
                sourceStatus.text = LocalizationManager.Tr("Source:") + "  " + (tcp ? LocalizationManager.Tr("LIVE TCP") + $"  {hub.host}:{hub.port}" : LocalizationManager.Tr("SIMULATION (local)"));
        }

        void Tint(Button b, bool on) { if (b && b.targetGraphic) b.targetGraphic.color = on ? activeColor : idleColor; }
    }
}
