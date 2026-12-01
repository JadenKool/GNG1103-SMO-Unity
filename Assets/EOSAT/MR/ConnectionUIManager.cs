using System;
using UnityEngine;
using UnityEngine.UI;

namespace Eosat.MR
{
    /// <summary>
    /// Connection box (MR Connection screen and the VR wrist iPad): SIMULATION or TCP (8100 state / 8102 power / 8104
    /// requests). Every instance shows the same typed address: the draft is shared as you type, and SET IP / 127.0.0.1 /
    /// CLEAR on either panel updates both. The status Text shows exactly which feed is active and whether data is arriving.
    /// </summary>
    public class ConnectionUIManager : MonoBehaviour
    {
        public TelemetryHub hub;

        [Header("Source buttons (optional - auto-wired)")]
        public Button simulatedButton;
        public Button tcpButton;
        [Tooltip("Optional: one drop-down (0 SIMULATION, 1 TCP 8100 / 8102) instead of the buttons - used on the VR wrist iPad.")]
        public Dropdown sourceDropdown;
        public Color activeColor = new Color(0.2f, 0.75f, 1f, 1f);
        public Color idleColor = new Color(0.25f, 0.28f, 0.33f, 1f);

        [Header("Status (legacy UI Text, Rich Text on)")]
        public Text statusText;
        [Tooltip("Optional second line for the socket error / packet rate.")]
        public Text detailText;
        [Range(1f, 20f)] public float refreshHz = 5f;
        [Tooltip("Rich-text colour of CONNECTED. Unity's named 'green' is #008000 (too dark on the tablet), so a bright green is used.")]
        public string connectedColor = "#39FF6A";

        [Header("Custom IP address")]
        [Tooltip("Type with a keyboard, or use the on-screen keypad (KeypadPress).")]
        public InputField hostField;
        public Text hostStatus;
        public int maxHostLength = 32;      // 255.255.255.255:8102

        // Shared by every panel: the address being typed and the last SET IP result (English; translated when shown).
        static string sharedDraftHost, sharedStatusEnglish;
        static event Action<string> DraftHostChanged;
        /// <summary>The address currently typed on any Connection panel (null until someone types).</summary>
        public static string DraftHost => sharedDraftHost;

        float nextRefresh;
        string lastStatus, lastDetail, shownHostStatus;
        string[] dropdownEnglish;
        bool syncing;

        // ---- On-screen keypad (each key's OnClick passes its own character) ----
        public void KeypadPress(string key)
        {
            if (!hostField || string.IsNullOrEmpty(key)) return;
            if (hostField.text.Length + key.Length > maxHostLength) return;
            hostField.text += key;                        // onValueChanged mirrors it to the other panel
        }
        public void KeypadBackspace() { if (hostField && hostField.text.Length > 0) hostField.text = hostField.text.Substring(0, hostField.text.Length - 1); }
        public void KeypadClear() { if (hostField) hostField.text = ""; }
        public void UseLocalhost() { if (hostField) hostField.text = "127.0.0.1"; ApplyCustomHost(); }

        /// <summary>"Set IP" button: point all three TCP channels (state, power, requests) at the typed address.</summary>
        public void ApplyCustomHost()
        {
            if (!hub || !hostField) return;
            bool ok = hub.SetCustomHost(hostField.text);
            // One short line: fits the 40 px status box on the iPad and the MR Connection screen.
            sharedStatusEnglish = ok
                ? $"<color={connectedColor}>Set: {hub.host}</color> — " + (hub.IsNetworkSource ? "reconnecting" : "press TCP")
                : "<color=#FF6A6A>" + hub.LastHostError + "</color>";
            nextRefresh = 0f;
        }

        /// <summary>Address shown in the field for the hub's current host (port only when it is not the default 8100).</summary>
        public static string HostText(TelemetryHub h) =>
            h == null ? "" : h.port == TelemetryHub.TcpStatePort ? h.host : h.host + ":" + h.port;

        /// <summary>Dropdown options and the address status follow the EN / FR switch.</summary>
        void Relabel()
        {
            if (sourceDropdown)
            {
                if (dropdownEnglish == null) dropdownEnglish = sourceDropdown.options.ConvertAll(o => o.text).ToArray();
                for (int i = 0; i < sourceDropdown.options.Count && i < dropdownEnglish.Length; i++)
                    sourceDropdown.options[i].text = LocalizationManager.Tr(dropdownEnglish[i]);
                sourceDropdown.RefreshShownValue();
            }
            shownHostStatus = null;
            nextRefresh = 0f;
        }

