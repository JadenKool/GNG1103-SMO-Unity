using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace Eosat.MR
{
    public enum DeployCommand { PanelA, PanelB, PanelsAB, Antenna }
    /// <summary>Channel-3 request life cycle (ICD §7a). NotSent = the requests link was down.</summary>
    public enum RequestState { Pending, Sent, Declined, Expired, Rejected, NotSent }

    /// <summary>A deploy request waiting for the flight director, then for telemetry to show it happened.</summary>
    public class PendingCommand
    {
        public DeployCommand command;
        public float queuedAt;
        /// <summary>The request left on channel 3 (false = link down).</summary>
        public bool sent;
        /// <summary>MCS request id from request_ack ("R3"); null until acknowledged.</summary>
        public string id;
        public RequestState state;
        /// <summary>Flight director's note (DECLINED) or the rejection reason (REJECTED).</summary>
        public string note;
        /// <summary>Time a final answer (DECLINED / EXPIRED / REJECTED / not sent) arrived; -1 = still open.</summary>
        public float resolvedAt = -1f;
        public bool verified;
        public float verifiedAt;
        public string Request => SatelliteDeployControl.RequestName(command);
        public string Label => command switch
        {
            DeployCommand.PanelA => "DEPLOY PANEL A",
            DeployCommand.PanelB => "DEPLOY PANEL B",
            DeployCommand.PanelsAB => "DEPLOY PANELS A & B",
            _ => "DEPLOY ANTENNA"
        };
    }

    /// <summary>
    /// The satellite model's deployables follow telemetry ONLY. Deploy buttons do not move anything: they send an ICD §7a
    /// request on channel 3; the banner shows the flight director's answer. When telemetry shows the deployment has
    /// started (Panel A / B fraction rising, antenna DEPLOYED) the command is marked executed and the model follows.
    /// Also flags a panel stuck at a partial angle and a jammed antenna (blue replay markers via LogAnomaly).
    /// </summary>
    public class SatelliteDeployControl : MonoBehaviour
    {
        public DeployablesAnimator deployables;
        [Tooltip("Other models that must show the same state (e.g. the VR spacecraft). Driven together with the main one.")]
        public DeployablesAnimator[] mirrors = System.Array.Empty<DeployablesAnimator>();
        public TelemetryHub hub;
        [Tooltip("Follow the simulator's deploy states. Off = model holds its start state.")]
        public bool followTelemetry = true;
        public bool antennaStartsDeployed;
        public bool panelsStartDeployed;

        [Header("Stuck detection")]
        [Tooltip("A panel between 2 % and 98 % that has not moved for this long is reported STUCK.")]
        public float stuckAfterSeconds = 10f;
        [Tooltip("Executed commands stay on the banner this long.")]
        public float executedBannerSeconds = 6f;
        [Tooltip("DECLINED / REJECTED / EXPIRED / not-sent lines stay on the banner this long (time to read the note).")]
        public float resolvedBannerSeconds = 12f;

        public UnityEvent<bool> onAntennaStateChanged;
        public UnityEvent<bool> onPanelsStateChanged;

        public bool AntennaDeployed => deployables && deployables.Antenna == AntennaState.Deployed;
        public bool PanelsDeployed => deployables && deployables.Panels == PanelState.Deployed;
        public float AntennaProgress => deployables ? deployables.AntennaFraction : 0f;
        public float PanelsProgress => deployables ? deployables.PanelFraction : 0f;
        public bool PanelAStuck { get; private set; }
        public bool PanelBStuck { get; private set; }
        public IReadOnlyList<PendingCommand> Commands => commands;

        // Model state only. Queued / executed command status lives on the CommandQueueBanner (top of view / above the Earth),
        // never on the wrist iPad.
        public string AntennaStatus =>
            deployables && deployables.Antenna == AntennaState.Jammed ? "<color=#FF6A6A>JAMMED</color>" : AntennaDeployed ? "DEPLOYED" : "STOWED";
        public string PanelAStatus => PanelText(deployables ? deployables.WingPyFraction : 0f, PanelAStuck);
        public string PanelBStatus => PanelText(deployables ? deployables.WingMyFraction : 0f, PanelBStuck);
        /// <summary>Short form for the readouts: "A 90° · B 90°" (red STUCK when a wing stalls). Wings are fixed flaps 0-90° (ICD §6b).</summary>
        public string PanelsStatus => deployables && deployables.singlePanel ? Angle(deployables.WingPyFraction, PanelAStuck)
            : $"A {Angle(deployables ? deployables.WingPyFraction : 0f, PanelAStuck)} · B {Angle(deployables ? deployables.WingMyFraction : 0f, PanelBStuck)}";
        static string Angle(float f, bool stuck) => $"{Mathf.Clamp01(f) * 90f:0}°" + (stuck ? " <color=#FF6A6A>STUCK</color>" : "");

        /// <summary>Local preview: deploy buttons animate the model at once; nothing is sent, telemetry deploy states are ignored.</summary>
        public bool SimulationMode { get; private set; }

        readonly List<PendingCommand> commands = new List<PendingCommand>();
        float lastA = -1f, lastB = -1f, movedA, movedB;
        bool jamLogged;
        // Last deploy state from telemetry, restored when Simulation Mode is switched off.
        bool haveTlm, tlmHasWings;
        float tlmA, tlmB, simA, simB;
        PanelState tlmPanels = PanelState.Unknown;
        AntennaState tlmAntenna = AntennaState.Unknown;

        void Awake()
        {
            if (!deployables) deployables = GetComponentInChildren<DeployablesAnimator>();
            // Main model missing (e.g. renamed in the scene): drive the mirrors instead of silently doing nothing.
            if (!deployables && mirrors != null) deployables = System.Array.Find(mirrors, m => m);
            if (!deployables) Debug.LogWarning("[EOSAT] SatelliteDeployControl has no DeployablesAnimator - antenna / panels will not animate.", this);
        }

        // Apply the same telemetry to the main model and every mirror.
        void All(System.Action<DeployablesAnimator> act)
        {
            if (deployables) act(deployables);
            if (mirrors != null) foreach (var m in mirrors) if (m && m != deployables) act(m);
        }

        void OnEnable()
        {
            if (!hub) hub = FindAnyObjectByType<TelemetryHub>();   // unwired hub = deployables never follow the data
            if (hub) { hub.SampleReceived += OnSample; hub.RequestReplyReceived += OnReply; }
        }
        void OnDisable() { if (hub) { hub.SampleReceived -= OnSample; hub.RequestReplyReceived -= OnReply; } }

        void OnReply(RequestReply r) => ApplyReply(commands, r, Time.time);

        /// <summary>
        /// Flight director feedback (ICD §7a). request_ack gives the newest unacknowledged matching request its id;
        /// request_update (by id) = SENT / DECLINED + note / EXPIRED; request_rejected = REJECTED + reason.
        /// Returns the command it changed (null if none matched).
        /// </summary>
        public static PendingCommand ApplyReply(List<PendingCommand> list, RequestReply r, float now)
        {
            if (r == null) return null;
            PendingCommand NewestUnacked(bool anyRequest) =>
                list.FindLast(c => c.sent && c.id == null && c.state == RequestState.Pending && (anyRequest || c.Request == r.request));
            switch (r.type)
            {
                case "request_ack":
                {
                    var c = NewestUnacked(false);
                    if (c != null) c.id = r.id;
                    return c;
                }
                case "request_update":
                {
                    var c = list.FindLast(x => x.id != null && x.id == r.id);
                    if (c == null) return null;
                    switch ((r.state ?? "").ToUpperInvariant())
                    {
                        case "SENT": c.state = RequestState.Sent; c.note = r.note; break;
                        case "DECLINED": c.state = RequestState.Declined; c.note = r.note; c.resolvedAt = now; break;
                        case "EXPIRED": c.state = RequestState.Expired; c.resolvedAt = now; break;
                    }
                    return c;
                }
                case "request_rejected":
                {
                    var c = (string.IsNullOrEmpty(r.request) ? null : NewestUnacked(false)) ?? NewestUnacked(true);
                    if (c != null) { c.state = RequestState.Rejected; c.note = r.reason; c.resolvedAt = now; }
                    return c;
                }
            }
            return null;
        }

        void Start()
        {
            if (!deployables || (followTelemetry && hub)) return;
            All(d => d.SetTargets(
                panelsStartDeployed ? PanelState.Deployed : PanelState.Stowed,
                antennaStartsDeployed ? AntennaState.Deployed : AntennaState.Stowed));
        }

        void OnSample(TelemetrySample s)
        {
            if (!followTelemetry || !deployables) return;
            bool wasAntenna = AntennaDeployed, wasPanels = PanelsDeployed;

            haveTlm = true;
            if (s.antenna != AntennaState.Unknown) tlmAntenna = s.antenna;
            if (s.hasWings) { tlmHasWings = true; tlmA = s.wingPyFraction; tlmB = s.wingMyFraction; }
            else if (s.panels != PanelState.Unknown) { tlmHasWings = false; tlmPanels = s.panels; }
            if (!SimulationMode) ApplyTelemetryState();

            float a = s.hasWings ? s.wingPyFraction : s.panels == PanelState.Deployed ? 1f : 0f;
            float b = s.hasWings ? s.wingMyFraction : a;
            Verify(a, b, s.antenna);
            CheckStuck(a, ref lastA, ref movedA, PanelAStuck, v => PanelAStuck = v, "Panel A");
            CheckStuck(b, ref lastB, ref movedB, PanelBStuck, v => PanelBStuck = v, "Panel B");
            if (s.antenna == AntennaState.Jammed && !jamLogged) { jamLogged = true; hub.LogAnomaly("Antenna JAMMED (telemetry)"); }
            if (s.antenna != AntennaState.Jammed) jamLogged = false;

            if (AntennaDeployed != wasAntenna) onAntennaStateChanged?.Invoke(AntennaDeployed);
            if (PanelsDeployed != wasPanels) onPanelsStateChanged?.Invoke(PanelsDeployed);
        }

        void ApplyTelemetryState()
        {
            if (!haveTlm) return;
            if (tlmAntenna != AntennaState.Unknown) All(d => d.SetTargets(PanelState.Unknown, tlmAntenna));
            if (tlmHasWings) All(d => d.SetWingFractions(tlmA, tlmB));
            else if (tlmPanels != PanelState.Unknown) All(d => d.SetTargets(tlmPanels, AntennaState.Unknown));
        }

        /// <summary>Simulation Mode on: model starts stowed and the deploy buttons preview locally. Off: back to telemetry.</summary>
        public void SetSimulationMode(bool on)
        {
            if (on == SimulationMode) return;
            SimulationMode = on;
            if (on) { simA = simB = 0f; All(d => { d.SetWingFractions(0f, 0f); d.SetTargets(PanelState.Unknown, AntennaState.Stowed); }); }
            else if (haveTlm) ApplyTelemetryState();
            else Start();
        }
        public void ToggleSimulationMode() => SetSimulationMode(!SimulationMode);

        void Preview(DeployCommand command)
        {
            if (command == DeployCommand.Antenna) { All(d => d.SetTargets(PanelState.Unknown, AntennaState.Deployed)); return; }
            if (command != DeployCommand.PanelB) simA = 1f;
            if (command != DeployCommand.PanelA) simB = 1f;
            All(d => d.SetWingFractions(simA, simB));
        }

        void Verify(float a, float b, AntennaState antenna)
        {
            const float started = 0.02f;
            foreach (var c in commands)
            {
                if (c.verified) continue;
                bool done = c.command switch
                {
                    DeployCommand.PanelA => a > started,
                    DeployCommand.PanelB => b > started,
                    DeployCommand.PanelsAB => a > started && b > started,
                    _ => antenna == AntennaState.Deployed
                };
                if (done) { c.verified = true; c.verifiedAt = Time.time; }
            }
        }

        void CheckStuck(float f, ref float last, ref float movedAt, bool stuck, System.Action<bool> set, string name)
        {
            if (last < 0f || Mathf.Abs(f - last) > 0.005f) { last = f; movedAt = Time.time; }
            bool now = f > 0.02f && f < 0.98f && Time.time - movedAt > stuckAfterSeconds;
            if (now && !stuck) hub.LogAnomaly($"{name} STUCK at {f * 90f:0}° ({f * 100f:0}%)");
            set(now);
        }

        void Update()
        {
            commands.RemoveAll(c => (c.verified && Time.time - c.verifiedAt > executedBannerSeconds)
                                    || (!c.verified && c.resolvedAt >= 0f && Time.time - c.resolvedAt > resolvedBannerSeconds));
        }

        // ---------------- Commands (UI buttons) ----------------
        public void DeployPanelA() => Request(DeployCommand.PanelA);
        public void DeployPanelB() => Request(DeployCommand.PanelB);
        public void DeployPanelsAB() => Request(DeployCommand.PanelsAB);
        public void DeployAntenna() => Request(DeployCommand.Antenna);

        /// <summary>ICD §7a request names. Panel A = wing_py (the headset's +Y wing), Panel B = wing_my.</summary>
        public static string RequestName(DeployCommand command) => command switch
        {
            DeployCommand.PanelA => "deploy_wing_py",
            DeployCommand.PanelB => "deploy_wing_my",
            DeployCommand.PanelsAB => "deploy_both_wings",
            _ => "deploy_antenna"
        };

        /// <summary>Ask the flight director (channel 3). The 3D model does not change here.</summary>
        public void Request(DeployCommand command)
        {
            if (SimulationMode) { Preview(command); return; }                         // local preview: nothing sent
            // Already open (pending / sent, not yet seen in telemetry): don't ask twice. Declined / rejected / expired may ask again.
            if (commands.Exists(c => c.command == command && !c.verified && (c.state == RequestState.Pending || c.state == RequestState.Sent))) return;
            var p = new PendingCommand { command = command, queuedAt = Time.time };
            p.sent = hub && hub.SendRequest(RequestName(command));
            p.state = p.sent ? RequestState.Pending : RequestState.NotSent;
            if (!p.sent) p.resolvedAt = Time.time;
            commands.Add(p);
        }

        // Older toggle API (tablet toggles): "on" requests the deployment; springs cannot be re-stowed, so "off" does nothing.
        public void SetAntennaDeployed(bool deployed) { if (deployed && !AntennaDeployed) DeployAntenna(); }
        public void SetPanelsDeployed(bool deployed) { if (deployed && !PanelsDeployed) DeployPanelsAB(); }
        public void ToggleAntenna() => SetAntennaDeployed(!AntennaDeployed);
        public void TogglePanels() => SetPanelsDeployed(!PanelsDeployed);

        static string PanelText(float f, bool stuck) =>
            f >= 0.999f ? "DEPLOYED 90°" :
            f <= 0.001f ? "STOWED" :
            (stuck ? "<color=#FF6A6A>STUCK</color> " : "DEPLOYING ") + $"{f * 90f:0}° ({f * 100f:0}%)";

        /// <summary>Human-readable state, e.g. "DEPLOYING 45%".</summary>
        public static string Describe(bool target, float progress) =>
            progress >= 0.999f ? "DEPLOYED" :
            progress <= 0.001f ? "STOWED" :
            $"{(target ? "DEPLOYING" : "STOWING")} {progress * 100f:0}%";
    }
}
