using UnityEngine;
using UnityEngine.UI;

namespace Eosat.MR
{
    /// <summary>
    /// Connection box on the tablet canvas. Hook the three buttons to SelectSimulated / SelectTcp /
    /// SelectWebSocket (done automatically if the Button fields are set). The status Text shows exactly
    /// which feed is active and appends a green CONNECTED when data is arriving or the socket is open.
    /// </summary>
    public class ConnectionUIManager : MonoBehaviour
    {
        public TelemetryHub hub;

        [Header("Source buttons (optional - auto-wired)")]
        public Button simulatedButton;
        public Button tcpButton;
        public Button webSocketButton;
        [Tooltip("Optional: one drop-down (0 SIM, 1 TCP 8100, 2 WS 8101) instead of the three buttons - used on the VR wrist iPad.")]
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
        public int maxHostLength = 48;      // wss://255.255.255.255:8101/some/path

        float nextRefresh;
        string lastStatus, lastDetail;

        void Start()
        {
            if (hostField && hub && string.IsNullOrEmpty(hostField.text)) hostField.text = hub.host;
        }

        // ---- On-screen keypad (each key's OnClick passes its own character) ----
        public void KeypadPress(string key)
        {
            if (!hostField || string.IsNullOrEmpty(key)) return;
            if (hostField.text.Length + key.Length > maxHostLength) return;
            hostField.text += key;
        }
        public void KeypadBackspace() { if (hostField && hostField.text.Length > 0) hostField.text = hostField.text.Substring(0, hostField.text.Length - 1); }
        public void KeypadClear() { if (hostField) hostField.text = ""; }
        public void UseLocalhost() { if (hostField) hostField.text = "127.0.0.1"; ApplyCustomHost(); }
        /// <summary>Client's ops server (live simulation over secure WebSocket), then switch to WS.</summary>
        public void UseOpsServer() { if (hostField) hostField.text = "wss://ops.cgo.live/VR"; ApplyCustomHost(); Select(DataSource.WebSocket8101); }

        /// <summary>"Set IP" button: point TCP + WebSocket (and the 8103 power / 8104 command links) at the typed address.</summary>
        public void ApplyCustomHost()
        {
            if (!hub || !hostField) return;
            bool ok = hub.SetCustomHost(hostField.text);
            hostStatusEnglish = ok
                ? $"<color={connectedColor}>Address set: {hub.host}</color>  (WS {hub.webSocketUri}, power {TelemetryHub.PowerPort}, commands {TelemetryHub.CommandPort}). Now press TCP or WS."
                : "<color=#FF6A6A>" + hub.LastHostError + "</color>";
            if (hostStatus) hostStatus.text = LocalizationManager.Tr(hostStatusEnglish);
            nextRefresh = 0f;
        }

        string hostStatusEnglish;
        string[] dropdownEnglish;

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
            if (hostStatus && !string.IsNullOrEmpty(hostStatusEnglish)) hostStatus.text = LocalizationManager.Tr(hostStatusEnglish);
            nextRefresh = 0f;
        }

        void OnEnable()
        {
            LocalizationManager.LanguageChanged += Relabel;
            Relabel();
            if (simulatedButton) simulatedButton.onClick.AddListener(SelectSimulated);
            if (tcpButton) tcpButton.onClick.AddListener(SelectTcp);
            if (webSocketButton) webSocketButton.onClick.AddListener(SelectWebSocket);
            if (sourceDropdown) sourceDropdown.onValueChanged.AddListener(SelectIndex);
            if (hub) hub.SourceChanged += OnSourceChanged;
            nextRefresh = 0f;
        }

        void OnDisable()
        {
            LocalizationManager.LanguageChanged -= Relabel;
            if (simulatedButton) simulatedButton.onClick.RemoveListener(SelectSimulated);
            if (tcpButton) tcpButton.onClick.RemoveListener(SelectTcp);
            if (webSocketButton) webSocketButton.onClick.RemoveListener(SelectWebSocket);
            if (sourceDropdown) sourceDropdown.onValueChanged.RemoveListener(SelectIndex);
            if (hub) hub.SourceChanged -= OnSourceChanged;
        }

        // ---- Public hooks for UI Buttons (OnClick) ----
        public void SelectSimulated() => Select(DataSource.SimulatedLocal);
        public void SelectTcp() => Select(DataSource.Tcp8100);
        public void SelectWebSocket() => Select(DataSource.WebSocket8101);
        public void SelectIndex(int i) => Select((DataSource)Mathf.Clamp(i, 0, 2));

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
            Tint(webSocketButton, hub.source == DataSource.WebSocket8101);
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
