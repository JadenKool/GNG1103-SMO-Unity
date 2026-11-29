using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace Eosat.MR
{
    /// <summary>
    /// Live satellite readout on the tablet: Alt, Vel, Sun/Eclipse, modes, ground contact.
    /// Reads TelemetryHub.SampleReceived only (no parsing of its own). VEL = distance between the
    /// last two positions / simulator time between them.
    /// </summary>
    public class TelemetryReadoutUI : MonoBehaviour
    {
        public TelemetryHub hub;
        [Tooltip("Eclipse fallback (when the feed sends no in_eclipse) and the displayed clock. MR screen = MR spacecraft, VR = VR spacecraft.")]
        public SpacecraftController spacecraft;
        public Text dataText;
        [Range(1f, 20f)] public float refreshHz = 5f;

        [Header("Antenna deployment bar (optional)")]
        [Tooltip("Image Type = Filled, Horizontal: fillAmount = antenna deployment.")]
        public Image antennaFill;
        public Text antennaText;
        [Tooltip("Used while the feed sends no antenna percentage: shows the animated deploy progress instead.")]
        public SatelliteDeployControl deploy;

        TelemetrySample last, prev;
        float velocityKmS = float.NaN;
        float nextRefresh;
        bool dirty = true;
        readonly StringBuilder sb = new StringBuilder(256);

        void OnEnable() { LocalizationManager.LanguageChanged += Relabel; if (hub) { hub.SampleReceived += OnSample; hub.SourceChanged += OnSourceChanged; } }
        void OnDisable() { LocalizationManager.LanguageChanged -= Relabel; if (hub) { hub.SampleReceived -= OnSample; hub.SourceChanged -= OnSourceChanged; } }
        void Relabel() { shownPct = -2f; dirty = true; nextRefresh = 0f; }

        void OnSourceChanged(DataSource _) { last = prev = null; velocityKmS = float.NaN; dirty = true; }

        void OnSample(TelemetrySample s)
        {
            prev = last;
            last = s;
            if (s.hasVelEci) velocityKmS = s.velEciKmS.magnitude;      // real speed from orbit.vel_eci_km_s
            else if (prev != null && prev.hasTime && s.hasTime)
            {
                double dt = s.unixTime - prev.unixTime;
                if (dt > 0.01 && dt < 600) velocityKmS = (float)((s.posEciKm - prev.posEciKm).magnitude / dt);
            }
            dirty = true;
        }

        void Update()
        {
            UpdateAntennaBar();
            // Refresh on new samples, and at least once a second so link / power status updates when data stops.
            if (!dataText || Time.unscaledTime < nextRefresh || (!dirty && Time.unscaledTime < nextRefresh + 1f)) return;
            nextRefresh = Time.unscaledTime + 1f / refreshHz;
            dirty = false;

            // ---- Status pill + time + source (same wording and colours as every other screen) ----
            sb.Clear();
            if (hub)
            {
                sb.Append("<color=").Append(hub.DisplayColorHex).Append("><b>").Append(hub.DisplayLabel).Append("</b></color>\n");
                double shownUnix = spacecraft && spacecraft.HasData ? spacecraft.DisplayUnix : hub.LastSampleUnix;
                sb.Append(shownUnix > 0 ? TelemetryHub.FormatUtc(shownUnix) : "--:--:-- UTC").Append("   ")
                  .Append(TelemetryHub.FormatMet(hub.LastSampleMet)).Append('\n');
                var st = hub.Display;
                if (st == DisplayState.Delayed || st == DisplayState.Predicted || st == DisplayState.SignalLost)
                    sb.Append("<color=#FFB000>Last data: ").Append(hub.LastDataUtc).Append("  (+").Append(hub.SecondsSinceData.ToString("0")).Append(" s ago)</color>\n");
                sb.Append("<color=#9AA6B8>Source: ").Append(hub.ActiveSourceLabel).Append("  ").Append(hub.ActiveEndpointDetail).Append("</color>\n");
            }
            if (last == null) { sb.Append("Waiting for telemetry..."); dataText.text = LocalizationManager.Tr(sb.ToString()); return; }

            // Glanceable only: no raw XYZ / quaternions on the live HUD (those live in the Replay panel).
            float earthR = last.earthRadiusKm > 0f ? last.earthRadiusKm : (float)EciMath.EarthRadiusKm;
            Vector2 ll = OrbitPredictor.LatLon(EciMath.EciToUnity(last.posEciKm), last.unixTime);
            bool eclipse = last.hasEclipse ? last.eclipse : spacecraft && spacecraft.InEclipse;
            sb.Append("LAT ").Append(ll.x.ToString("0.0")).Append("°  LON ").Append(ll.y.ToString("0.0")).Append("°   ")
              .Append(eclipse ? "<color=#8C8CFF><b>ECLIPSE</b></color>" : "<color=#FFD34D><b>SUNLIT</b></color>").Append('\n');
            sb.Append("ALT ").Append((last.posEciKm.magnitude - earthR).ToString("0")).Append(" km   VEL ")
              .Append(float.IsNaN(velocityKmS) ? "--" : velocityKmS.ToString("0.00")).Append(" km/s\n");
            if (last.scMode.Length > 0 || last.aocsMode.Length > 0)
                sb.Append("Mode ").Append(Or(last.scMode)).Append("   AOCS ").Append(Or(last.aocsMode)).Append("   ").Append(Or(last.pointing)).Append('\n');
            if (last.hasVelEci)
            {
                var rpy = EciMath.LvlhEulerDeg(last.posEciKm, last.velEciKmS, last.qx, last.qy, last.qz, last.qw);
                sb.Append("Roll ").Append(rpy.x.ToString("+0.0;-0.0")).Append("°   Pitch ").Append(rpy.y.ToString("+0.0;-0.0"))
                  .Append("°   Yaw ").Append(rpy.z.ToString("+0.0;-0.0")).Append("°\n");
            }
            if (deploy && deploy.deployables)
            {
                var d = deploy.deployables;
                if (d.singlePanel) sb.Append("SOLAR PANEL ").Append(deploy.PanelAStatus);
                else sb.Append("PANEL A ").Append(deploy.PanelAStatus).Append("   B ").Append(deploy.PanelBStatus);
                sb.Append("   ANT ").Append(deploy.AntennaStatus).Append('\n');
            }
            // Power (port 8103): never just disappears - says so when the stream is missing or stale.
            var p = hub ? hub.LatestPower : null;
            if (p != null && Time.time - p.receivedRealtime < 15f)
            {
                sb.Append("BATT ").Append(F(p.BatterySocPct, "0")).Append("%  ").Append(F(p.BatteryVoltage, "0.0")).Append(" V   BUS ")
                  .Append(F(p.BusVoltage, "0.0")).Append(" V   TEMP ").Append(F(p.TemperatureC, "0.0")).Append(" °C\n");
                sb.Append("GEN ").Append(F(p.PowerGeneratedW, "0.0")).Append(" W   USE ").Append(F(p.PowerConsumedW, "0.0")).Append(" W");
                string shed = p.LoadShed;
                if (!string.IsNullOrEmpty(shed) && shed != "0" && shed.ToLowerInvariant() != "false" && shed.ToLowerInvariant() != "none")
                    sb.Append("   <color=#FF6A6A><b>LOAD SHED</b></color>");
                sb.Append('\n');
            }
            else sb.Append("<color=#6F7A8A>POWER (8103): NO STREAM</color>\n");
            sb.Append("LINK ").Append(hub && hub.ReceivingData ? (hub.IsNetworkSource ? "<color=#39FF6A>LIVE</color>" : "<color=#38BDF8>SIM</color>") : "<color=#FFB000>NO DATA</color>")
              .Append(hub && hub.IsNetworkSource ? (hub.CommandLinkConnected ? "   CMD <color=#39FF6A>UP</color>" : "   CMD <color=#FF6A6A>DOWN</color>") : "");
            if (last.inContact) sb.Append("   <color=green>CONTACT</color> ").Append(Or(last.groundStation));
            dataText.text = LocalizationManager.Tr(sb.ToString());
        }

        float shownPct = -2f;
        void UpdateAntennaBar()
        {
            if (!antennaFill && !antennaText) return;
            // The half-wave dipole is binary: stowed or deployed (jammed shows red).
            bool jammed = deploy && deploy.deployables && deploy.deployables.Antenna == AntennaState.Jammed;
            float pct = deploy ? (deploy.AntennaDeployed ? 100f : 0f) : hub ? hub.AntennaPercent : -1f;
            if (jammed) pct = -3f;
            if (Mathf.Abs(pct - shownPct) < 0.5f) return;
            shownPct = pct;
            if (antennaFill) antennaFill.fillAmount = Mathf.Clamp01(pct / 100f);
            if (antennaText) antennaText.text = LocalizationManager.Tr(
                jammed ? "ANTENNA  <color=#FF6A6A>JAMMED</color>" : pct < 0f ? "ANTENNA  --" : pct >= 99f ? "ANTENNA  DEPLOYED" : "ANTENNA  STOWED");
        }

        static string Or(string s) => string.IsNullOrEmpty(s) ? "--" : s;
        static string F(float f, string fmt) => float.IsNaN(f) ? "--" : f.ToString(fmt);
    }
}
