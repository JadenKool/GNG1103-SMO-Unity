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

        [Header("Power meter (channel 2, above the antenna bar)")]
        [Tooltip("BATT 95%  +4.2 W CHG / POWER  NO STREAM")]
        public Text powerTitleText;
        [Tooltip("Image Type = Filled, Horizontal: battery state of charge, tinted green / amber / red.")]
        public Image powerSocFill;
        [Tooltip("GEN · USE · BUS · temperature, then wing power + LOAD SHED / string alerts.")]
        public Text powerDetailText;
        [Tooltip("Power older than this shows NO STREAM.")]
        public float powerStaleSeconds = 15f;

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
            UpdatePowerMeter();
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
                // Short provenance only (LIVE OPS / LIVE TCP / SIM REPLAY...): the file name / URL lives on the Data Table.
                sb.Append("<color=#9AA6B8>Source: ").Append(ShortSource(hub)).Append("</color>\n");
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
                sb.Append("Mode ").Append(Or(last.scMode)).Append("  AOCS ").Append(Or(last.aocsMode)).Append('\n');
            if (last.hasVelEci)
            {
                var rpy = EciMath.LvlhEulerDeg(last.posEciKm, last.velEciKmS, last.qx, last.qy, last.qz, last.qw);
                sb.Append("Roll ").Append(rpy.x.ToString("+0.0;-0.0")).Append("°   Pitch ").Append(rpy.y.ToString("+0.0;-0.0"))
                  .Append("°   Yaw ").Append(rpy.z.ToString("+0.0;-0.0")).Append("°\n");
            }
            // Deployables: one line (the antenna has its own bar below; power has its own meter).
            if (deploy && deploy.deployables) sb.Append("Panels: ").Append(deploy.PanelsStatus).Append('\n');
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

        // ---------------- Power meter ----------------
        float nextPower;
        void UpdatePowerMeter()
        {
            if ((!powerTitleText && !powerSocFill && !powerDetailText) || Time.unscaledTime < nextPower) return;
            nextPower = Time.unscaledTime + 0.5f;
            var p = hub ? hub.LatestPower : null;
            bool fresh = p != null && Time.time - p.receivedRealtime < powerStaleSeconds;
            if (powerTitleText) powerTitleText.text = LocalizationManager.Tr(PowerTitle(fresh ? p : null));
            if (powerDetailText) powerDetailText.text = LocalizationManager.Tr(PowerDetail(fresh ? p : null));
            if (powerSocFill)
            {
                float soc = fresh ? p.BatterySocPct : float.NaN;
                powerSocFill.fillAmount = float.IsNaN(soc) ? 0f : Mathf.Clamp01(soc / 100f);
                powerSocFill.color = SocColor(soc);
            }
        }

        public const string SocGood = "#34D399", SocLow = "#FBBF24", SocCritical = "#F87171", NoStream = "#6F7A8A";

        /// <summary>Battery health: &gt;= 50 % green, 25-49 % amber, &lt; 25 % red, unknown grey.</summary>
        public static string SocHex(float soc) => float.IsNaN(soc) ? NoStream : soc >= 50f ? SocGood : soc >= 25f ? SocLow : SocCritical;
        public static Color SocColor(float soc) => ColorUtility.TryParseHtmlString(SocHex(soc), out var c) ? c : Color.gray;

        /// <summary>"BATT 95%  +4.2 W CHG" (green when charging, amber / red when discharging) or "POWER  NO STREAM".</summary>
        public static string PowerTitle(PowerSample p)
        {
            if (p == null || float.IsNaN(p.BatterySocPct)) return $"<color={NoStream}><b>POWER  NO STREAM</b></color>";
            string col = p.BatteryCharging ? SocGood : p.BatterySocPct < 25f ? SocCritical : SocLow;
            string net = float.IsNaN(p.NetW) ? "" : "  " + p.NetW.ToString("+0.0;-0.0", Inv) + " W";
            return $"<color={col}><b>BATT {p.BatterySocPct.ToString("0", Inv)}%{net}{(p.BatteryCharging ? " CHG" : "")}</b></color>";
        }

        /// <summary>"GEN 61.8W · USE 38.2W · BUS 30.4V · 15°C" / "WINGS A 26.1W · B 26.1W" + LOAD SHED S{n} / STR A OFF badges.</summary>
        public static string PowerDetail(PowerSample p)
        {
            if (p == null) return $"<color={NoStream}>no power stream</color>";
            var s = new StringBuilder(160);
            s.Append("GEN ").Append(W(p.PowerGeneratedW)).Append(" · USE ").Append(W(p.PowerConsumedW))
             .Append(" · BUS ").Append(F(p.BusVoltage, "0.0")).Append("V · ").Append(F(p.TemperatureC, "0")).Append("°C\n");
            s.Append("WINGS A ").Append(W(p.WingPyPowerW)).Append(" · B ").Append(W(p.WingMyPowerW));
            if (p.LoadShedStage > 0) s.Append("  <color=#FF6A6A><b>LOAD SHED S").Append(p.LoadShedStage).Append("</b></color>");
            if (!p.StringAEnabled || !p.StringBEnabled)
                s.Append("  <color=#FFB000><b>STR ").Append(!p.StringAEnabled && !p.StringBEnabled ? "A+B" : !p.StringAEnabled ? "A" : "B").Append(" OFF</b></color>");
            return s.ToString();
        }

        /// <summary>LIVE OPS / LIVE TCP / SIM REPLAY / SYNTHETIC SIM / USER REPLAY (no 45-character file name).</summary>
        static string ShortSource(TelemetryHub h) => h.ActiveSourceLabel == "LOCAL SAMPLE REPLAY" ? "SIM REPLAY" : h.ActiveSourceLabel;

        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        static string W(float f) => float.IsNaN(f) ? "--W" : f.ToString("0.0", Inv) + "W";
        static string Or(string s) => string.IsNullOrEmpty(s) ? "--" : s;
        static string F(float f, string fmt) => float.IsNaN(f) ? "--" : f.ToString(fmt, Inv);
    }
}
