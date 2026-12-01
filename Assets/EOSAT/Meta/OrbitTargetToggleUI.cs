// OrbitTargetToggleUI.cs - the "Camera target" button on the VR console.
// Press = switch OrbitalViewerLocomotion between Follow Earth and Follow Satellite; the label shows the current one.

using UnityEngine;
using UnityEngine.UI;

namespace Eosat.Meta
{
    public class OrbitTargetToggleUI : MonoBehaviour
    {
        public OrbitalViewerLocomotion orbit;
        public Button button;
        public Text label;
        public Image background;
        public Color earthColor = new Color(0.2f, 0.55f, 1f, 1f);
        public Color satelliteColor = new Color(0.761f, 0.369f, 0f, 1f);   // #C25E00: dark amber, white text stays readable

        public const string SatelliteText = "<b>FOLLOW: SATELLITE</b>\n<size=19>Tap for Earth</size>",
                            EarthText = "<b>FOLLOW: EARTH</b>\n<size=19>Tap for Satellite</size>";

        void OnEnable()
        {
            if (button) button.onClick.AddListener(OnClick);
            if (orbit) orbit.TargetChanged += OnChanged;
            LocalizationManager.LanguageChanged += Refresh;
            Refresh();
        }

        void OnDisable()
        {
            if (button) button.onClick.RemoveListener(OnClick);
            if (orbit) orbit.TargetChanged -= OnChanged;
            LocalizationManager.LanguageChanged -= Refresh;
        }

        void OnClick() { if (orbit) orbit.ToggleTarget(); }
        void OnChanged(OrbitalViewerLocomotion.Target _) => Refresh();

        void Refresh()
        {
            bool sat = orbit && orbit.FollowingSatellite;
            if (label) label.text = LocalizationManager.Tr(sat ? SatelliteText : EarthText);
            if (background) background.color = sat ? satelliteColor : earthColor;
        }
    }
}
