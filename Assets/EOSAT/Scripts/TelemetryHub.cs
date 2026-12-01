using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Eosat
{
    /// <summary>Where telemetry comes from: local simulation or raw TCP (8100 / 8102 / 8104). The old WebSocket value 2 maps to TCP.</summary>
    public enum DataSource { SimulatedLocal = 0, Tcp8100 = 1 }
    public enum DataState { Waiting, Live, Delayed, Ghost, Lost }
    /// <summary>
    /// The ONE freshness state every screen shows (wall-display parity). Network data younger than 2 s = LIVE;
    /// local sample / synthetic playback is never LIVE (SIM REPLAY); 2-5 s DELAYED; 5-60 s PREDICTED; 60 s+ SIGNAL LOST.
    /// </summary>
    public enum DisplayState { Waiting, Live, SimReplay, UserReplay, Delayed, Predicted, SignalLost }
    public enum LogKind { Sample, Power, Reject, Gap, Command, CommandReply, Anomaly }

    /// <summary>A background network feed that hands complete JSON strings to the main thread.</summary>
    public interface ITelemetryClient
    {
        bool Connected { get; }
        string LastError { get; }
        string Label { get; }
        void Start();
        void Disconnect();
        bool TryDequeue(out string json);
        /// <summary>Sends one JSON message (status heartbeat, channel-3 request). False if the link is not open; never throws.</summary>
        bool Send(string json);
    }

    /// <summary>Channel-3 reply from the MCS (smo-vr/1 §7a): request_ack / request_update / request_rejected.</summary>
    [Serializable]
    public class RequestReply
    {
        public string type, id, request, state, note, reason;
        public bool duplicate;
    }

    /// <summary>One entry of the session log that Replay Mode scrubs through.</summary>
    public class LogEntry
    {
        public float t;                 // Time.time when it happened
        public LogKind kind;
        public TelemetrySample sample;  // kind == Sample
        public PowerSample power;       // kind == Power
        public string text;             // reject reason, command, anomaly...
        /// <summary>Shown as a blue marker on the replay timeline.</summary>
        public bool IsError => kind == LogKind.Reject || kind == LogKind.Gap || kind == LogKind.Anomaly;
    }

    /// <summary>
    /// Single entry point for telemetry and traffic controller for the three ICD Issue 2 channels (smo-vr/1), raw TCP only:
    ///   1 state 8100   ·   2 state+power 8102   ·   3 requests 8104   (all on the same host)
    /// Channel 2 frames carry the full state AND a power block: Submit() takes power from any state frame that has one,
    /// SubmitPower() only reads the power block (no second state pass). Channel 3: deploy requests that the flight
    /// director sends or declines. A §7 status heartbeat (1 Hz) shows this headset on the instructor console.
    /// SimulatedLocal = SimulatedSpacecraft / SampleReplayFeed call Submit() themselves (they check `source`).
    /// No startup buffer: the scene boots live. At most 7 s of frames are kept for smoothing; SpacecraftController
    /// extrapolates between packets at frame rate, so the model never trails the feed by more than that.
    /// Catch system: dropouts / a slow feed set Degraded (screens dim) while propagation continues.
    /// </summary>
    public class TelemetryHub : MonoBehaviour
    {
        public const float MaxBufferSeconds = 7f;
        public const int TcpStatePort = 8100, TcpPowerPort = 8102, TcpRequestPort = 8104;
        /// <summary>Freshness thresholds shared by every panel (seconds since the last valid packet).</summary>
        public const float DelayedAfterSeconds = 2f, PredictedAfterSeconds = 5f, SignalLostAfterSeconds = 60f;

        [Tooltip("Active source at start. Switch at runtime with SwitchDataSource().")]
        public DataSource source = DataSource.SimulatedLocal;

        [Header("TCP feed")]
        public string host = "127.0.0.1";
        [Tooltip("Main TCP stream: 8100 (state) or 8102 (state + power). Power uses TCP 8102 and requests TCP 8104 on the same host.")]
        public int port = TcpStatePort;

        [Header("Instructor console (ICD §7 / §7a)")]
        [Tooltip("Team id sent with every request and status line (shown on the instructor console).")]
        public string teamId = "T13";
        [Tooltip("Send a 1 Hz status line while connected so the console shows this headset as VR OK.")]
        public bool sendStatusHeartbeat = true;

        [Header("Parsing")]
        [Tooltip("Legacy flat format only: true if q arrives as [w, x, y, z]; false for [x, y, z, w]. " +
                 "The client's smo-vr/1 format is always [x, y, z, w] and is detected automatically.")]
        public bool quaternionScalarFirst = true;
        [Tooltip("Most queued messages handled per frame (stops a backlog from causing a hitch).")]
        public int maxMessagesPerFrame = 100;
        [Tooltip("No sample for this long = not receiving. Forced to PredictedAfterSeconds (5 s) so every panel agrees.")]
        public float staleAfterSeconds = PredictedAfterSeconds;

        [Header("Buffer (7 s maximum)")]
        [Range(1f, MaxBufferSeconds)]
        [Tooltip("Rolling cache of received frames used for smoothing. Hard cap 7 s.")]
        public float historySeconds = MaxBufferSeconds;

        [Header("Catch system (dims the screens for comfort)")]
        public float minRateHz = 1f;
        [Tooltip("Jitter allowance on minRateHz: a nominal 1 Hz feed measures 0.95-1.0 Hz over 20 s.")]
        [Range(0f, 0.5f)] public float rateTolerance = 0.15f;
        public float dropoutWindowSeconds = 20f;
        [Range(0f, 1f)] public float maxDropoutFraction = 0.6f;
        [Tooltip("Gap that trips the catch system. Forced to PredictedAfterSeconds (5 s) so the dim starts with PREDICTED.")]
        public float maxGapSeconds = PredictedAfterSeconds;
        [Tooltip("Seconds of healthy feed before the screens brighten again (no flicker).")]
        public float recoverSeconds = 3f;

        [Header("Session log (Replay Mode)")]
        public int maxLogEntries = 20000;

        public event Action<TelemetrySample> SampleReceived;
        public event Action<PowerSample> PowerReceived;
        public event Action<DataSource> SourceChanged;
        /// <summary>Raised once when the catch system trips (screens dim, propagation continues).</summary>
        public event Action DataLost;
        /// <summary>Raised when the feed has been healthy again for recoverSeconds.</summary>
        public event Action DataRestored;
        /// <summary>Raised after SetCustomHost changed the address.</summary>
        public event Action<string> HostChanged;
        /// <summary>Replay jumped / live resumed: followers must snap to the next sample instead of gliding.</summary>
        public event Action Resynced;
        /// <summary>New source or new address: the old session (log, buffer, trails, orbit rates) is gone; wait for the new first frame.</summary>
        public event Action SessionReset;
        /// <summary>Channel-3 reply (request_ack / request_update / request_rejected) from the flight director's MCS.</summary>
        public event Action<RequestReply> RequestReplyReceived;

        /// <summary>Frames received in the last historySeconds (max 7 s), oldest first.</summary>
        public IReadOnlyCollection<TelemetrySample> History => history;
        public IReadOnlyList<LogEntry> SessionLog => log;
        /// <summary>Antenna deployment 0-100 % from the feed (its fraction if sent, else 0 / 100 from the state); -1 = unknown.</summary>
        public float AntennaPercent { get; private set; } = -1f;
        public PowerSample LatestPower { get; private set; }
        public TelemetrySample LatestLive { get; private set; }

        /// <summary>True once any sample has ever arrived (so "lost" is not shown before the first connection).</summary>
        public bool HasEverReceived { get; private set; }
        /// <summary>Data was flowing and has stopped for 5 s+: the spacecraft is being shown from prediction.</summary>
        public bool PredictionMode => HasEverReceived && !ReceivingData && !ReplayMode;

        // ---------------- One status for every screen ----------------
        /// <summary>LIVE / SIM REPLAY / REPLAY / DELAYED / PREDICTED / SIGNAL LOST / WAITING - same thresholds everywhere.</summary>
        public DisplayState Display
        {
            get
            {
                if (ReplayMode) return DisplayState.UserReplay;
                if (!HasEverReceived) return DisplayState.Waiting;
                float age = SecondsSinceData;
                if (age < DelayedAfterSeconds) return IsNetworkSource ? DisplayState.Live : DisplayState.SimReplay;
                if (age < PredictedAfterSeconds) return DisplayState.Delayed;
                if (age < SignalLostAfterSeconds) return DisplayState.Predicted;
                return DisplayState.SignalLost;
            }
        }

        /// <summary>Bold status pill text (English; pass through LocalizationManager.Tr), e.g. "▲ DELAYED (+3.2 s)".</summary>
        public string DisplayLabel
        {
            get
            {
                float age = SecondsSinceData;
                switch (Display)
                {
                    case DisplayState.Live: return "● LIVE";
                    case DisplayState.SimReplay: return "● SIM REPLAY";
                    case DisplayState.UserReplay: return "◄ REPLAY";
                    case DisplayState.Delayed: return $"▲ DELAYED (+{age.ToString("0.0", CultureInfo.InvariantCulture)} s)";
                    case DisplayState.Predicted: return $"◊ PREDICTED (+{age:0} s)";
                    case DisplayState.SignalLost: return $"× SIGNAL LOST (+{(int)(age / 60f)}m {(int)(age % 60f)}s)";
                    default: return "WAITING FOR DATA";
                }
            }
        }

        /// <summary>Colour of the status pill (control-room wall palette).</summary>
        public string DisplayColorHex => DisplayColor(Display);
        public static string DisplayColor(DisplayState s) => s switch
        {
            DisplayState.Live => "#16A34A",
            DisplayState.SimReplay => "#38BDF8",
            DisplayState.UserReplay => "#EA8A0C",
            DisplayState.Delayed => "#EA8A0C",
            DisplayState.Predicted => "#7C5CF0",
            DisplayState.SignalLost => "#E11D48",
            _ => "#9AA6B8"
        };
        public static Color DisplayUnityColor(DisplayState s) => ColorUtility.TryParseHtmlString(DisplayColor(s), out var c) ? c : Color.gray;

        /// <summary>Data provenance headline: LIVE TCP / LOCAL SAMPLE REPLAY / SYNTHETIC SIM / USER REPLAY.</summary>
        public string ActiveSourceLabel
        {
            get
            {
                if (ReplayMode) return "USER REPLAY";
                switch (source)
                {
                    case DataSource.Tcp8100: return "LIVE TCP";
                    default: return replayFeed && replayFeed.Loaded && replayFeed.isActiveAndEnabled ? "LOCAL SAMPLE REPLAY" : "SYNTHETIC SIM";
                }
            }
        }

        /// <summary>Exact endpoint / file behind the data, e.g. "127.0.0.1:8100", "sample_vr_power.ndjson (×30)".</summary>
        public string ActiveEndpointDetail
        {
            get
            {
                if (ReplayMode) return "session log";
                switch (source)
                {
                    case DataSource.Tcp8100: return $"{host}:{port}" + (string.IsNullOrEmpty(HelloSource) ? "" : "  ·  " + HelloSource);
                    default:
                        return replayFeed && replayFeed.Loaded && replayFeed.isActiveAndEnabled
                            ? $"{replayFeed.fileName} (×{replayFeed.speed:0})" : "SimulatedSpacecraft (built-in)";
                }
            }
        }

        /// <summary>"source" / "schema" from the feed's hello frame (empty until one arrives).</summary>
        public string HelloSource { get; private set; } = "";
        public string HelloSchema { get; private set; } = "";
        /// <summary>sim_time (UTC, Unix seconds) and met_s of the last packet actually received; -1 = none.</summary>
        public double LastSampleUnix { get; private set; } = -1;
        public double LastSampleMet { get; private set; } = -1;
        public string LastDataUtc => LastSampleUnix > 0 ? FormatUtc(LastSampleUnix) : "--:--:-- UTC";
        public static string FormatUtc(double unix) =>
            DateTimeOffset.FromUnixTimeMilliseconds((long)(unix * 1000.0)).UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " UTC";
        public static string FormatMet(double met)
        {
            if (met < 0) return "T+--:--:--";
            var ts = TimeSpan.FromSeconds(met);
            return $"T+{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}";
        }

        SampleReplayFeed replayFeed;
        /// <summary>Seconds since the last valid sample (0 before the first one).</summary>
        public float SecondsSinceData => HasEverReceived ? Mathf.Max(0f, Time.time - LastSampleRealtime) : 0f;

        /// <summary>Catch system tripped: rate below minRateHz, &gt;60 % dropouts in 20 s, or &gt;7 s without data.</summary>
        public bool Degraded { get; private set; }
        public string DegradedReason { get; private set; }
        /// <summary>Share of the last 20 one-second slots with no packet.</summary>
        public float DropoutFraction { get; private set; }

        /// <summary>Data states from the Deliverable D/E design: LIVE &lt; 2 s, DELAYED 2-5 s, GHOST &gt; 5 s, LOST &gt; 60 s.</summary>
        public DataState State
        {
            get
            {
                if (!HasEverReceived) return DataState.Waiting;
                float s = SecondsSinceData;
                return s < 2f ? DataState.Live : s <= 5f ? DataState.Delayed : s <= 60f ? DataState.Ghost : DataState.Lost;
            }
        }
        /// <summary>Why the last SetCustomHost call was refused (null if it was accepted).</summary>
        public string LastHostError { get; private set; }

        public int GoodPackets { get; private set; }
        public int BadPackets { get; private set; }
        public int IgnoredPackets { get; private set; }
        public int DuplicatePackets { get; private set; }
        public int PowerPackets { get; private set; }
        public string LastRejectReason { get; private set; }
        public float LastRejectRealtime { get; private set; } = -100f;
        public float LastSampleRealtime { get; private set; } = -100f;
        /// <summary>Packets per second over the catch window (up to 20 s).</summary>
        public float PacketRateHz { get; private set; }

        /// <summary>TCP socket is open. Always false for SimulatedLocal.</summary>
        public bool LinkConnected => client != null && client.Connected;
        public string LinkError => client?.LastError;
        public bool PowerLinkConnected => powerClient != null && powerClient.Connected;
        public bool CommandLinkConnected => commandClient != null && commandClient.Connected;
        /// <summary>Valid samples arrived within the last 5 s (PredictedAfterSeconds).</summary>
        public bool ReceivingData => Time.time - LastSampleRealtime < PredictedAfterSeconds;
        public bool IsNetworkSource => source != DataSource.SimulatedLocal;
        public bool ReplayMode { get; private set; }

        // Older names kept so existing scripts compile unchanged.
        public bool TcpConnected => LinkConnected;
        public string TcpError => LinkError;

        /// <summary>Exactly what is active, e.g. "TCP: 127.0.0.1:8100" or "Simulated (local)".</summary>
        public string SourceLabel => source == DataSource.Tcp8100 ? $"TCP: {host}:{port}" : "Simulated (local)";

        ITelemetryClient client, powerClient, commandClient;
        readonly Queue<TelemetrySample> history = new Queue<TelemetrySample>();
        readonly List<LogEntry> log = new List<LogEntry>();
        readonly Queue<float> stamps = new Queue<float>();
        bool[] slots = new bool[20];
        float windowStart = -1f, healthySince = -1f, lastGoodRealtime = -100f;
        long lastSeq = -1;
        bool lastParseOk;
        float nextStatus, fps = 60f;

        void Awake()
        {
            replayFeed = GetComponent<SampleReplayFeed>();
            if ((int)source > (int)DataSource.Tcp8100) source = DataSource.Tcp8100;   // old scenes saved WebSocket (2)
            staleAfterSeconds = PredictedAfterSeconds;      // older scenes serialized 3 s / 7 s: one rule for every panel
            maxGapSeconds = PredictedAfterSeconds;
        }

        void OnEnable() => StartClient();
        void OnDisable() => StopClient();
        void OnApplicationQuit() => StopClient();
        void OnValidate() => historySeconds = Mathf.Clamp(historySeconds, 1f, MaxBufferSeconds);

        /// <summary>
        /// Safely disconnects the current network clients (if any), resets per-feed state and starts the new source.
        /// Simulated feeds pause/resume by themselves because they check `source` before every Submit.
        /// </summary>
        public void SwitchDataSource(DataSource newSource)
        {
            if (newSource == source && (newSource == DataSource.SimulatedLocal || client != null)) return;
            StopClient();
            source = newSource;
            ResetFeedState();
            ClearSession();
            if (isActiveAndEnabled) StartClient();
            Debug.Log("[EOSAT] Telemetry source -> " + SourceLabel);
            SourceChanged?.Invoke(newSource);
            Resynced?.Invoke();      // followers snap to the new feed's first frame (no 3 s glide across the orbit)
        }

        /// <summary>
        /// New feed = new session: leave Replay, forget every logged / buffered frame of the old one, so Replay, the
        /// trails and the Earth clock never mix two epochs (e.g. the 2026-08-20 sample file with a live TCP feed).
        /// </summary>
        void ClearSession()
        {
            ReplayMode = false;
            log.Clear(); history.Clear();
            LatestLive = null; LatestPower = null;
            HasEverReceived = false;
            LastSampleUnix = -1; LastSampleMet = -1;
            AntennaPercent = -1f;
            SessionReset?.Invoke();
        }

        /// <summary>For UI events that pass an int (Dropdown etc.).</summary>
        public void SwitchDataSource(int newSource) => SwitchDataSource((DataSource)Mathf.Clamp(newSource, 0, 1));

        /// <summary>
        /// Point all three TCP channels at another simulator. Accepts "192.168.1.20", "192.168.1.20:8100" / ":8102" or
        /// "tcp://host". A network source reconnects straight away; a different address also starts a fresh session.
        /// Returns false (see LastHostError) for bad input.
        /// </summary>
        public bool SetCustomHost(string address)
        {
            LastHostError = null;
            if (!TryParseAddress(address, out string newHost, out int tcpPort, out string error))
            { LastHostError = error; return false; }
            bool changed = newHost != host || (tcpPort > 0 && tcpPort != port);
            host = newHost;
            if (tcpPort > 0) port = tcpPort;

            if (IsNetworkSource)
            {
                StopClient();
                ResetFeedState();
                if (changed) ClearSession();
                if (isActiveAndEnabled) StartClient();
            }
            Debug.Log("[EOSAT] Telemetry host -> " + host + " (" + SourceLabel + ")");
            HostChanged?.Invoke(host);
            if (IsNetworkSource && changed) Resynced?.Invoke();
            return true;
        }

        /// <summary>Pure parser behind SetCustomHost (tested by EosatParserTest). tcpPort = 8100 / 8102 when given, else -1.</summary>
        public static bool TryParseAddress(string address, out string host, out int tcpPort, out string error)
        {
            host = null; tcpPort = -1; error = null;
            address = (address ?? "").Trim();
            if (address.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) || address.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            { error = "TCP only: type an IP such as 192.168.1.20"; return false; }
            if (address.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase)) address = address.Substring(6);
            int slash = address.IndexOf('/');
            if (slash >= 0) address = address.Substring(0, slash);     // a path means nothing to raw TCP

            string newHost = address; int newPort = -1;
            int colon = address.LastIndexOf(':');
            if (colon > 0)
            {
                newHost = address.Substring(0, colon);
                if (!int.TryParse(address.Substring(colon + 1), out newPort)) { error = "Port must be a number"; return false; }
                if (newPort != TcpStatePort && newPort != TcpPowerPort) { error = "Port must be 8100 or 8102 (TCP)"; return false; }
            }
            if (newHost.Length == 0) { error = "Type an IP address first"; return false; }
            if (Uri.CheckHostName(newHost) == UriHostNameType.Unknown) { error = "Not a valid IP address or host name"; return false; }
            // Four dot-separated numbers must each be 0-255 (Uri accepts things like "300.1.1.1" as a DNS name).
            var parts = newHost.Split('.');
            if (parts.Length == 4 && Array.TrueForAll(parts, p => int.TryParse(p, out _)) && !Array.TrueForAll(parts, p => int.Parse(p) <= 255))
            { error = "Each IP number must be 0-255"; return false; }

            host = newHost;
            tcpPort = newPort;
            return true;
        }

        void StartClient()
        {
            if (client != null || source != DataSource.Tcp8100) return;   // SimulatedLocal: no client
            // Raw TCP on all three channels: state (8100 or 8102), power 8102, requests 8104.
            client = new TcpJsonClient(host, port);
            if (port != TcpPowerPort) powerClient = new TcpJsonClient(host, TcpPowerPort);   // main = 8102 already carries power
            commandClient = new TcpJsonClient(host, TcpRequestPort);
            client.Start();
            powerClient?.Start();
            commandClient?.Start();
        }

        void StopClient()
        {
            var c = client; var p = powerClient; var k = commandClient;
            client = null; powerClient = null; commandClient = null;   // Update() stops reading from them immediately
            c?.Disconnect(); p?.Disconnect(); k?.Disconnect();       // close sockets, end loops, clear queues
        }

        void ResetFeedState()
        {
            HelloSource = ""; HelloSchema = "";
            lastSeq = -1;           // a new feed restarts its seq counter; don't flag its first frame as a duplicate
            stamps.Clear();
            windowStart = -1f;
            PacketRateHz = 0f;
            LastSampleRealtime = -100f;
        }

        void Update()
        {
            int n = 0;
            while (client != null && n++ < maxMessagesPerFrame && client.TryDequeue(out var json)) Submit(json);
            n = 0;
            while (powerClient != null && n++ < maxMessagesPerFrame && powerClient.TryDequeue(out var json)) SubmitPower(json);
            n = 0;
            while (commandClient != null && n++ < maxMessagesPerFrame && commandClient.TryDequeue(out var json)) SubmitRequestReply(json);
            UpdateCatch(Time.time);
            Heartbeat();
        }

        // ---------------- §7 status heartbeat (client -> server, optional) ----------------
        void Heartbeat()
        {
            fps = Mathf.Lerp(fps, 1f / Mathf.Max(1e-4f, Time.unscaledDeltaTime), 0.05f);
            if (!sendStatusHeartbeat || !IsNetworkSource || !LinkConnected || Time.unscaledTime < nextStatus) return;
            nextStatus = Time.unscaledTime + 1f;
            bool fresh = HasEverReceived && SecondsSinceData < DelayedAfterSeconds;
            // RENDERING / DEPLOY_SHOWN: this app is drawing the scene and always shows the deployables from the feed.
            int word = StatusWord(ReceivingData, lastParseOk, true, fresh, true, fps);
            client.Send(StatusJson(teamId, word, lastSeq, fps));
        }

        /// <summary>ICD §7 status word: 1 RX_OK, 2 PARSE_OK, 4 RENDERING, 8 DATA_FRESH (&lt; 2 s), 16 DEPLOY_SHOWN, 32 FRAMERATE_OK (&gt;= 55 fps).</summary>
        public static int StatusWord(bool rx, bool parsed, bool rendering, bool fresh, bool deployShown, float fps) =>
            (rx ? 1 : 0) | (parsed ? 2 : 0) | (rendering ? 4 : 0) | (fresh ? 8 : 0) | (deployShown ? 16 : 0) | (fps >= 55f ? 32 : 0);

        /// <summary>One §7 status line; state OK when bits 0-3 are all set, else WARN.</summary>
        public static string StatusJson(string team, int word, long seqAck, float fps) =>
            $"{{\"type\":\"status\",\"team\":\"{Esc(team)}\",\"status_word\":{word},\"state\":\"{((word & 15) == 15 ? "OK" : "WARN")}\"," +
            $"\"seq_ack\":{Math.Max(0, seqAck)},\"fps\":{Mathf.RoundToInt(fps)}}}";

        static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        // ---------------- Catch system ----------------
        void UpdateCatch(float now)
        {
            while (stamps.Count > 0 && now - stamps.Peek() > dropoutWindowSeconds) stamps.Dequeue();
            float window = windowStart < 0f ? 0f : Mathf.Min(dropoutWindowSeconds, now - windowStart);
            PacketRateHz = window >= 1f ? stamps.Count / window : stamps.Count;

            int buckets = Mathf.Clamp(Mathf.FloorToInt(window), 1, Mathf.CeilToInt(dropoutWindowSeconds));
            if (slots.Length < buckets) slots = new bool[buckets];
            Array.Clear(slots, 0, slots.Length);
            foreach (float t in stamps) { int i = (int)(now - t); if (i < buckets) slots[i] = true; }
            int empty = 0;
            for (int i = 0; i < buckets; i++) if (!slots[i]) empty++;
            DropoutFraction = empty / (float)buckets;

            string reason = null;
            if (HasEverReceived && !ReplayMode)
            {
                float gap = now - lastGoodRealtime;     // survives a source switch, so a dead new source still trips it
                bool fullWindow = window >= dropoutWindowSeconds - 0.01f;
                if (gap > maxGapSeconds) reason = $"no telemetry for {gap:0} s";
                else if (fullWindow && DropoutFraction > maxDropoutFraction) reason = $"dropouts in {DropoutFraction * 100f:0}% of the last {dropoutWindowSeconds:0} s";
                else if (fullWindow && PacketRateHz < minRateHz * (1f - rateTolerance)) reason = $"feed at {PacketRateHz:0.00} Hz (below {minRateHz:0} Hz)";
            }

            if (reason != null)
            {
                healthySince = -1f;
                DegradedReason = reason;
                if (!Degraded)
                {
                    Degraded = true;
                    Log(LogKind.Gap, "Catch system: " + reason);
                    Debug.LogWarning("[EOSAT] Telemetry degraded - " + reason + " (" + SourceLabel + "); screens dimmed, propagating");
                    DataLost?.Invoke();
                }
            }
            else if (Degraded)
            {
                if (healthySince < 0f) healthySince = now;
                if (now - healthySince >= recoverSeconds)
                {
                    Degraded = false; DegradedReason = null;
                    Debug.Log("[EOSAT] Telemetry restored (" + SourceLabel + ")");
                    DataRestored?.Invoke();
                }
            }
        }

        // ---------------- Main stream ----------------
        /// <summary>Feed one raw JSON message into the pipeline.</summary>
        public void Submit(string json)
        {
            if (TelemetryParser.TryParse(json, quaternionScalarFirst, out var sample, out var error, out bool ignored))
            {
                // Same seq twice in a row = duplicate frame (the stub's --chaos mode sends these). Drop it.
                if (sample.seq >= 0 && sample.seq == lastSeq) { DuplicatePackets++; return; }
                lastSeq = sample.seq;
                float now = Time.time;
                sample.receivedRealtime = now;
                LastSampleRealtime = now;
                lastGoodRealtime = now;
                if (windowStart < 0f) windowStart = now;
                HasEverReceived = true;
                if (sample.hasTime) LastSampleUnix = sample.unixTime;
                if (sample.hasMet) LastSampleMet = sample.metSeconds;
                GoodPackets++;
                stamps.Enqueue(now);
                history.Enqueue(sample);
                while (history.Count > 0 && now - history.Peek().receivedRealtime > Mathf.Min(historySeconds, MaxBufferSeconds)) history.Dequeue();
                if (sample.hasAntennaFraction) AntennaPercent = sample.antennaFraction * 100f;
                else if (sample.antenna == AntennaState.Deployed) AntennaPercent = 100f;
                else if (sample.antenna == AntennaState.Stowed || sample.antenna == AntennaState.Jammed) AntennaPercent = 0f;
                LatestLive = sample;
                lastParseOk = true;
                AddLog(new LogEntry { t = now, kind = LogKind.Sample, sample = sample });
                if (!ReplayMode) SampleReceived?.Invoke(sample);
                // Channel-2 frame (live TCP 8102 or the local sample_vr_power.ndjson): power rides along with the state.
                if (json.IndexOf("\"power\"", StringComparison.Ordinal) >= 0 && PowerSample.TryParse(json, now, out var p, out _)) ApplyPower(p);
            }
            else if (ignored)
            {
                // Valid message with no state (e.g. smo-vr/1 "hello"): not an error.
                IgnoredPackets++;
                if (json.Contains("\"hello\""))
                {
                    try
                    {
                        var h = JsonUtility.FromJson<HelloJson>(json);
                        if (h != null) { HelloSource = h.source ?? ""; HelloSchema = h.schema ?? ""; }
                    }
                    catch { }
                    Debug.Log($"[EOSAT] Connected to simulator ({SourceLabel}): source '{HelloSource}', schema '{HelloSchema}'");
                }
            }
            else
            {
                BadPackets++;
                lastParseOk = false;
                LastRejectReason = error;
                LastRejectRealtime = Time.time;
                Log(LogKind.Reject, "Rejected frame: " + error);
                Debug.LogWarning("[EOSAT] Rejected telemetry: " + error);
            }
        }

        // ---------------- Channel 2: power (TCP 8102) ----------------
        /// <summary>
        /// A channel-2 message. Only the power block is used (the same state already arrives on channel 1, so it is not
        /// processed twice). hello / other message types are skipped without counting as rejected.
        /// </summary>
        public void SubmitPower(string json)
        {
            if (PowerSample.TryParse(json, Time.time, out var p, out var error)) { ApplyPower(p); return; }
            SmoEnvelope env = null;
            try { env = JsonUtility.FromJson<SmoEnvelope>(json); } catch { }
            if (env != null && !string.IsNullOrEmpty(env.type) && env.type != "state") return;   // hello etc.: not an error
            Log(LogKind.Reject, "Rejected power frame: " + error);
        }

        void ApplyPower(PowerSample p)
        {
            PowerPackets++;
            LatestPower = p;
            AddLog(new LogEntry { t = p.receivedRealtime, kind = LogKind.Power, power = p });
            if (!ReplayMode) PowerReceived?.Invoke(p);
        }

        // ---------------- Channel 3: deploy requests (TCP 8104) ----------------
        /// <summary>
        /// Asks the flight director for a deployment (ICD §7a): request = deploy_antenna / deploy_wing_py / deploy_wing_my /
        /// deploy_both_wings. Nothing in the scene changes here: the model only moves once telemetry shows the result.
        /// Returns false if the requests link is not open (local simulation, or the socket is down).
        /// </summary>
        public bool SendRequest(string request)
        {
            bool sent = commandClient != null && commandClient.Send(RequestJson(request, teamId));
            Log(LogKind.Command, $"{request} -> flight director " + (sent ? "(sent on ch.3)" : "(NOT sent: requests link down)"));
            return sent;
        }

        public static string RequestJson(string request, string team) =>
            $"{{\"type\":\"request\",\"request\":\"{Esc(request)}\",\"team\":\"{Esc(team)}\"}}";

        /// <summary>request_ack / request_update / request_rejected; false for hello and anything else.</summary>
        public static bool TryParseRequestReply(string json, out RequestReply reply)
        {
            reply = null;
            try { reply = JsonUtility.FromJson<RequestReply>(json); } catch { return false; }
            return reply != null && (reply.type == "request_ack" || reply.type == "request_update" || reply.type == "request_rejected");
        }

        void SubmitRequestReply(string json)
        {
            if (!TryParseRequestReply(json, out var r)) return;   // channel-3 hello, list replies...
            string detail = r.type == "request_rejected" ? "REJECTED: " + r.reason : r.state + (string.IsNullOrEmpty(r.note) ? "" : ": " + r.note);
            Log(LogKind.CommandReply, $"{r.request} {r.id} {detail}".Trim());
            RequestReplyReceived?.Invoke(r);
        }

        /// <summary>Anything the scene wants a blue replay marker for (stuck panel, jammed antenna...).</summary>
        public void LogAnomaly(string text) => Log(LogKind.Anomaly, text);

        void Log(LogKind kind, string text) => AddLog(new LogEntry { t = Time.time, kind = kind, text = text });

        void AddLog(LogEntry e)
        {
            log.Add(e);
            if (log.Count > maxLogEntries) log.RemoveRange(0, log.Count - maxLogEntries);
        }

        // ---------------- Replay Mode ----------------
        /// <summary>Replay on: live frames are still logged but no longer drive the scene. Off: snap back to live.</summary>
        public void SetReplayMode(bool on)
        {
            if (on == ReplayMode) return;
            ReplayMode = on;
            Resynced?.Invoke();
            if (!on && LatestLive != null) SampleReceived?.Invoke(LatestLive);
        }

        /// <summary>Replay: show a logged frame. jump = scrubbed (snap), false = normal playback (glide).</summary>
        public void EmitReplay(TelemetrySample s, bool jump)
        {
            if (!ReplayMode || s == null) return;
            if (jump) Resynced?.Invoke();
            SampleReceived?.Invoke(s);
        }

        public void EmitReplayPower(PowerSample p) { if (ReplayMode && p != null) PowerReceived?.Invoke(p); }

        /// <summary>The feed jumped (sample file looped / seeked): followers snap to the next sample instead of gliding.</summary>
        public void NotifyResync() => Resynced?.Invoke();

        [Serializable] class HelloJson { public string type; public string schema; public string source; }
    }
}
