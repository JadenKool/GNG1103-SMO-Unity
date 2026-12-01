// ControllerButtonCallouts.cs  -  Meta XR Core SDK (OVRInput / OVRCameraRig)
// Floating dark pill labels on one Quest controller, each tied to its button by a thin curved line.
// Text follows the mode (MR tabletop / VR orbit) and the language; callouts with no text in a mode (Grip in VR,
// Left Wrist in MR) hide. The whole set hides while the controller is not tracked, or when the Controls toggle is off.
// Hierarchy: OVRCameraRig > TrackingSpace > LeftHandAnchor / RightHandAnchor > Controller Button Callouts (this)
// Button positions (fallbackAnchorLocal) and label spots (labelOffsetLocal) are controller-local metres: tune them
// in the Inspector for Quest 2 vs Quest 3 controllers. If the controller model has a bone whose name contains
// anchorChildHint, the line starts there instead.

using System;
using UnityEngine;
using UnityEngine.UI;

namespace Eosat.Meta
{
    public class ControllerButtonCallouts : MonoBehaviour
    {
        [Serializable]
        public struct CalloutDef
        {
            public string id;                    // button name shown in the pill ("TRIGGER", "A", ...)
            public string anchorChildHint;       // controller-model bone to attach to, if present
            public Vector3 fallbackAnchorLocal;  // button position on the controller (controller-local m)
            public Vector3 labelOffsetLocal;     // label position (controller-local m)
            public string mrLabel, vrLabel;      // empty = hidden in that mode
            public bool hideInVR;
        }

        public OVRInput.Controller controller = OVRInput.Controller.RTouch;
        [Tooltip("CenterEyeAnchor. Auto-found if empty.")]
        public Transform head;
        public CalloutDef[] callouts = new CalloutDef[0];
        public Material lineMaterial;
        public Sprite pillSprite;
        public Font font;
        [Tooltip("Controls toggles (wrist iPad + MR Telemetry Data) kept in step with the shown state.")]
        public Toggle[] toggles = new Toggle[0];
        public float pixelSize = 0.0003f, maxLabelWidthPx = 280f;
        public int fontSize = 22;
        public Color pillColor = new Color(0x14 / 255f, 0x16 / 255f, 0x1A / 255f, 0.92f), lineColor = new Color(1f, 1f, 1f, 0.7f);

        /// <summary>Shared by both controllers: the Controls toggle shows / hides every callout.</summary>
        public static bool Shown { get; private set; } = true;
        [Tooltip("VR Orbit: hide the 3D pills (they covered the wrist iPad); the docked VR Controls Guide shows the same bindings.")]
        public bool hideInVrMode = true;
        public static event Action<bool> ShownChanged;

        /// <summary>For the Controls toggles (persistent listener): shows / hides the callouts on both controllers.</summary>
        public void SetShown(bool on) { Shown = on; ShownChanged?.Invoke(on); }

        class Item { public CalloutDef def; public Transform point, label; public RectTransform pill, textRt; public Text text; public LineRenderer line; public bool found; }

        Item[] items = new Item[0];
        Transform root;
        string shownKey;
        float nextHintSearch, hintSearchUntil;

        void Awake()
        {
            if (!head)
            {
                var rig = FindAnyObjectByType<OVRCameraRig>();
                if (rig) head = rig.centerEyeAnchor;
            }
        }

        void OnEnable()
        {
            ShownChanged += SyncToggles;
            LocalizationManager.LanguageChanged += Relabel;
            EnvironmentSwitcher.ModeChanged += OnMode;
            SyncToggles(Shown);
        }

        void OnDisable()
        {
            ShownChanged -= SyncToggles;
            LocalizationManager.LanguageChanged -= Relabel;
            EnvironmentSwitcher.ModeChanged -= OnMode;
        }

        void OnMode(EnvironmentSwitcher.Mode _) => Relabel();
        void Relabel() => shownKey = null;

        void SyncToggles(bool on) { foreach (var t in toggles) if (t) t.SetIsOnWithoutNotify(on); }

        void Start()
        {
            root = new GameObject("Callouts (runtime)").transform;
            root.SetParent(transform.parent ? transform.parent : transform, false);
            items = new Item[callouts.Length];
            for (int i = 0; i < callouts.Length; i++) items[i] = Build(callouts[i]);
            hintSearchUntil = Time.unscaledTime + 10f;                    // controller models load a little after start
        }

