using UnityEngine;

namespace Eosat
{
    /// <summary>
    /// Keeps the payload / zenith markers on the EOSAT-1 model readable:
    ///  - PAYLOAD (+Z, nadir deck): teal aperture ring (always on) + boresight arrow + label.
    ///  - ZENITH (-Z, top deck): gold plate (always on) + arrow + label; the arrow grows and brightens while the
    ///    solar panel is still stowed, when the bare box is hardest to read.
    /// Arrows and labels follow the "Body axes" toggle (AxesToggle); the face markers never hide.
    /// Labels are hidden on tiny models (MR tabletop) where they would be unreadable.
    /// </summary>
    [DefaultExecutionOrder(175)]
    public class OrientationMarkers : MonoBehaviour
    {
        public DeployablesAnimator deployables;
        public Transform payloadArrow, zenithArrow;
        public TextMesh payloadLabel, zenithLabel;
        public Renderer zenithArrowRenderer;
        public Color zenithColor = new Color(1f, 0.8f, 0.2f), zenithStowedColor = new Color(1f, 0.95f, 0.55f);
        [Tooltip("Labels only when the model is drawn at least this big (scene units per metre).")]
        public float minScaleForLabels = 0.2f;

        Vector3 zenithBaseScale, zenithBasePos;
        float nextText;
        MaterialPropertyBlock mpb;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        void Awake()
        {
            if (!deployables) deployables = GetComponentInParent<DeployablesAnimator>();
            if (zenithArrow) { zenithBaseScale = zenithArrow.localScale; zenithBasePos = zenithArrow.localPosition; }
        }

        void LateUpdate()
        {
            bool show = AxesToggle.Visible;
            bool labels = show && transform.lossyScale.x >= minScaleForLabels;
            if (payloadArrow) payloadArrow.gameObject.SetActive(show);
            if (zenithArrow) zenithArrow.gameObject.SetActive(show);
            if (payloadLabel) payloadLabel.gameObject.SetActive(labels);
            if (zenithLabel) zenithLabel.gameObject.SetActive(labels);

            bool stowed = deployables && deployables.PanelFraction < 0.05f;
            if (zenithArrow && zenithBaseScale != Vector3.zero)
            {
                float k = stowed ? 1.4f : 1f;                                    // longer while the panel is stowed
                var sc = zenithBaseScale; sc.y *= k; zenithArrow.localScale = sc;
                zenithArrow.localPosition = zenithBasePos + Vector3.down * (zenithBaseScale.y * (k - 1f));   // keep the root on the deck
            }
            if (zenithArrowRenderer)
            {
                mpb ??= new MaterialPropertyBlock();
                zenithArrowRenderer.GetPropertyBlock(mpb);
                mpb.SetColor(BaseColor, stowed ? zenithStowedColor : zenithColor);
                zenithArrowRenderer.SetPropertyBlock(mpb);
            }

            if (Time.unscaledTime < nextText) return;                            // language can change at runtime
            nextText = Time.unscaledTime + 1f;
            if (payloadLabel) payloadLabel.text = LocalizationManager.Tr("PAYLOAD (+Z)");
            if (zenithLabel) zenithLabel.text = LocalizationManager.Tr("ZENITH (-Z)") + (stowed ? "\n" + LocalizationManager.Tr("panel stowed") : "");
        }
    }
}
