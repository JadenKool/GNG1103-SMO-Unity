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
        public const string OpsUri = "wss://ops.cgo.live/VR";

        public TelemetryHub hub;
        public EnvironmentSwitcher switcher;
        [Tooltip("Places the card 1 m in front of the eyes, once.")]
        public ComfortPlacement placement;
        public Button simulationButton, opsButton;
        public Text sourceStatus;
        public Color idleColor = new Color(0.25f, 0.28f, 0.33f, 1f), activeColor = new Color(0.2f, 0.75f, 1f, 1f);

        void OnEnable() { LocalizationManager.LanguageChanged += Refresh; Refresh(); }
        void OnDisable() => LocalizationManager.LanguageChanged -= Refresh;

        IEnumerator Start()
        {
            // The first XR frames report a zero head pose: place the card again once the headset is really tracking.
            var head = placement ? placement.head : null;
            float until = Time.unscaledTime + 5f;
            while (UnityEngine.XR.XRSettings.isDeviceActive && head && head.localPosition.sqrMagnitude < 1e-4f && Time.unscaledTime < until)
                yield return null;
            if (placement) placement.Snap();
        }

        public void UseSimulation() { if (hub) hub.SwitchDataSource(DataSource.SimulatedLocal); Refresh(); }

        public void UseOpsLive()
        {
            if (hub) { hub.webSocketUri = OpsUri; hub.SwitchDataSource(DataSource.WebSocket8101); }
            Refresh();
        }

        public void StartTabletop() => Launch(EnvironmentSwitcher.Mode.MR);
        public void StartOrbit() => Launch(EnvironmentSwitcher.Mode.VR);

        void Launch(EnvironmentSwitcher.Mode mode)
        {
            if (switcher) switcher.BeginSession(mode);
            gameObject.SetActive(false);                     // gone for the rest of the session
        }

        void Refresh()
        {
            bool ops = hub && hub.source == DataSource.WebSocket8101;
            Tint(simulationButton, !ops);
            Tint(opsButton, ops);
            if (sourceStatus)
                sourceStatus.text = LocalizationManager.Tr("Source:") + "  " + (ops ? LocalizationManager.Tr("OPS LIVE") + "  " + OpsUri : LocalizationManager.Tr("SIMULATION (local)"));
        }

        void Tint(Button b, bool on) { if (b && b.targetGraphic) b.targetGraphic.color = on ? activeColor : idleColor; }
    }
}