        Item Build(CalloutDef d)
        {
            var it = new Item { def = d };
            it.point = new GameObject("Button " + d.id).transform;
            it.point.SetParent(root, false);
            it.point.localPosition = d.fallbackAnchorLocal;

            var lgo = new GameObject("Label " + d.id, typeof(RectTransform));
            it.label = lgo.transform;
            it.label.SetParent(root, false);
            it.label.localPosition = d.labelOffsetLocal;
            var canvas = lgo.AddComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace; canvas.sortingOrder = 40;
            lgo.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
            var crt = (RectTransform)lgo.transform; crt.localScale = Vector3.one * pixelSize;

            var pill = new GameObject("Pill", typeof(RectTransform), typeof(Image));
            it.pill = (RectTransform)pill.transform; it.pill.SetParent(crt, false);
            var img = pill.GetComponent<Image>(); img.color = pillColor; img.raycastTarget = false;
            if (pillSprite) { img.sprite = pillSprite; img.type = Image.Type.Sliced; }

            var tgo = new GameObject("Text", typeof(RectTransform), typeof(Text));
            it.textRt = (RectTransform)tgo.transform; it.textRt.SetParent(it.pill, false);
            it.text = tgo.GetComponent<Text>();
            it.text.font = font ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            it.text.fontSize = fontSize; it.text.color = Color.white; it.text.alignment = TextAnchor.MiddleLeft;
            it.text.supportRichText = true; it.text.raycastTarget = false;
            it.text.horizontalOverflow = HorizontalWrapMode.Wrap; it.text.verticalOverflow = VerticalWrapMode.Overflow;

            it.line = new GameObject("Line " + d.id).AddComponent<LineRenderer>();
            it.line.transform.SetParent(root, false);
            it.line.useWorldSpace = true; it.line.positionCount = 10; it.line.widthMultiplier = 0.0012f;
            it.line.numCapVertices = 2; it.line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            it.line.startColor = it.line.endColor = lineColor;
            if (lineMaterial) it.line.sharedMaterial = lineMaterial;
            return it;
        }

        static bool IsVR => EnvironmentSwitcher.Instance && !EnvironmentSwitcher.Instance.IsMR;

        /// <summary>Text a callout shows in a mode; empty = hidden.</summary>
        public static string LabelFor(CalloutDef d, bool vr) => vr ? (d.hideInVR ? "" : d.vrLabel) : d.mrLabel;

        void LateUpdate()
        {
            if (!root) return;
            bool tracked = UnityEngine.XR.XRSettings.isDeviceActive && OVRInput.GetControllerPositionTracked(controller);
            bool show = Shown && tracked && head && !(hideInVrMode && IsVR);   // VR: VrControlsLegend above the iPad instead
            if (root.gameObject.activeSelf != show) root.gameObject.SetActive(show);
            if (!show) return;

            if (Time.unscaledTime < hintSearchUntil && Time.unscaledTime >= nextHintSearch) { nextHintSearch = Time.unscaledTime + 1f; FindBones(); }

            bool vr = IsVR;
            string key = (vr ? "vr" : "mr") + LocalizationManager.Language;
            bool relabel = key != shownKey;
            shownKey = key;

            Vector3 up = head.parent ? head.parent.up : Vector3.up;              // player's up: labels never roll sideways
            foreach (var it in items)
            {
                string label = LabelFor(it.def, vr);
                bool on = !string.IsNullOrEmpty(label);
                if (it.label.gameObject.activeSelf != on) { it.label.gameObject.SetActive(on); it.line.enabled = on; }
                if (!on) continue;
                if (relabel) SetText(it, "<b><color=#4DC8FF>" + LocalizationManager.Tr(it.def.id) + "</color></b>  " + LocalizationManager.Tr(label));

                Vector3 labelPos = it.label.position;
                it.label.rotation = Quaternion.LookRotation(labelPos - head.position, up);     // canvas is read from its -Z side
                // Line from the button to the near edge of the pill, bowed upward (quadratic Bezier, 10 points).
                Vector3 a = it.point.position;
                float halfW = it.pill.sizeDelta.x * 0.5f * pixelSize;
                Vector3 right = it.label.right;
                Vector3 b = labelPos - right * Mathf.Sign(Vector3.Dot(labelPos - a, right)) * halfW;
                Vector3 c = (a + b) * 0.5f + up * (Vector3.Distance(a, b) * 0.3f);
                for (int i = 0; i < 10; i++)
                {
                    float t = i / 9f, u = 1f - t;
                    it.line.SetPosition(i, u * u * a + 2f * u * t * c + t * t * b);
                }
            }
        }

        void SetText(Item it, string s)
        {
            it.text.text = s;
            const float pad = 14f;
            it.textRt.sizeDelta = new Vector2(maxLabelWidthPx, 10f);
            float w = Mathf.Min(maxLabelWidthPx, it.text.preferredWidth + 2f);
            it.textRt.sizeDelta = new Vector2(w, 10f);
            float h = it.text.preferredHeight;
            it.textRt.sizeDelta = new Vector2(w, h);
            it.pill.sizeDelta = new Vector2(w + 2f * pad, h + pad);
        }

        // Attach lines to the controller model's bones once it has loaded (names vary by SDK / headset; fallback = offsets).
        void FindBones()
        {
            foreach (var it in items)
            {
                if (it.found || string.IsNullOrEmpty(it.def.anchorChildHint)) continue;
                foreach (var t in transform.parent ? transform.parent.GetComponentsInChildren<Transform>(true) : new Transform[0])
                {
                    if (t.IsChildOf(root) || t.GetComponents<Component>().Length != 1) continue;   // bare bones only (no interactors / UI)
                    if (t.name.IndexOf(it.def.anchorChildHint, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    it.point.SetParent(t, false); it.point.localPosition = Vector3.zero;
                    it.found = true;
                    break;
                }
            }
        }
    }
}