        void OnEnable()
        {
            LocalizationManager.LanguageChanged += Relabel;
            DraftHostChanged += OnDraftChanged;
            Relabel();
            if (simulatedButton) simulatedButton.onClick.AddListener(SelectSimulated);
            if (tcpButton) tcpButton.onClick.AddListener(SelectTcp);
            if (sourceDropdown) sourceDropdown.onValueChanged.AddListener(SelectIndex);
            if (hostField) hostField.onValueChanged.AddListener(OnFieldChanged);
            if (hub) { hub.SourceChanged += OnSourceChanged; hub.HostChanged += OnHostChanged; }
            // Opening the panel (or switching MR <-> VR) always shows the address entered on any panel.
            if (hostField) SetField(!string.IsNullOrEmpty(sharedDraftHost) ? sharedDraftHost : HostText(hub));
            nextRefresh = 0f;
        }

        void OnDisable()
        {
            LocalizationManager.LanguageChanged -= Relabel;
            DraftHostChanged -= OnDraftChanged;
            if (simulatedButton) simulatedButton.onClick.RemoveListener(SelectSimulated);
            if (tcpButton) tcpButton.onClick.RemoveListener(SelectTcp);
            if (sourceDropdown) sourceDropdown.onValueChanged.RemoveListener(SelectIndex);
            if (hostField) hostField.onValueChanged.RemoveListener(OnFieldChanged);
            if (hub) { hub.SourceChanged -= OnSourceChanged; hub.HostChanged -= OnHostChanged; }
        }

        void SetField(string text)
        {
            if (!hostField || hostField.text == text) return;
            syncing = true;
            hostField.SetTextWithoutNotify(text ?? "");
            syncing = false;
        }

        // Typed / keypad on this panel -> every other panel, before SET IP is pressed.
        void OnFieldChanged(string text)
        {
            if (syncing) return;
            sharedDraftHost = text;
            DraftHostChanged?.Invoke(text);
        }

        void OnDraftChanged(string text) => SetField(text);

        void OnHostChanged(string _)
        {
            sharedDraftHost = HostText(hub);
            SetField(sharedDraftHost);
            nextRefresh = 0f;
        }

        // ---- Public hooks for UI Buttons (OnClick) ----
        public void SelectSimulated() => Select(DataSource.SimulatedLocal);
        public void SelectTcp() => Select(DataSource.Tcp8100);
        public void SelectIndex(int i) => Select((DataSource)Mathf.Clamp(i, 0, 1));

        public void Select(DataSource source)
        {
            if (hub) hub.SwitchDataSource(source);
        }

        void OnSourceChanged(DataSource _) => nextRefresh = 0f;

        void Update()
        {
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 1f / refreshHz;
            Refresh();
        }

        void Refresh()
        {
            if (hostStatus && !string.IsNullOrEmpty(sharedStatusEnglish))
            {
                string s = LocalizationManager.Tr(sharedStatusEnglish);
                if (s != shownHostStatus) hostStatus.text = shownHostStatus = s;
            }
            if (!hub) { SetText(statusText, ref lastStatus, "No TelemetryHub"); return; }

            // Honest link state: data flowing / socket open but silent / not connected.
            string link;
            if (hub.ReceivingData) link = hub.IsNetworkSource ? $"<color={connectedColor}><b>CONNECTED (RECEIVING)</b></color>" : "<color=#38BDF8><b>SIM REPLAY</b></color>";
            else if (hub.LinkConnected) link = "<color=#EA8A0C><b>SOCKET OPEN (NO DATA)</b></color>";
            else link = hub.IsNetworkSource ? "<color=#E11D48><b>DISCONNECTED</b></color>" : "<color=#FFB000><b>WAITING</b></color>";
            string status = hub.SourceLabel + "  " + link;
            SetText(statusText, ref lastStatus, status);

            string detail;
            if (hub.ReceivingData) detail = $"{hub.PacketRateHz:0.0} Hz  |  {hub.GoodPackets} good, {hub.BadPackets} rejected";
            else if (hub.LinkConnected) detail = "Socket open - waiting for first frame";
            else if (hub.IsNetworkSource && !string.IsNullOrEmpty(hub.LinkError)) detail = "<color=#FF6A6A>" + hub.LinkError + "</color>";
            else detail = hub.IsNetworkSource ? "Retrying every 2 s" : "Built-in simulator / client replay";
            SetText(detailText, ref lastDetail, detail);

            Tint(simulatedButton, hub.source == DataSource.SimulatedLocal);
            Tint(tcpButton, hub.source == DataSource.Tcp8100);
            if (sourceDropdown && sourceDropdown.value != (int)hub.source) sourceDropdown.SetValueWithoutNotify((int)hub.source);
        }

        void Tint(Button b, bool active)
        {
            if (b && b.targetGraphic) b.targetGraphic.color = active ? activeColor : idleColor;
        }

        static void SetText(Text t, ref string cache, string value)
        {
            value = LocalizationManager.Tr(value);
            if (!t || cache == value) return;   // only touch the Text when it changes (no per-frame mesh rebuilds)
            cache = value;
            t.text = value;
        }
    }
}
