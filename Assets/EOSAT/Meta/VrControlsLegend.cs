// VrControlsLegend.cs - VR Orbit: display-only controls strip docked 1.6 cm above the wrist iPad.
// Replaces the 3D controller pills in VR (they covered the iPad). Shown while the shared Controls toggle is on and not in MR.
// Bindings match OrbitalViewerLocomotion: LEFT stick orbits, RIGHT stick (Y) zooms. No raycaster: never blocks a laser.

using UnityEngine;
using UnityEngine.UI;

namespace Eosat.Meta
{
    public class VrControlsLegend : MonoBehaviour
    {
        public GameObject visual;
        public Text leftRow, rightRow;

        public const string LeftStick = "Orbit 360°", RightStick = "Zoom";
        // One short line per hand (24 px on the strip): "LEFT  STICK Orbit · Y Switch · X Recenter · TRIG Click".
        static string RowText(string side, string stick, string swapBtn, string clickBtn) =>
            $"<color=#4DC8FF><b>{side}</b></color>  <color=#4DC8FF>STICK</color> {stick} · <color=#4DC8FF>{swapBtn}</color> Switch · " +
            $"<color=#4DC8FF>{clickBtn}</color> Recenter · <color=#4DC8FF>TRIG</color> Click";
        public static readonly string LeftText = RowText("LEFT", "Orbit", "Y", "X"), RightText = RowText("RIGHT", RightStick, "B", "A");

        void OnEnable()
        {
            ControllerButtonCallouts.ShownChanged += OnShown;
            EnvironmentSwitcher.ModeChanged += OnMode;
            LocalizationManager.LanguageChanged += Refresh;
            Refresh();
        }

        void OnDisable()
        {
            ControllerButtonCallouts.ShownChanged -= OnShown;
            EnvironmentSwitcher.ModeChanged -= OnMode;
            LocalizationManager.LanguageChanged -= Refresh;
        }

        void OnShown(bool _) => Refresh();
        void OnMode(EnvironmentSwitcher.Mode _) => Refresh();

        public static bool ShouldShow(bool controlsShown, bool isMR) => controlsShown && !isMR;

        void Refresh()
        {
            var sw = EnvironmentSwitcher.Instance;
            if (visual) visual.SetActive(ShouldShow(ControllerButtonCallouts.Shown, sw && sw.IsMR));
            if (leftRow) leftRow.text = LocalizationManager.Tr(LeftText);
            if (rightRow) rightRow.text = LocalizationManager.Tr(RightText);
        }
    }
}
