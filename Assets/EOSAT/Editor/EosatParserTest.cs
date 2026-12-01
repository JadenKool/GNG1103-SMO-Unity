using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Eosat.EditorTools
{
    /// <summary>
    /// EOSAT > Test Parser With Client Sample File
    /// Runs every line of the client's sample_vr_frames.ndjson through TelemetryParser (no Play mode needed)
    /// and checks it against the expected values in the CSV.
    /// </summary>
    public static class EosatParserTest
    {
        const string DefaultPath = @"C:\Users\yinja\Downloads\GNG1103_F2026\GNG1103_F2026\sample_vr_frames.ndjson";

        /// <summary>Checks for the 8103 power flattener, address parsing, IP octet stepping, replay search and pass prediction.</summary>
        [MenuItem("EOSAT/Run Self-Tests")]
        public static void SelfTests()
        {
            int fails = 0;
            void Check(bool ok, string what) { if (!ok) { fails++; Debug.LogError("[EOSAT self-test] FAILED: " + what); } }

            // Channel 2 power block (ICD §5a): typed values; the -Y wing comes from wings.wing_py, never body_faces.py.
            const string pw = "{\"type\":\"state\",\"power\":{\"bus_voltage_v\":33.4,\"generated_w\":19.51,\"consumed_w\":20.0,\"net_w\":-0.49," +
                "\"wings\":{\"wing_py\":{\"current_a\":0.0,\"power_w\":0.0,\"deployed\":false},\"wing_my\":{\"current_a\":0.8,\"power_w\":26.1,\"deployed\":true},\"sada_angle_deg\":0.0}," +
                "\"body_faces\":{\"px\":{\"power_w\":1.75},\"mx\":{\"power_w\":0},\"py\":{\"power_w\":15.19},\"my\":{\"power_w\":0},\"pz\":{\"power_w\":0},\"mz\":{\"power_w\":2.57}}," +
                "\"strings\":{\"a\":{\"voltage_v\":32.4,\"current_a\":0.3,\"enabled\":true},\"b\":{\"voltage_v\":32.4,\"current_a\":0.3,\"enabled\":false}}," +
                "\"battery\":{\"soc_pct\":95.0,\"voltage_v\":33.4,\"current_a\":-0.015,\"charging\":false,\"temp_c\":6.0},\"load_shed_stage\":2}}";
            Check(PowerSample.TryParse(pw, 0f, out var p, out var perr), "power block parses (" + perr + ")");
            if (p != null)
            {
                Check(Mathf.Approximately(p.BatterySocPct, 95f) && Mathf.Approximately(p.BusVoltage, 33.4f) && Mathf.Approximately(p.TemperatureC, 6f), "SoC / bus / battery temp");
                Check(Mathf.Approximately(p.NetW, -0.49f) && !p.BatteryCharging, "net W / charging");
                Check(p.WingPyPowerW == 0f && Mathf.Approximately(p.WingMyPowerW, 26.1f), "WingPyPowerW from wings.wing_py (0), not body_faces.py (15.19)");
                Check(Mathf.Abs(p.BodyFacesPowerW - 19.51f) < 0.01f, "body faces summed (" + p.BodyFacesPowerW + ")");
                Check(p.StringAEnabled && !p.StringBEnabled && p.LoadShedStage == 2, "strings A on / B off, load shed stage 2");
                string title = Eosat.MR.TelemetryReadoutUI.PowerTitle(p), detail = Eosat.MR.TelemetryReadoutUI.PowerDetail(p);
                Check(title.Contains("BATT 95%") && title.Contains("-0.5 W") && title.Contains(Eosat.MR.TelemetryReadoutUI.SocLow), "power title: " + title);
                Check(detail.Contains("WINGS A 0.0W · B 26.1W") && detail.Contains("LOAD SHED S2") && detail.Contains("STR B OFF"), "power detail: " + detail);
                Check(Eosat.MR.FlightMapUI.BudgetsText(p).Contains("Load Shed Stage 2"), "Flight Map budgets: red Load Shed line");
            }
            Check(Eosat.MR.TelemetryReadoutUI.PowerTitle(null).Contains("POWER  NO STREAM"), "power title without a stream");
            Check(Eosat.MR.TelemetryReadoutUI.SocHex(50f) == "#34D399" && Eosat.MR.TelemetryReadoutUI.SocHex(25f) == "#FBBF24"
                  && Eosat.MR.TelemetryReadoutUI.SocHex(24.9f) == "#F87171", "SoC colours: >= 50 green, 25-49 amber, < 25 red");
            Check(!PowerSample.TryParse("{\"type\":\"state\",\"orbit\":{}}", 0f, out _, out _), "frame without a power block rejected");
            Check(!FlatJson.TryFlatten("{\"a\":", new System.Collections.Generic.Dictionary<string, string>(), out _), "truncated JSON rejected");

            // All 1134 channel-2 frames of the kit sample: typed values never NaN.
            {
                string file = Path.Combine(Application.streamingAssetsPath, SampleReplayFeed.PowerFile);
                int frames = 0, nan = 0;
                if (File.Exists(file))
                    foreach (string line in File.ReadLines(file))
                    {
                        if (!line.Contains("\"power\":{")) continue;   // the hello line only has "channel":"power"
                        if (!PowerSample.TryParse(line, 0f, out var f, out _)) { nan++; continue; }
                        frames++;
                        foreach (float v in new[] { f.BusVoltage, f.PowerGeneratedW, f.PowerConsumedW, f.NetW, f.WingPyPowerW, f.WingMyPowerW, f.BatterySocPct, f.BatteryVoltage, f.TemperatureC })
                            if (float.IsNaN(v)) { nan++; break; }
                    }
                Check(frames == 1134 && nan == 0, $"{SampleReplayFeed.PowerFile}: {frames} power frames (1134), {nan} with NaN / errors");
            }

            // met_s -> MET
            const string met = "{\"type\":\"state\",\"met_s\":3725,\"orbit\":{\"pos_eci_km\":[6871,0,0]},\"attitude\":{\"q_body_to_eci\":[0,0,0,1]}}";
            Check(TelemetryParser.TryParse(met, true, out var ms, out _) && ms.hasMet && Math.Abs(ms.metSeconds - 3725) < 1e-6, "met_s parsed");

            // Address field (TCP only): IP, IP:8100 / 8102, tcp://, stray path; WebSocket URLs and other ports refused.
            Check(TelemetryHub.TryParseAddress("192.168.1.20", out var h, out int tp, out _) && h == "192.168.1.20" && tp == -1, "plain IP accepted (default port kept)");
            Check(TelemetryHub.TryParseAddress("tcp://10.0.0.5:8102", out h, out tp, out _) && h == "10.0.0.5" && tp == 8102, "tcp://IP:8102 -> 8102");
            Check(TelemetryHub.TryParseAddress("8.232.20.196/vr", out h, out _, out _) && h == "8.232.20.196", "stray /path stripped");
            Check(!TelemetryHub.TryParseAddress("wss://ops.c2o.live/vr", out _, out _, out var wsErr) && wsErr.StartsWith("TCP only"), "wss:// refused (TCP only)");
            Check(!TelemetryHub.TryParseAddress("ws://10.0.0.5:8101/vr", out _, out _, out _), "ws:// refused (TCP only)");
            Check(!TelemetryHub.TryParseAddress("300.1.1.1", out _, out _, out _), "octet > 255 rejected");
            foreach (int okPort in new[] { 8100, 8102 })
                Check(TelemetryHub.TryParseAddress("10.0.0.5:" + okPort, out _, out tp, out var pe) && tp == okPort, $"port {okPort} accepted ({pe})");
            foreach (int badPort in new[] { 8101, 8103, 8104, 8105, 443, 9999 })
                Check(!TelemetryHub.TryParseAddress("10.0.0.5:" + badPort, out _, out _, out _), $"port {badPort} rejected as the main TCP stream");

            // Channel 3 (ICD §7a): request JSON, ack -> id, SENT, DECLINED note, rejected reason.
            Check(TelemetryHub.RequestJson("deploy_antenna", "T13") == "{\"type\":\"request\",\"request\":\"deploy_antenna\",\"team\":\"T13\"}", "request JSON");
            {
                var cmds = new System.Collections.Generic.List<Eosat.MR.PendingCommand>
                {
                    new Eosat.MR.PendingCommand { command = Eosat.MR.DeployCommand.Antenna, sent = true },
                    new Eosat.MR.PendingCommand { command = Eosat.MR.DeployCommand.PanelsAB, sent = true },
                };
                string[] replies =
                {
                    "{\"type\":\"request_ack\",\"schema\":\"smo-vr/1\",\"id\":\"R1\",\"request\":\"deploy_antenna\",\"state\":\"PENDING\"}",
                    "{\"type\":\"request_update\",\"schema\":\"smo-vr/1\",\"id\":\"R1\",\"request\":\"deploy_antenna\",\"team\":\"T13\",\"state\":\"SENT\",\"note\":\"\",\"tc_seq\":214}",
                    "{\"type\":\"request_ack\",\"schema\":\"smo-vr/1\",\"id\":\"R2\",\"request\":\"deploy_both_wings\",\"state\":\"PENDING\"}",
                    "{\"type\":\"request_update\",\"schema\":\"smo-vr/1\",\"id\":\"R2\",\"request\":\"deploy_both_wings\",\"team\":\"T13\",\"state\":\"DECLINED\",\"note\":\"not in contact; ask again in the next pass\",\"tc_seq\":null}",
                };
                foreach (var j in replies) { Check(TelemetryHub.TryParseRequestReply(j, out var rr), "reply parses: " + j); if (rr != null) Eosat.MR.SatelliteDeployControl.ApplyReply(cmds, rr, 1f); }
                Check(cmds[0].id == "R1" && cmds[0].state == Eosat.MR.RequestState.Sent, "R1 ack + SENT");
                Check(cmds[1].id == "R2" && cmds[1].state == Eosat.MR.RequestState.Declined && cmds[1].note.StartsWith("not in contact"), "R2 DECLINED with note");
                Check(Eosat.MR.CommandQueueBanner.Line(cmds[1], 2f).Contains("DECLINED (R2): not in contact"), "banner shows DECLINED: note");
                var rej = new System.Collections.Generic.List<Eosat.MR.PendingCommand> { new Eosat.MR.PendingCommand { command = Eosat.MR.DeployCommand.Antenna, sent = true } };
                Check(TelemetryHub.TryParseRequestReply("{\"type\":\"request_rejected\",\"request\":\"deploy_antenna\",\"reason\":\"one request every 2 s\"}", out var rj), "rejected parses");
                Eosat.MR.SatelliteDeployControl.ApplyReply(rej, rj, 1f);
                Check(rej[0].state == Eosat.MR.RequestState.Rejected && rej[0].note == "one request every 2 s", "REJECTED: reason");
                Check(!TelemetryHub.TryParseRequestReply("{\"type\":\"hello\",\"schema\":\"smo-vr/1\",\"channel\":\"requests\"}", out _), "channel-3 hello ignored");
            }
            // §7 status word: bits 1/2/4/8/16/32; OK only when bits 0-3 are all set.
            Check(TelemetryHub.StatusWord(true, true, true, true, true, 72f) == 63 && TelemetryHub.StatusWord(true, false, true, true, true, 30f) == 29, "status word bits");
            Check(TelemetryHub.StatusJson("T13", 63, 5, 72f).Contains("\"state\":\"OK\"") && TelemetryHub.StatusJson("T13", 29, 5, 30f).Contains("\"state\":\"WARN\""), "status OK / WARN");

            // Thumbstick octet stepping keeps the path.
            Check(Eosat.Meta.UiHoverNav.TrySplitIp("8.232.20.196/vr", out var oct, out var rest) && oct[3] == 196 && rest == "/vr", "IP split");
            Check(!Eosat.Meta.UiHoverNav.TrySplitIp("ops.c2o.live", out _, out _), "host name is not an IP");

            // Replay: binary search over the session log.
            var log = new System.Collections.Generic.List<LogEntry>();
            for (int i = 0; i < 10; i++) log.Add(new LogEntry { t = i, kind = LogKind.Sample });
            Check(Eosat.MR.ReplayController.LastAtOrBefore(log, 4.5f) == 4 && Eosat.MR.ReplayController.LastAtOrBefore(log, -1f) == -1
                  && Eosat.MR.ReplayController.LastAtOrBefore(log, 99f) == 9, "replay search");

            // Pass prediction: a polar 500 km orbit over 24 h passes every high-latitude station, and is in eclipse part of the time.
            float r = (float)EciMath.EarthRadiusKm + 500f;
            float rate = 360f / 5677f;                                   // ~94.6 min
            var pred = OrbitPredictor.Predict(new Vector3(r, 0, 0), new Vector3(0, 0, -1).normalized, rate, 1.7e9, 86400, 30);
            Check(pred.passes.Exists(x => x.Name == "Svalbard") && pred.passes.Exists(x => x.Name == "Troll"), "polar orbit sees Svalbard and Troll");
            Check(pred.eclipses.Count >= 10, "eclipse windows over 24 h (" + pred.eclipses.Count + ")");
            Check(pred.passes.TrueForAll(x => x.los > x.aos && x.maxElDeg > 0f && x.maxElDeg <= 90f), "pass AOS < LOS, max el in range");
            Vector2 ll = OrbitPredictor.LatLon(new Vector3(0, r, 0), 1.7e9);
            Check(Mathf.Abs(ll.x - 90f) < 0.01f, "north pole latitude");
            Check(Eosat.MR.FlightMapUI.MapPosition(90f, 180f, new Vector2(1000, 500)) == new Vector2(500, 250), "map corner");

            // MR globe: only the angle AROUND the polar axis counts (moving the hand up / down the globe does not spin it).
            float spin = Eosat.Meta.RotateInPlaceTransformer.SpinAngle(Vector3.forward, Vector3.right + Vector3.up * 5f, Vector3.up);
            Check(Mathf.Abs(Mathf.Abs(spin) - 90f) < 0.01f, "polar spin angle ignores the vertical part (" + spin + ")");
            Check(Eosat.Meta.RotateInPlaceTransformer.SpinAngle(Vector3.up, Vector3.forward, Vector3.up) == 0f, "grab at the pole does not spin");

            // Nov 29 fix pass: velocity / body rates parsed; LVLH roll is 0 for nominal nadir pointing and follows a body roll.
            const string vr = "{\"type\":\"state\",\"orbit\":{\"pos_eci_km\":[6871,0,0],\"vel_eci_km_s\":[0,7.6,0]},\"attitude\":{\"q_body_to_eci\":[0,0,0,1],\"rate_body_deg_s\":[0.2,0,0]}}";
            Check(TelemetryParser.TryParse(vr, true, out var vs, out _) && vs.hasVelEci && Mathf.Approximately(vs.velEciKmS.y, 7.6f)
                  && vs.hasRateBody && Mathf.Approximately(vs.rateBodyDegS.x, 0.2f), "vel_eci_km_s and rate_body_deg_s parsed");
            Vector3 pos = new Vector3(6871f, 0f, 0f), vel = new Vector3(0f, 7.6f, 0f);
            var nominal = Quaternion.LookRotation(new Vector3(-1f, 0f, 0f), new Vector3(0f, 0f, -1f));   // body Z nadir, X along-track
            var e0 = EciMath.LvlhEulerDeg(pos, vel, nominal.x, nominal.y, nominal.z, nominal.w);
            Check(e0.magnitude < 0.01f, "LVLH roll / pitch / yaw = 0 for nominal nadir pointing (got " + e0 + ")");
            var rolled = nominal * Quaternion.AngleAxis(10f, Vector3.right);
            var e1 = EciMath.LvlhEulerDeg(pos, vel, rolled.x, rolled.y, rolled.z, rolled.w);
            Check(Mathf.Abs(Mathf.Abs(e1.x) - 10f) < 0.05f && Mathf.Abs(e1.y) < 0.05f && Mathf.Abs(e1.z) < 0.05f, "10 deg body roll reads as roll only (got " + e1 + ")");
            Check(TelemetryHub.PredictedAfterSeconds == 5f && TelemetryHub.SignalLostAfterSeconds == 60f && TelemetryHub.DelayedAfterSeconds == 2f,
                  "freshness thresholds 2 / 5 / 60 s");

            // Pass 2: v3 CAD geometry, replay PLAY / speed label, NADIR vs PANEL views.
            foreach (var f in EosatV3CadImporter.CheckGeometry()) Check(false, "v3 CAD: " + f);
            Check(Eosat.MR.ReplayController.ShouldRewind(false, 10f, 10f) && !Eosat.MR.ReplayController.ShouldRewind(true, 10f, 10f)
                  && !Eosat.MR.ReplayController.ShouldRewind(false, 5f, 10f), "PLAY at the end of the log rewinds, elsewhere it does not");
            Check(Eosat.MR.ReplayController.SpeedText(5f) == "SPEED  x5", "speed label text");
            float viewDot = Vector3.Dot(Eosat.Meta.OrbitalViewerLocomotion.BodyViewForward(Eosat.Meta.OrbitalViewerLocomotion.ViewMode.BodyNadir),
                                        Eosat.Meta.OrbitalViewerLocomotion.BodyViewForward(Eosat.Meta.OrbitalViewerLocomotion.ViewMode.BodySolar));
            Check(viewDot < 0.6f, "NADIR and PANEL views differ (dot " + viewDot.ToString("0.00") + " < 0.6)");

            // Pass 3: X-ray shader compiles; MR reset-to-room comes before MR is shown; spawners never re-place on their own.
            var xrayShader = Shader.Find("EOSAT/OccludedOverlay");
            Check(xrayShader && !ShaderUtil.ShaderHasError(xrayShader), "EOSAT_OccludedOverlay shader compiles");
            string swSrc = File.ReadAllText(Path.Combine(Application.dataPath, "EOSAT/Meta/EnvironmentSwitcher.cs"));
            int reset = swSrc.IndexOf("orbitalLocomotion.ResetToRoom()", StringComparison.Ordinal), show = swSrc.IndexOf("environmentMR.SetActive(mr)", StringComparison.Ordinal);
            Check(reset > 0 && show > reset, "Apply(MR): ResetToRoom() before Environment_MR is shown");
            string spSrc = File.ReadAllText(Path.Combine(Application.dataPath, "EOSAT/Meta/EyeLevelSpawner.cs"));
            Check(!spSrc.Contains("HMDMounted") && spSrc.Contains("spawnOnStart && !IsPlaced"), "EyeLevelSpawner never re-places itself once placed");
            var hb = new GameObject("hover test").AddComponent<Eosat.Meta.WindowHoverBorder>();
            Check(hb.TargetAlpha(true, true, true) == 0.85f && hb.TargetAlpha(false, true, true) == 0.65f && hb.TargetAlpha(false, false, true) == 0.35f
                  && hb.TargetAlpha(false, false, false) == 0f, "window border alpha: grab 0.85 > edge 0.65 > content 0.35 > rest 0");
            UnityEngine.Object.DestroyImmediate(hb.gameObject);

            // Pass 4 W1: laser grab starts at the globe centre (Case B) -> a 25 cm sideways sweep spins > 30 deg.
            {
                var go = new GameObject("spin test"); var view = new GameObject("viewer").transform;
                var rt = go.AddComponent<Eosat.Meta.RotateInPlaceTransformer>();
                var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                void Set(string f, object v) => typeof(Eosat.Meta.RotateInPlaceTransformer).GetField(f, bf).SetValue(rt, v);
                Set("viewer", view); Set("lockedRot", Quaternion.identity); Set("lockedPos", Vector3.zero);
                Set("startGrabPos", Vector3.zero); Set("startDir", Vector3.zero);
                float deg = Mathf.Abs(rt.SpinDegrees(Vector3.right * 0.25f));
                Check(deg > 30f, "laser sweep 25 cm spins the globe (" + deg.ToString("0") + " deg > 30)");
                Check(Mathf.Abs(rt.SpinDegrees(Vector3.forward * 0.25f)) < 1e-3f, "laser push / pull along the view does not spin");
                UnityEngine.Object.DestroyImmediate(go); UnityEngine.Object.DestroyImmediate(view.gameObject);
            }
            // Pass 4 W3: paused replay never creeps; scrubbing interpolates.
            Check(Eosat.MR.ReplayController.ViewEnd(100f, 140f, 120f, false) == 100f && Eosat.MR.ReplayController.ViewEnd(100f, 140f, 120f, true) == 140f,
                  "replay view end fixed while paused, follows live while playing past it");
            Check(Mathf.Approximately(Eosat.MR.ReplayController.SliderValue(50f, 0f, 100f), 0.5f) && Eosat.MR.ReplayController.SliderValue(150f, 0f, 100f) == 1f,
                  "replay slider value from cursor, clamped");
            Vector3 p30 = Quaternion.AngleAxis(30f, Vector3.forward) * new Vector3(7000, 0, 0);
            var la = new TelemetrySample { hasTime = true, unixTime = 10, posEciKm = new Vector3(7000, 0, 0), qw = 1 };
            var lb = new TelemetrySample { hasTime = true, unixTime = 20, posEciKm = p30, qw = 1 };
            var lm = TelemetrySample.Lerp(la, lb, 0.5f);
            Check(Math.Abs(lm.unixTime - 15) < 1e-6 && Mathf.Abs(lm.posEciKm.magnitude - 7000f) < 1f && Mathf.Abs(Vector3.Angle(la.posEciKm, lm.posEciKm) - 15f) < 0.5f,
                  "TelemetrySample.Lerp midpoint (time + orbit slerp)");
            // Pass 8 W1: never blend across an epoch jump (> 120 s), a loop wrap (time backwards), a missing time or > 45° of orbit.
            TelemetrySample At(bool hasT, double t, Vector3 p) => new TelemetrySample { hasTime = hasT, unixTime = t, posEciKm = p, qw = 1 };
            var jumpCases = new (TelemetrySample a, TelemetrySample b, string what)[]
            {
                (At(true, 1787184000, la.posEciKm), At(true, 1796083200, p30), "epoch jump of 103 days"),
                (At(true, 5670, la.posEciKm), At(true, 0, p30), "loop wrap 5670 s -> 0 s"),
                (At(false, 0, la.posEciKm), At(true, 1787184000, p30), "missing timestamp"),
                (At(true, 10, la.posEciKm), At(true, 20, new Vector3(0, 7000, 0)), "90° of orbit in one step"),
            };
            foreach (var (ja, jb, what) in jumpCases)
            {
                var j1 = TelemetrySample.Lerp(ja, jb, 0.3f); var j2 = TelemetrySample.Lerp(ja, jb, 0.7f);
                Check(TelemetrySample.Discontinuous(ja, jb) && j1.unixTime == ja.unixTime && j1.posEciKm == ja.posEciKm
                      && j2.unixTime == jb.unixTime && j2.posEciKm == jb.posEciKm, "Lerp does not blend across a " + what);
            }
            string scSrc = File.ReadAllText(Path.Combine(Application.dataPath, "EOSAT/Scripts/SpacecraftController.cs"));
            Check(scSrc.Contains("hub && hub.ReplayMode"), "spacecraft shows the exact replay pose (no prediction while paused)");
            string mf = EosatPassthroughManifest.AddFeature("<manifest>\n  <application/>\n</manifest>");
            Check(mf.IndexOf(EosatPassthroughManifest.Feature, StringComparison.Ordinal) < mf.IndexOf("<application", StringComparison.Ordinal)
                  && EosatPassthroughManifest.AddFeature(mf) == mf, "Android manifest gets the passthrough feature once, before <application>");

            Pass8RuntimeTests(Check);

            if (fails == 0) Debug.Log("[EOSAT self-test] all checks passed");
        }

        static void Call(object o, string method, params object[] args) =>
            o.GetType().GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)
             .Invoke(o, args);

        /// <summary>
        /// Pass 8: source switch clears the session, orbit pole from vel_eci on frame #1 and in Replay, trails / ground track
        /// clear on reset, two Connection panels stay in sync. Built on temporary inactive objects (no sockets are opened).
        /// </summary>
        static void Pass8RuntimeTests(Action<bool, string> Check)
        {
            var root = new GameObject("EOSAT Pass 8 test (temporary)");
            root.SetActive(false);                               // hub never opens a TCP socket while testing
            try
            {
                var hub = root.AddComponent<TelemetryHub>();
                int resyncs = 0, resets = 0;
                hub.Resynced += () => resyncs++;
                hub.SessionReset += () => resets++;

                // ---- Session cleared on a source switch (no stale 2026-08-20 frames, followers snap) ----
                string json = SamplePowerJson();
                if (json != null) hub.Submit(json);
                Check(json == null || (hub.SessionLog.Count > 0 && hub.HasEverReceived && hub.LastSampleUnix > 0), "hub logged a sample before the switch");
                hub.SwitchDataSource(DataSource.Tcp8100);
                Check(hub.SessionLog.Count == 0 && !hub.HasEverReceived && hub.LastSampleUnix < 0 && hub.LastSampleMet < 0 && hub.LatestLive == null
                      && hub.LatestPower == null && hub.AntennaPercent < 0f && !hub.ReplayMode, "SwitchDataSource clears the session log and freshness state");
                Check(resyncs == 1 && resets == 1, $"SwitchDataSource fires Resynced + SessionReset once ({resyncs}, {resets})");
                Check(hub.SetCustomHost("10.0.0.9") && resets == 2 && resyncs == 2, "new address on TCP = fresh session + resync");
                Check(hub.SetCustomHost("10.0.0.9") && resets == 2, "same address again: reconnect only, session kept");
                Check(hub.SetCustomHost("10.0.0.9:8102") && hub.port == 8102 && resets == 3, "new port = fresh session");
                hub.SwitchDataSource(DataSource.SimulatedLocal);
                hub.SwitchDataSource(2);                         // old WebSocket index -> TCP
                Check(hub.source == DataSource.Tcp8100, "old WebSocket index 2 maps to TCP");
                hub.SwitchDataSource(DataSource.SimulatedLocal);

                // ---- Orbit pole from vel_eci on frame #1 and in Replay (never the Vector3.up default) ----
                var scGo = new GameObject("Spacecraft"); scGo.transform.SetParent(root.transform);
                var sc = scGo.AddComponent<SpacecraftController>();
                sc.hub = hub;
                Call(sc, "OnEnable");
                TelemetrySample Orbit(double t, float incDeg)
                {
                    float i = incDeg * Mathf.Deg2Rad;
                    return new TelemetrySample
                    {
                        hasTime = true, unixTime = t, posEciKm = new Vector3(6871f, 0f, 0f), qw = 1f,
                        hasVelEci = true, velEciKmS = new Vector3(0f, 7.6f * Mathf.Cos(i), 7.6f * Mathf.Sin(i))
                    };
                }
                float rate = 7.6f / 6871f * Mathf.Rad2Deg;
                // Unity axes are the ECI axes with y / z swapped (a mirror), so the pole sits at 180° - inclination from Unity up;
                // what matters is that turning about it carries the position along the velocity (the real flight direction).
                bool OrbitOk(TelemetrySample s, float incDeg, out string got)
                {
                    Vector3 posU = EciMath.EciToUnity(s.posEciKm), velU = EciMath.EciToUnity(s.velEciKmS);
                    Vector3 step = Quaternion.AngleAxis(1f, sc.OrbitAxis) * posU - posU;
                    float tilt = Vector3.Angle(sc.OrbitAxis, Vector3.up), along = Vector3.Angle(step, velU);
                    got = $"pole {tilt:0.0}° from up, step {along:0.0}° off the velocity, {sc.OrbitRateDegPerSec:0.0000} °/s";
                    return Mathf.Abs(tilt - (180f - incDeg)) < 0.5f && along < 1f && Mathf.Abs(sc.OrbitRateDegPerSec - rate) < 1e-4f;
                }
                var s98 = Orbit(1787184000, 98f);
                Call(sc, "OnSample", s98);
                Check(OrbitOk(s98, 98f, out var g1) && sc.HasData, "frame #1: 98° orbit pole + direction from vel_eci, never Vector3.up (" + g1 + ")");
                hub.SetReplayMode(true);                                  // fires Resynced: the next frame is a snap (resnap path)
                var s51 = Orbit(1787183000, 51.6f);                       // replay jumped back 1000 s to another orbit
                Call(sc, "OnSample", s51);
                Check(OrbitOk(s51, 51.6f, out var g2), "Replay snap frame updates the pole + direction (" + g2 + ")");
                var s30 = Orbit(1787183010, 30f);                         // next replayed frame: the ReplayMode path
                Call(sc, "OnSample", s30);
                Check(OrbitOk(s30, 30f, out var g3), "Replay playback frame updates the pole + direction (" + g3 + ")");
                hub.SetReplayMode(false);

                // ---- Ground track + MR trail clear on a new source ----
                var gtGo = new GameObject("Ground Track", typeof(LineRenderer)); gtGo.transform.SetParent(root.transform);
                var gt = gtGo.AddComponent<GroundTrackOverlay>();
                gt.spacecraft = sc;
                Call(gt, "Awake"); Call(gt, "OnEnable");
                var trGo = new GameObject("Trail", typeof(LineRenderer)); trGo.transform.SetParent(root.transform);
                var tr = trGo.AddComponent<Eosat.MR.LocalSpaceTrail>();
                tr.hub = hub; tr.target = scGo.transform;
                Call(tr, "Awake"); Call(tr, "OnEnable");
                gtGo.GetComponent<LineRenderer>().positionCount = 12;
                trGo.GetComponent<LineRenderer>().positionCount = 7;
                hub.NotifyResync();
                Check(trGo.GetComponent<LineRenderer>().positionCount == 0, "MR trail clears on Resynced");
                trGo.GetComponent<LineRenderer>().positionCount = 7;
                hub.SwitchDataSource(DataSource.Tcp8100);
                Check(gtGo.GetComponent<LineRenderer>().positionCount == 0 && trGo.GetComponent<LineRenderer>().positionCount == 0,
                      "VR ground track and MR trail clear on a source switch");
                Check(!sc.HasData && sc.OrbitRateDegPerSec == 0f, "spacecraft forgets the old orbit on a source switch (snaps to the new first frame)");
                Call(gt, "OnDisable"); Call(tr, "OnDisable"); Call(sc, "OnDisable");
                hub.SwitchDataSource(DataSource.SimulatedLocal);

                // ---- Two Connection panels (MR screen + VR iPad) share the typed and the applied address ----
                Eosat.MR.ConnectionUIManager Panel(string name)
                {
                    var go = new GameObject(name); go.transform.SetParent(root.transform);
                    var c = go.AddComponent<Eosat.MR.ConnectionUIManager>();
                    c.hub = hub; c.hostField = go.AddComponent<UnityEngine.UI.InputField>();
                    Call(c, "OnEnable");
                    return c;
                }
                hub.port = TelemetryHub.TcpStatePort;            // default port: the field shows the bare IP
                var mrPanel = Panel("MR Connection"); var vrPanel = Panel("VR iPad Connections");
                try
                {
                    mrPanel.KeypadClear();
                    foreach (string k in new[] { "1", "0", ".", "1", ".", "2", ".", "3" }) mrPanel.KeypadPress(k);
                    Check(vrPanel.hostField.text == "10.1.2.3" && Eosat.MR.ConnectionUIManager.DraftHost == "10.1.2.3",
                          $"typing on MR mirrors to the iPad before SET IP (iPad shows '{vrPanel.hostField.text}')");
                    vrPanel.hostField.text = "192.168.1.20";
                    vrPanel.ApplyCustomHost();
                    Check(hub.host == "192.168.1.20" && mrPanel.hostField.text == "192.168.1.20", $"SET IP on the iPad updates the MR screen ('{mrPanel.hostField.text}')");
                    mrPanel.UseLocalhost();
                    Check(hub.host == "127.0.0.1" && vrPanel.hostField.text == "127.0.0.1", "127.0.0.1 on MR updates the iPad");
                }
                finally { Call(mrPanel, "OnDisable"); Call(vrPanel, "OnDisable"); }   // static draft event: never leave listeners behind
            }
            catch (Exception e) { Check(false, "Pass 8 runtime tests threw: " + e); }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        /// <summary>Open-scene invariants for the combined scene, plus any visible label French does not translate.</summary>
        [MenuItem("EOSAT/Audit Scene & French Localization")]
        public static void AuditMenu() => Debug.Log(Audit());

        public static string Audit()
        {
            var sb = new StringBuilder("[EOSAT audit]\n");
            int problems = 0;
            void Check(bool ok, string what) { sb.Append(ok ? "  ok   " : "  FAIL ").Append(what).Append('\n'); if (!ok) problems++; }
            T[] All<T>() where T : UnityEngine.Object => UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include);

            Check(All<Oculus.Interaction.SnapInteractable>().Length == 0 && All<Oculus.Interaction.SnapInteractor>().Length == 0, "no snap slots / snap interactors (free placement)");
            Check(All<Oculus.Interaction.DistanceGrabInteractable>().Length == 0
                  && All<Oculus.Interaction.HandGrab.DistanceHandGrabInteractable>().Length == 0, "no distance-grab magnets");
            var rc = All<Eosat.MR.ReplayController>();
            Check(rc.Length == 1 && rc[0].views.Length == 2, "one replay controller, MR console + VR panel");
            foreach (var hub in All<TelemetryHub>())
                Check(hub.teamId == "T13" && hub.sendStatusHeartbeat && hub.port == TelemetryHub.TcpStatePort && (int)hub.source <= 1,
                      $"hub: team {hub.teamId}, heartbeat {hub.sendStatusHeartbeat}, TCP {hub.port}, source {hub.source}");
            foreach (var feed in All<SampleReplayFeed>()) Check(feed.fileName == SampleReplayFeed.PowerFile, "sample replay reads " + feed.fileName);
            foreach (var sc in All<SpacecraftController>()) Check(sc.maxPredictionSec >= 5400f, sc.name + " predicts a full orbit");
            foreach (var a in All<DeployablesAnimator>()) Check(!a.singlePanel && a.panelHingeLeft && a.panelHingeRight, a.name + ": two v3 panels, both hinges");
            foreach (var m in All<Transform>()) if (m.name == "Model" && m.parent && m.parent.name.StartsWith("EOSAT-1 model (on orbit"))
                Check(Mathf.Approximately(m.localScale.x, 0.04f), "MR model scale 0.04");
            Check(All<RollAxisDisplay>().Length >= 1, "roll / pitch / yaw on the MR body axes");
            foreach (var sc in All<SpacecraftController>())
            {
                if (!sc.transform.root || sc.transform.root.name != "Environment_VR") continue;
                Check(sc.GetComponentsInChildren<RollAxisDisplay>(true).Length == 0, "VR spacecraft: no RollAxisDisplay");
                bool labels = false;
                foreach (var tm in sc.GetComponentsInChildren<TextMesh>(true))
                    if ((tm.name == "Label X" || tm.name == "Label Y" || tm.name == "Label Z") && tm.gameObject.activeSelf) labels = true;
                Check(!labels, "VR spacecraft: X / Y / Z axis labels hidden");
            }

            // Globe: laser + near grab, below screens in ray priority.
            var globe = GameObject.Find("Globe Pivot");
            if (!globe) foreach (var t in All<Transform>()) if (t.name == "Globe Pivot") globe = t.gameObject;
            var gRay = globe ? globe.GetComponentInChildren<Oculus.Interaction.RayInteractable>(true) : null;
            Check(gRay && new SerializedObject(gRay).FindProperty("_tiebreakerScore").intValue == -10, "globe ray grab, tiebreaker -10");
            Check(globe && (globe.GetComponentInChildren<Oculus.Interaction.GrabInteractable>(true) || globe.GetComponentInChildren<Oculus.Interaction.HandGrab.HandGrabInteractable>(true)),
                  "globe near / hand grab");
            Check(globe && globe.GetComponent<Eosat.Meta.RotateInPlaceTransformer>(), "Globe Pivot spins in place (RotateInPlaceTransformer)");
            // Globe Anchor: placement + Move Ring drag (upright, no tilt); the Earth itself never moves.
            var anchor = globe ? globe.transform.parent : null;
            Check(anchor && anchor.name == "Globe Anchor" && globe.transform.localPosition == Vector3.zero, "Globe Pivot sits at the centre of Globe Anchor");
            Check(anchor && anchor.GetComponent<Eosat.Meta.UprightPanelTransformer>() && !anchor.GetComponent<Eosat.Meta.UprightPanelTransformer>().faceUser
                  && anchor.GetComponent<Eosat.Meta.RayPanelMoveProvider>(), "Globe Anchor: upright mover (no yaw-to-user) + laser move provider");
            var ring = anchor ? anchor.Find("Globe Move Ring (hover & grab to move globe)") : null;
            var ringRay = ring ? ring.GetComponentInChildren<Oculus.Interaction.RayInteractable>(true) : null;
            Check(ringRay && new SerializedObject(ringRay).FindProperty("_tiebreakerScore").intValue == 5, "Globe Move Ring: own ray grab, tiebreaker +5");
            Check(ring && Mathf.Abs(ring.localPosition.y + 0.48f) < 1e-3f && anchor.GetComponent<Eosat.Meta.WindowHoverBorder>(), "Globe Move Ring 6 cm under the Earth, hover glow");

            // Replay: VR view right of the iPad, one ray + one poke canvas interaction, speed label wired.
            if (rc.Length == 1)
                foreach (var v in rc[0].views)
                {
                    Check(v.speedLabel, v.panel.name + ": speed label wired");
                    if (!v.vrOnly) continue;
                    Check(v.panel.transform.localPosition == Vector3.zero, "VR replay takes the main iPad spot");
                    Check(v.panel.GetComponentsInChildren<Oculus.Interaction.RayInteractable>(true).Length == 1
                          && v.panel.GetComponentsInChildren<Oculus.Interaction.PokeInteractable>(true).Length == 1, "VR replay: exactly 1 ray + 1 poke interaction");
                }

            // Controller callouts on both hands, Grip hidden in VR, old guides gone.
            var co = All<Eosat.Meta.ControllerButtonCallouts>();
            Check(co.Length == 2 && Array.Exists(co, c => c.transform.parent.name == "LeftHandAnchor") && Array.Exists(co, c => c.transform.parent.name == "RightHandAnchor"),
                  "button callouts on both hand anchors");
            foreach (var c in co)
            {
                foreach (var d in c.callouts) if (d.id == "GRIP") Check(d.hideInVR, c.transform.parent.name + ": Grip hidden in VR");
                Check(c.toggles.Length == 2, c.transform.parent.name + ": both Controls toggles linked");
            }
            Check(!Array.Exists(All<Transform>(), t => (t.name.StartsWith("VR Controls Guide") && t.name != "VR Controls Guide (above iPad)") || t.name.StartsWith("Controller Guide")),
                  "old controls guides removed");

            // Pass 4: laser spin provider, iPad rigid mount + replay slide, short callouts with room, recenter buttons.
            Check(gRay && new SerializedObject(gRay).FindProperty("_movementProvider").objectReferenceValue is Eosat.Meta.RayGlobeSpinProvider,
                  "globe ray uses RayGlobeSpinProvider (laser spin)");
            foreach (var wt in All<Eosat.Meta.WristTablet>()) Check(!wt.FaceUser, wt.name + ": rigid mount (Face User off)");
            var slide = All<Eosat.MR.IpadReplaySlideLayout>();
            Check(slide.Length == 1 && slide[0].replay && slide[0].ipad, "iPad slides aside for Replay (layout wired)");
            foreach (var c in co)
            {
                for (int i = 0; i < c.callouts.Length; i++)
                {
                    var d = c.callouts[i];
                    Check((d.mrLabel ?? "").Length <= 24 && (d.vrLabel ?? "").Length <= 24, $"{c.transform.parent.name} {d.id}: label <= 24 chars");
                    if (d.id == "GRIP") Check(Mathf.Abs(d.labelOffsetLocal.x) >= 0.16f, c.transform.parent.name + ": Grip label clear of the controller");
                    for (int j = i + 1; j < c.callouts.Length; j++)
                        Check(Vector3.Distance(d.labelOffsetLocal, c.callouts[j].labelOffsetLocal) >= 0.07f, $"{c.transform.parent.name}: {d.id} / {c.callouts[j].id} labels >= 7 cm apart");
                }
            }
            {
                var swc = All<Eosat.Meta.EnvironmentSwitcher>();
                int rv = 0;
                foreach (var b in All<UnityEngine.UI.Button>())
                {
                    if (b.name == "Button Recenter View" && b.onClick.GetPersistentEventCount() > 0 && b.onClick.GetPersistentMethodName(0) == "RecenterCurrentView"
                        && swc.Length == 1 && b.onClick.GetPersistentTarget(0) == swc[0]) rv++;
                    if (b.name == "Button Recenter") Check(b.GetComponentInParent<Eosat.MR.StartMenuController>(true) && b.onClick.GetPersistentMethodName(0) == "Recenter",
                                                          "Start Menu RECENTER wired to StartMenuController.Recenter");
                }
                Check(rv == 2, "RECENTER VIEW on the MR Telemetry screen and the VR iPad, wired to the switcher (" + rv + ")");
            }

            // No overlapping rows on the wrist iPad / MR Telemetry Data (canvas-local rects).
            foreach (var canvasName in new[] { "Wrist iPad (VR, left wrist)", "Screen - Telemetry Data" })
            {
                var host = Array.Find(All<Transform>(), t => t.name == canvasName);
                if (!host) { Check(false, canvasName + " found"); continue; }
                var rects = new System.Collections.Generic.List<(string n, Rect r)>();
                foreach (var rt in host.GetComponentsInChildren<RectTransform>(true))
                    if (rt.name.StartsWith("Row ") || rt.name == "Button Camera Target" || rt.name == "Button Recenter View")
                        rects.Add((rt.name, new Rect((Vector2)rt.localPosition + rt.rect.position, rt.rect.size)));
                for (int i = 0; i < rects.Count; i++)
                    for (int j = i + 1; j < rects.Count; j++)
                        if (rects[i].r.Overlaps(rects[j].r)) Check(false, canvasName + ": " + rects[i].n + " overlaps " + rects[j].n);
                Check(host.GetComponentInChildren<UnityEngine.UI.RectMask2D>(true), canvasName + ": readout clipped (RectMask2D)");
            }

            // Layout: Globe Anchor leads (placed only on launch), screens + platform follow from the same head pose.
            var leader = anchor ? anchor.GetComponent<Eosat.Meta.EyeLevelSpawner>() : null;
            var leaderSo = leader ? new SerializedObject(leader) : null;
            Check(leader && leaderSo.FindProperty("syncFollowers").arraySize == 2 && !leaderSo.FindProperty("spawnOnStart").boolValue,
                  "Globe Anchor spawner: syncs layout + platform, no spawn on start (placed on launch)");
            // 4 MR screens START on a 1.48 m arc at +-38 / +-82 deg, all in front, neighbours > 0.80 m apart; any edge drags.
            var screens = Array.FindAll(All<Transform>(), t => t.name.StartsWith("Screen - ") && t.parent && t.parent.GetComponent<Eosat.Meta.EyeLevelSpawner>());
            Array.Sort(screens, (a, b) => a.localPosition.x.CompareTo(b.localPosition.x));
            Check(screens.Length == 4, "4 MR screens on the arc");
            float[] want = { -82f, -38f, 38f, 82f };
            for (int i = 0; i < screens.Length && i < 4; i++)
            {
                var s = screens[i]; var p = s.localPosition;
                float ang = Mathf.Atan2(p.x, p.z) * Mathf.Rad2Deg, rad = new Vector2(p.x, p.z).magnitude;
                Check(Mathf.Abs(ang - want[i]) < 0.5f && Mathf.Abs(rad - EosatCombinedSceneBuilder.ScreenRadius) < 0.01f && p.z > 0f, $"{s.name} at {ang:0} deg, {rad:0.00} m");
                if (i > 0) Check(Vector3.Distance(p, screens[i - 1].localPosition) > 0.80f, $"{screens[i - 1].name} / {s.name} more than 0.80 m apart");
                foreach (var edge in new[] { "Top", "Bottom", "Left", "Right" })
                {
                    var e = s.Find("Drag Border (laser or hand on any edge to move)/" + edge);
                    var er = e ? e.GetComponentInChildren<Oculus.Interaction.RayInteractable>(true) : null;
                    var surf = er ? er.GetComponentInChildren<Oculus.Interaction.Surfaces.ColliderSurface>(true) : null;
                    Check(er && surf && new SerializedObject(surf).FindProperty("_collider").objectReferenceValue == e.GetComponent<Collider>(),
                          $"{s.name}: {edge} edge has its own ray grab on its own collider");
                }
                Check(s.GetComponent<Eosat.Meta.WindowHoverBorder>() && s.GetComponent<Eosat.Meta.WindowHoverBorder>().frame.Length == 4
                      && s.GetComponent<Eosat.Meta.WindowHoverBorder>().contentInteractables.Length > 0, s.name + ": white hover border (4 edges + canvas hover)");
                Check(!Array.Exists(s.GetComponentsInChildren<Transform>(true), t => t.name == "Pill (visual)"), s.name + ": no bottom pill");
            }

            // Start Menu: the only thing on at start; everything else waits for a mode.
            var menu = All<Eosat.MR.StartMenuController>();
            Check(menu.Length == 1 && menu[0].gameObject.activeSelf && menu[0].switcher, "Start Menu exists, starts active, wired to the switcher");
            if (menu.Length == 1)
                Check(menu[0].GetComponentsInChildren<Oculus.Interaction.RayInteractable>(true).Length == 1
                      && menu[0].GetComponentsInChildren<Oculus.Interaction.PokeInteractable>(true).Length == 1, "Start Menu: exactly 1 ray + 1 poke interaction");
            foreach (var n in new[] { "Environment_MR", "Environment_VR", "Wrist iPad (VR, left wrist)", "Command Queue Banner (above the Earth / top of view)" })
            {
                var t = Array.Find(All<Transform>(), x => x.name == n);
                Check(t && !t.gameObject.activeSelf, n + " starts inactive (until Start)");
            }
            foreach (var s in screens) Check(!s.gameObject.activeSelf, s.name + " starts inactive (until Start)");
            var sw = All<Eosat.Meta.EnvironmentSwitcher>();
            var swSo = sw.Length == 1 ? new SerializedObject(sw[0]) : null;
            Check(swSo != null && swSo.FindProperty("waitForStartMenu").boolValue && swSo.FindProperty("mrPlacement").objectReferenceValue == leader,
                  "switcher waits for the Start Menu, places the Globe Anchor on first MR");
            var floor = swSo != null ? swSo.FindProperty("mrFloorPlatform").objectReferenceValue as GameObject : null;
            Check(floor && floor.name == "White Platform (MR floor)" && swSo.FindProperty("desktopPassthroughKey").intValue != (int)UnityEngine.InputSystem.Key.P,
                  "passthrough toggle: MR floor wired (hidden over real room), desktop key is not P (panels)");
            // Pass 5: status HUD removed (the wrist iPad shows the same readout).
            Check(!Array.Exists(All<Transform>(), t => t.name == "VR Status HUD (top-left of the view)" || t.name == "Row Status HUD"), "no VR Status HUD, no iPad Status HUD row");
            var axesRow = Array.Find(All<RectTransform>(), t => t.name == "Row Axes" && t.GetComponentInParent<Eosat.Meta.WristTablet>(true));
            Check(axesRow && Mathf.Approximately(axesRow.rect.width, 546f), "iPad Body axes row spans the full right column (546 px)");

            // Pass 5: Flight Map left column - one pass-table header, clipped boxes, LINK / BUDGETS text fit in EN and FR.
            var fm = All<Eosat.MR.FlightMapUI>();
            Check(fm.Length == 1, "one Flight Map");
            if (fm.Length == 1)
            {
                var f = fm[0];
                var passesBox = f.passTable ? f.passTable.transform.parent : null;
                Check(passesBox && !passesBox.Find("Table Header"), "Next passes: no static table header (FlightMapUI writes the only one)");
                foreach (var box in new[] { passesBox, f.linkText ? f.linkText.transform.parent : null, f.budgetsText ? f.budgetsText.transform.parent : null })
                    Check(box && box.GetComponent<UnityEngine.UI.RectMask2D>(), (box ? box.name : "?") + ": RectMask2D");
                bool fr0 = LocalizationManager.IsFrench;
                try
                {
                    foreach (bool fr in new[] { false, true })
                    {
                        LocalizationManager.SetFrench(fr);
                        string lang = fr ? "FR" : "EN";
                        if (f.linkText)
                        {
                            f.linkText.text = LocalizationManager.Tr(Eosat.MR.FlightMapUI.LinkText(false, "--", "--", "--"));
                            float ph = f.linkText.preferredHeight, rh = f.linkText.rectTransform.rect.height;
                            Check(ph <= rh, $"LINK fits all 4 lines ({lang}: {ph:0} <= {rh:0} px)");
                        }
                        if (f.budgetsText)
                            foreach (var sample in new[] { null, SamplePower() })
                            {
                                f.budgetsText.text = LocalizationManager.Tr(Eosat.MR.FlightMapUI.BudgetsText(sample));
                                var gen = new TextGenerator();
                                gen.Populate(f.budgetsText.text, f.budgetsText.GetGenerationSettings(f.budgetsText.rectTransform.rect.size));
                                Check(gen.lineCount <= 4 && gen.fontSizeUsedForBestFit >= 20,
                                      $"BUDGETS text fits ({lang}, {(sample == null ? "no stream" : "live")}: {gen.lineCount} lines, {gen.fontSizeUsedForBestFit} px)");
                            }
                    }
                }
                finally { LocalizationManager.SetFrench(fr0); if (f.linkText) f.linkText.text = ""; if (f.budgetsText) f.budgetsText.text = ""; }
                if (f.budgetsText && f.socFill)
                {
                    // Compare in the Budgets box's own space (the fill image is a stretched child of the bar).
                    var boxT = f.budgetsText.transform.parent; var c4 = new Vector3[4];
                    f.budgetsText.rectTransform.GetWorldCorners(c4); float textBottom = boxT.InverseTransformPoint(c4[0]).y;
                    f.socFill.rectTransform.GetWorldCorners(c4); float barTop = boxT.InverseTransformPoint(c4[1]).y;
                    Check(textBottom > barTop, $"BUDGETS text ends above the SoC bar ({textBottom:0} > {barTop:0})");
                }
            }

            // Pass 5: iPad above the Quest 2 ring; VR controls guide docked above it instead of 3D pills.
            foreach (var wt in All<Eosat.Meta.WristTablet>()) Check(wt.RigidLocalPosition.y >= 0.18f, $"{wt.name}: rigid mount y {wt.RigidLocalPosition.y:0.00} m >= 0.18 (clears the ring)");
            foreach (var c in co)
            {
                Check(c.hideInVrMode, c.transform.parent.name + ": 3D callouts hidden in VR");
                Check(!Array.Exists(c.callouts, d => d.id == "LEFT WRIST"), c.transform.parent.name + ": no LEFT WRIST callout");
            }
            var legend = All<Eosat.Meta.VrControlsLegend>();
            Check(legend.Length == 1, "one VR Controls Guide");
            if (legend.Length == 1)
            {
                var lg = legend[0]; var lrt = (RectTransform)lg.transform;
                float halfH = lrt.rect.height * lrt.localScale.y * 0.5f, ipadTop = EosatCombinedSceneBuilder.IpadH * EosatCombinedSceneBuilder.IpadPx * 0.5f;
                Check(lg.name == "VR Controls Guide (above iPad)" && lg.transform.parent && lg.transform.parent.name == "Content Root (iPad + docked panels)",
                      "VR Controls Guide under the iPad Content Root");
                Check(lrt.localPosition.y - halfH > ipadTop, $"VR Controls Guide bottom {lrt.localPosition.y - halfH:0.000} m above the iPad top {ipadTop:0.000} m");
                Check(!lg.GetComponentInChildren<UnityEngine.UI.GraphicRaycaster>(true) && !lg.GetComponentInChildren<Oculus.Interaction.PointableCanvas>(true),
                      "VR Controls Guide is display-only (no raycaster / pointable canvas)");
                Check(lg.visual && lg.leftRow && lg.rightRow, "VR Controls Guide wired (strip + 2 rows)");
            }
            Check(Eosat.Meta.VrControlsLegend.ShouldShow(true, false) && !Eosat.Meta.VrControlsLegend.ShouldShow(false, false)
                  && !Eosat.Meta.VrControlsLegend.ShouldShow(true, true), "VR Controls Guide follows the Controls toggle, hidden in MR");
            // Stick labels match OrbitalViewerLocomotion: primary (left) thumbstick orbits, secondary (right) Y zooms.
            string Src(string p) => File.ReadAllText(Path.Combine(Application.dataPath, "EOSAT/" + p));
            string olSrc = Src("Meta/OrbitalViewerLocomotion.cs");
            Check(olSrc.Contains("Vector2 orbit = onUi ? Vector2.zero : DeadZone(OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick")
                  && olSrc.Contains("OVRInput.Get(OVRInput.Axis2D.SecondaryThumbstick, OVRInput.Controller.Touch).y"), "locomotion: left stick orbits, right stick zooms");
            Check(Eosat.Meta.VrControlsLegend.LeftStick == "Orbit 360°" && Eosat.Meta.VrControlsLegend.RightStick == "Zoom"
                  && Eosat.Meta.VrControlsLegend.LeftText.Contains("STICK</color> Orbit") && Eosat.Meta.VrControlsLegend.RightText.Contains("STICK</color> Zoom")
                  && Src("Meta/EnvironmentSwitcher.cs").Contains("left stick = orbit, right stick = zoom"),
                  "legend, iPad MR / VR row and switcher log agree with the stick bindings");
            foreach (var c in co)
                foreach (var d in c.callouts)
                    if (d.id == "THUMBSTICK")
                        Check(d.vrLabel == (c.controller == OVRInput.Controller.LTouch ? Eosat.Meta.VrControlsLegend.LeftStick : Eosat.Meta.VrControlsLegend.RightStick),
                              c.transform.parent.name + ": stick callout matches the legend");
            // Legend rows translate fully into French (every word changes or is neutral).
            {
                bool fr1 = LocalizationManager.IsFrench; LocalizationManager.SetFrench(true);
                try
                {
                    foreach (var s in new[] { "LEFT", "RIGHT", "STICK", "Switch Scene", "Click UI", "Orbit 360°", "Zoom", "Orbit", "Switch", "Recenter", "TRIG", "Click",
                                              "Tabletop (Passthrough)", "Tabletop (Space)", "Orbit scene", "Source & IP", "Above iPad", "Full view", "Visible",
                                              "Free orbit", "Earth-up", "Sun view", "Solar panel", "FOLLOW: SATELLITE", "FOLLOW: EARTH", "Tap for Earth", "Tap for Satellite",
                                              "POWER  NO STREAM", "CHG", "WINGS", "LOAD SHED", "STR", "PENDING", "SENT", "DECLINED", "REJECTED", "EXPIRED",
                                              "flight director deciding", "waiting for telemetry", "requests link down - not sent", "Power ch.2", "Requests ch.3",
                                              "Charging", "Discharging", "Wing A / B power", "Strings A / B", "Load shed stage", "Gen / Use / Net", "Battery", "Load Shed Stage",
                                              "no power stream", "Set:", "press TCP", "reconnecting", "LIVE TCP",
                                              "Simulator IP address (TCP 8100 / 8102 / 8104)", "State 8100, power 8102 and requests 8104 use this IP.", "e.g. 192.168.1.20",
                                              "TCP only: type an IP such as 192.168.1.20", "Port must be 8100 or 8102 (TCP)" })
                        if (LocalizationManager.Tr(s) == s) Check(false, "text without French: " + s);
                }
                finally { LocalizationManager.SetFrench(fr1); }
            }

            // Pass 6: the scene switcher is "Switch Scene" everywhere (toggles, B / Y callouts, VR guide); thumbstick click stays Passthrough.
            var sceneRows = Array.FindAll(All<UnityEngine.UI.Toggle>(), t => t.name == "Row MR / VR View");
            Check(sceneRows.Length == 2, "Switch Scene toggle on the MR Telemetry screen and the VR iPad");
            foreach (var t in sceneRows)
            {
                var lbl = t.transform.Find("Label") ? t.transform.Find("Label").GetComponent<UnityEngine.UI.Text>() : null;
                Check(lbl && lbl.text.Contains("Switch Scene") && !lbl.text.Contains("MR / VR"), t.GetComponentInParent<Canvas>(true).name + ": toggle reads Switch Scene");
            }
            foreach (var c in co)
                foreach (var d in c.callouts)
                {
                    if (d.id == "B" || d.id == "Y") Check(d.mrLabel == "Switch Scene" && d.vrLabel == "Switch Scene", $"{c.transform.parent.name} {d.id}: Switch Scene");
                    if (d.id == "THUMBSTICK" && c.controller == OVRInput.Controller.LTouch) Check(d.mrLabel == "Click: Passthrough", "MR thumbstick click stays Passthrough");
                    Check(!(d.mrLabel + d.vrLabel).Contains("↔"), $"{c.transform.parent.name} {d.id}: no MR ↔ VR wording");
                }
            Check(Eosat.Meta.VrControlsLegend.LeftText.Contains("Y</color> Switch") && Eosat.Meta.VrControlsLegend.RightText.Contains("B</color> Switch")
                  && !Eosat.Meta.VrControlsLegend.RightText.Contains("↔"), "VR Controls Guide: Y / B Switch (scene)");
            // Narrow toggle labels (iPad two-column rows) stay on one line in EN and FR (best fit 22 -> 16 px).
            {
                bool fr2 = LocalizationManager.IsFrench;
                try
                {
                    foreach (bool fr in new[] { false, true })
                    {
                        LocalizationManager.SetFrench(fr);
                        foreach (var t in All<UnityEngine.UI.Toggle>())
                        {
                            var l = t.transform.Find("Label") ? t.transform.Find("Label").GetComponent<UnityEngine.UI.Text>() : null;
                            if (!l || !l.resizeTextForBestFit || !t.GetComponentInParent<Eosat.Meta.WristTablet>(true)) continue;
                            var lt = l.GetComponent<LocalizedText>();
                            string en = lt && !string.IsNullOrEmpty(lt.english) ? lt.english : l.text;
                            var gen = new TextGenerator();
                            gen.Populate(LocalizationManager.Tr(en), l.GetGenerationSettings(l.rectTransform.rect.size));
                            Check(gen.lineCount == 1 && gen.fontSizeUsedForBestFit >= 16,
                                  $"iPad toggle '{t.name}' label fits one line ({(fr ? "FR" : "EN")}: {gen.lineCount} line(s), {gen.fontSizeUsedForBestFit} px)");
                        }
                    }
                }
                finally { LocalizationManager.SetFrench(fr2); }
            }

            // Pass 6: spawn heights raised (globe 12 cm below the eyes, screens at eye level, start menu just above the gaze).
            float Offset(Transform t) => t && t.GetComponent<Eosat.Meta.EyeLevelSpawner>() ? new SerializedObject(t.GetComponent<Eosat.Meta.EyeLevelSpawner>()).FindProperty("heightOffset").floatValue : float.NaN;
            Vector2 Clamp(Transform t) => t && t.GetComponent<Eosat.Meta.EyeLevelSpawner>() ? new SerializedObject(t.GetComponent<Eosat.Meta.EyeLevelSpawner>()).FindProperty("clampHeight").vector2Value : Vector2.zero;
            var layoutT = Array.Find(All<Transform>(), t => t.name == "Play Space Layout (placed on the user at start)");
            Check(Mathf.Approximately(Offset(anchor), -0.12f) && Mathf.Approximately(Offset(layoutT), 0f),
                  $"spawn offsets: Globe Anchor {Offset(anchor):0.00} (-0.12), Play Space Layout {Offset(layoutT):0.00} (0)");
            Check(Clamp(anchor) == new Vector2(0.95f, 1.80f) && Clamp(layoutT) == new Vector2(0.95f, 1.80f), "EyeLevelSpawner clamp 0.95 .. 1.80 m");
            Check(menu.Length == 1 && menu[0].eyeHeightBand == new Vector2(1.15f, 1.85f), "Start Menu eye-height band 1.15 .. 1.85 m");
            var menuPlace = menu.Length == 1 ? menu[0].GetComponent<Eosat.Meta.ComfortPlacement>() : null;
            Check(menuPlace && Mathf.Approximately(menuPlace.up, 0.04f), "Start Menu placed 4 cm above the gaze");

            // X-ray dot on the MR satellite; Earth writes depth so ZTest Greater only shows it behind the Earth.
            var xray = Array.Find(All<Transform>(), t => t.name == "Satellite X-Ray Marker (behind Earth)");
            Check(xray && xray.parent && xray.parent.GetComponent<SpacecraftController>(), "X-ray marker on the MR spacecraft");
            Check(All<Eosat.MR.XrayLineGhost>().Length >= 1, "ghost orbit line(s) behind the Earth");
            var mrEarth = Array.Find(All<EarthController>(), e => e.earthBody && globe && e.earthBody.IsChildOf(globe.transform));
            var em = mrEarth && mrEarth.earthBody.GetComponent<Renderer>() ? mrEarth.earthBody.GetComponent<Renderer>().sharedMaterial : null;
            Check(em && em.renderQueue < 3100 && (!em.HasProperty("_ZWrite") || em.GetFloat("_ZWrite") > 0.5f), "MR Earth writes depth before the x-ray overlay (queue < 3100)");
            // Inner screens clear the globe (centre 1.2 m ahead of the layout, radius 0.42 m) in plan view.
            foreach (var s in All<Transform>())
            {
                if (!s.name.StartsWith("Screen - ") || !s.parent || s.parent.GetComponent<Eosat.Meta.EyeLevelSpawner>() == null) continue;
                var crt = s.GetComponentInChildren<Canvas>(true).transform as RectTransform;
                float hw = crt.rect.width * crt.localScale.x * 0.5f;
                Vector2 c = new Vector2(s.localPosition.x, s.localPosition.z), r = new Vector2((s.localRotation * Vector3.right).x, (s.localRotation * Vector3.right).z).normalized;
                Vector2 g = new Vector2(0f, 1.2f), a0 = c - r * hw, d = 2f * hw * r;
                float u = Mathf.Clamp01(Vector2.Dot(g - a0, d) / d.sqrMagnitude);
                float clear = Vector2.Distance(g, a0 + d * u) - 0.42f;
                Check(clear > 0.01f, $"{s.name}: {clear:0.000} m clear of the globe");
            }

            // Callout labels all translate (button names A / B / X / Y are neutral).
            {
                bool fr0 = LocalizationManager.IsFrench;
                LocalizationManager.SetFrench(true);
                try
                {
                    foreach (var c in co)
                        foreach (var d in c.callouts)
                            foreach (var s in new[] { d.id, d.mrLabel, d.vrLabel })
                                if (!string.IsNullOrEmpty(s) && s.Length > 1 && LocalizationManager.Tr(s) == s) Check(false, "callout text without French: " + s);
                }
                finally { LocalizationManager.SetFrench(fr0); }
            }

            // ---------------- Pass 7: readability + power meter ----------------
            Check(EosatCombinedSceneBuilder.IpadPx >= 0.00034f && EosatCombinedSceneBuilder.MapPx >= 0.00060f
                  && EosatCombinedSceneBuilder.TelePx >= 0.00074f && EosatCombinedSceneBuilder.Px >= 0.00080f,
                  $"scales: iPad {EosatCombinedSceneBuilder.IpadPx}, map {EosatCombinedSceneBuilder.MapPx}, telemetry {EosatCombinedSceneBuilder.TelePx}, screens {EosatCombinedSceneBuilder.Px}");
            foreach (var wt in All<Eosat.Meta.WristTablet>())
            {
                var ipadCanvas = wt.GetComponentInChildren<Eosat.MR.TabletUIController>(true);
                Check(ipadCanvas && Mathf.Approximately(ipadCanvas.transform.localScale.x, EosatCombinedSceneBuilder.IpadPx), "iPad canvas at IpadPx");
                Check(Mathf.Approximately(wt.RigidLocalPosition.y, 0.22f), $"iPad mount y {wt.RigidLocalPosition.y:0.00} m (0.22)");
            }
            var readouts = All<Eosat.MR.TelemetryReadoutUI>();
            Check(readouts.Length == 2, "power meter on 2 readouts (MR Telemetry Data + VR iPad): " + readouts.Length);
            var powerJson = SamplePowerJson();
            foreach (var ro in readouts)
            {
                string where = ro.GetComponentInParent<Eosat.Meta.WristTablet>(true) ? "iPad" : "MR Telemetry";
                bool wired = ro.powerTitleText && ro.powerSocFill && ro.powerDetailText && ro.antennaText;
                Check(wired, where + ": power meter wired (title, SoC bar, detail)");
                if (!wired) continue;
                Check(ro.powerTitleText.fontSize >= 22 && ro.powerTitleText.fontSize <= 24 && ro.powerDetailText.resizeTextMinSize >= 20
                      && ro.powerDetailText.resizeTextMaxSize <= 22 && ro.dataText.fontSize >= 23, $"{where}: readout {ro.dataText.fontSize} px, power title {ro.powerTitleText.fontSize} px, detail 20-22 px");
                // Order in the box: readout above the power meter, power meter above the antenna bar, all inside the box.
                float Top(UnityEngine.UI.Graphic g) => -((RectTransform)g.transform).anchoredPosition.y;
                float Bottom(UnityEngine.UI.Graphic g) => Top(g) + ((RectTransform)g.transform).rect.height;
                var socBar = (RectTransform)ro.powerSocFill.transform.parent;
                Check(Bottom(ro.dataText) <= Top(ro.powerTitleText) && Bottom(ro.powerDetailText) <= Top(ro.antennaText)
                      && Mathf.Approximately(socBar.rect.height, 22f), $"{where}: readout / power meter / antenna bar stacked, SoC bar 22 px");
                Check(Top(ro.antennaText) + 60f <=((RectTransform)ro.antennaText.transform.parent).rect.height, $"{where}: antenna bar inside the box");
                // Live update: one channel-2 frame -> 95 % green fill and BATT title.
                if (ro.hub && powerJson != null)
                {
                    ro.hub.SubmitPower(powerJson);
                    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                    typeof(Eosat.MR.TelemetryReadoutUI).GetField("nextPower", bf).SetValue(ro, 0f);
                    typeof(Eosat.MR.TelemetryReadoutUI).GetMethod("UpdatePowerMeter", bf).Invoke(ro, null);
                    Check(Mathf.Approximately(ro.powerSocFill.fillAmount, 0.95f) && ro.powerSocFill.color == Eosat.MR.TelemetryReadoutUI.SocColor(95f)
                          && ro.powerTitleText.text.Contains("BATT 95%"), $"{where}: SoC fill {ro.powerSocFill.fillAmount:0.00} green, title '{ro.powerTitleText.text}'");
                    ro.powerSocFill.fillAmount = 0f; ro.powerTitleText.text = "POWER  NO STREAM"; ro.powerDetailText.text = "";
                }
            }
            // Camera target button and iPad row subtitles fit in EN and FR.
            {
                bool fr3 = LocalizationManager.IsFrench;
                var cam = Array.Find(All<Eosat.Meta.OrbitTargetToggleUI>(), x => x.label);
                Check(cam && cam.satelliteColor == new Color(0.761f, 0.369f, 0f, 1f), "Follow Satellite colour #C25E00");
                try
                {
                    foreach (bool fr in new[] { false, true })
                    {
                        LocalizationManager.SetFrench(fr);
                        string lang = fr ? "FR" : "EN";
                        if (cam)
                            foreach (var s in new[] { Eosat.Meta.OrbitTargetToggleUI.SatelliteText, Eosat.Meta.OrbitTargetToggleUI.EarthText })
                            {
                                // Best fit (16-23 px) must keep exactly 2 lines (title + hint) inside the 74 px button.
                                var gen = new TextGenerator();
                                gen.Populate(LocalizationManager.Tr(s), cam.label.GetGenerationSettings(cam.label.rectTransform.rect.size));
                                Check(gen.lineCount == 2 && gen.fontSizeUsedForBestFit >= 16,
                                      $"camera target '{s.Replace("\n", " | ")}' fits ({lang}: {gen.lineCount} lines, {gen.fontSizeUsedForBestFit} px)");
                            }
                        foreach (var row in new[] { "Row Connections", "Row Controls", "Row Replay", "Row Axes", "Row MR / VR View" })
                        {
                            var t = Array.Find(All<RectTransform>(), x => x.name == row && x.GetComponentInParent<Eosat.Meta.WristTablet>(true));
                            var st = t ? t.Find("Status")?.GetComponent<UnityEngine.UI.Text>() : null;
                            Check(t && t.GetComponent<UnityEngine.UI.RectMask2D>(), row + ": RectMask2D");
                            if (!st) continue;
                            string en = row == "Row MR / VR View" ? "Tabletop (Passthrough)" : st.GetComponent<LocalizedText>() && !string.IsNullOrEmpty(st.GetComponent<LocalizedText>().english) ? st.GetComponent<LocalizedText>().english : st.text;
                            var gen = new TextGenerator();
                            gen.Populate(LocalizationManager.Tr(en), st.GetGenerationSettings(st.rectTransform.rect.size));
                            Check(gen.lineCount == 1 && gen.fontSizeUsedForBestFit >= 16, $"iPad '{row}' subtitle '{en}' fits one line ({lang}: {gen.fontSizeUsedForBestFit} px)");
                        }
                    }
                }
                finally { LocalizationManager.SetFrench(fr3); }
            }
            // Data Table: 26 px, clipped, nominal live rows fit 700 px.
            foreach (var dt in All<Eosat.MR.DataTableUI>())
            {
                if (dt.showRaw || !dt.keysText) continue;
                Check(dt.keysText.fontSize == 26 && dt.valuesText.fontSize == 26 && dt.keysText.transform.parent.GetComponent<UnityEngine.UI.RectMask2D>(), "Data Table 26 px, RectMask2D on Table");
                const int liveRows = 21;   // connection 8 + frame 5 + deployables 2 + power 6 (network source)
                var gen = new TextGenerator();
                gen.Populate(string.Join("\n", System.Linq.Enumerable.Repeat("Row", liveRows)), dt.keysText.GetGenerationSettings(dt.keysText.rectTransform.rect.size));
                Check(gen.lineCount == liveRows, $"Data Table: {liveRows} live rows fit {dt.keysText.rectTransform.rect.height:0} px ({gen.lineCount} shown)");
            }
            Check(Src("Scripts/LocalizationManager.cs").Contains("[\"WINGS\"] = \"AILES\""), "FR: WINGS = AILES");

            // ---------------- Pass 8: TCP only, one address on every panel, trails wired ----------------
            string[] wsButtons = { "Button WS 8101", "Button Ops Server", "Button /VR", "Button Ops Live" };
            var leftovers = All<UnityEngine.UI.Button>().Where(b => wsButtons.Contains(b.name)).Select(b => b.name).ToArray();
            Check(leftovers.Length == 0, "no WebSocket buttons left" + (leftovers.Length > 0 ? ": " + string.Join(", ", leftovers) : ""));
            Check(!File.Exists(Path.Combine(Application.dataPath, "EOSAT/Scripts/WebSocketJsonClient.cs")), "WebSocketJsonClient removed");
            var dds = All<UnityEngine.UI.Dropdown>().Where(d => d.name == "Source Drop-down").ToArray();
            Check(dds.Length == 1 && dds[0].options.Count == 2 && dds[0].options[0].text.StartsWith("SIMULATION") && dds[0].options[1].text == "TCP 8100 / 8102",
                  "iPad source drop-down: SIMULATION (local) + TCP 8100 / 8102");
            var tcpLive = All<UnityEngine.UI.Button>().FirstOrDefault(b => b.name == "Button Tcp Live");
            Check(tcpLive && tcpLive.onClick.GetPersistentEventCount() == 1 && tcpLive.onClick.GetPersistentMethodName(0) == "UseTcpLive", "Start Menu LIVE TCP -> UseTcpLive");
            var conns = All<Eosat.MR.ConnectionUIManager>();
            Check(conns.Length == 2 && conns.All(c => c.hub && c.hostField), $"{conns.Length} Connection panels (MR screen + iPad) share one hub and field sync");
            foreach (var t in All<Eosat.MR.LocalSpaceTrail>()) Check(t.hub, t.name + " clears on reset (hub wired)");
            Check(All<GroundTrackOverlay>().All(g => g.spacecraft && g.spacecraft.hub), "VR ground track reaches the hub through its spacecraft");

            // French: every LocalizedText label must change, apart from names, units and numbers.
            var tag = new System.Text.RegularExpressions.Regex("<[^>]+>");
            // Labels made only of names, units, numbers and protocol words are the same in French.
            var neutralWords = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "EOSAT", "MET", "UTC", "GMST", "ECI", "LVLH", "AOCS", "ID", "OK", "X", "Y", "Z", "A", "B", "Hz", "km", "m", "s", "h", "ms",
                "N", "S", "E", "W", "MR", "VR", "IP", "TCP", "WEBSOCKET", "WS", "OPS", "wss", "ops", "c", "o", "vr", "live", "FRANÇAIS", "NADIR", "CONTACTS",
                "INUVIK", "SVALBARD", "O'HIGGINS", "IQALUIT", "TROLL", "SIMULATION", "AOS", "LOS"
            };
            var word = new System.Text.RegularExpressions.Regex("[A-Za-zÀ-ÿ']+");
            bool Neutral(string text)
            {
                foreach (System.Text.RegularExpressions.Match m in word.Matches(text)) if (!neutralWords.Contains(m.Value)) return false;
                return true;
            }
            bool wasFrench = LocalizationManager.IsFrench;
            LocalizationManager.SetFrench(true);
            int missing = 0;
            try
            {
                foreach (var lt in All<LocalizedText>())
                {
                    string en = !string.IsNullOrEmpty(lt.english) ? lt.english
                              : lt.GetComponent<UnityEngine.UI.Text>() ? lt.GetComponent<UnityEngine.UI.Text>().text
                              : lt.GetComponent<TextMesh>() ? lt.GetComponent<TextMesh>().text : "";
                    string plain = tag.Replace(en ?? "", "").Trim();
                    if (plain.Length == 0 || Neutral(plain)) continue;
                    if (LocalizationManager.Tr(en) == en) { missing++; if (missing <= 40) sb.Append("  FR?  ").Append(lt.name).Append(": ").Append(plain.Replace("\n", " | ")).Append('\n'); }
                }
            }
            finally { LocalizationManager.SetFrench(wasFrench); }
            Check(missing == 0, missing + " label(s) without a French translation");
            sb.Insert(0, problems == 0 ? "ALL OK " : problems + " PROBLEM(S) ");
            return sb.ToString();
        }

        /// <summary>First channel-2 frame of the kit sample (95 % SoC, discharging), or null when the file is missing.</summary>
        static string SamplePowerJson()
        {
            string file = Path.Combine(Application.streamingAssetsPath, SampleReplayFeed.PowerFile);
            if (!File.Exists(file)) return null;
            foreach (string line in File.ReadLines(file)) if (line.Contains("\"power\":{")) return line;
            return null;
        }
        static PowerSample SamplePower() => PowerSample.TryParse(SamplePowerJson() ?? "", 0f, out var p, out _) ? p : null;

        [MenuItem("EOSAT/Test Parser With Client Sample File")]
        public static void Run()
        {
            SelfTests();
            // Antenna with only the "deployed" bool (no state string) must still drive the animation.
            const string boolOnly = "{\"type\":\"state\",\"orbit\":{\"pos_eci_km\":[6871,0,0]},\"attitude\":{\"q_body_to_eci\":[0,0,0,1]},\"deploy\":{\"antenna\":{\"deployed\":true}}}";
            Debug.Assert(TelemetryParser.TryParse(boolOnly, true, out var bs, out _) && bs.antenna == AntennaState.Deployed, "[EOSAT test] antenna 'deployed' bool fallback FAILED");
            const string pct = "{\"type\":\"state\",\"orbit\":{\"pos_eci_km\":[6871,0,0]},\"attitude\":{\"q_body_to_eci\":[0,0,0,1]},\"deploy\":{\"antenna\":{\"state\":\"DEPLOYING\",\"percent\":45}}}";
            Debug.Assert(TelemetryParser.TryParse(pct, true, out var ps, out _) && ps.hasAntennaFraction && Mathf.Approximately(ps.antennaFraction, 0.45f), "[EOSAT test] antenna percent parse FAILED");
            string lang = LocalizationManager.Language;
            LocalizationManager.SetLanguage(LocalizationManager.French);
            Debug.Assert(LocalizationManager.Tr("<b>CONNECTION</b> ON") == "<b>CONNEXION</b> ACTIVÉ", "[EOSAT test] French translation FAILED: " + LocalizationManager.Tr("<b>CONNECTION</b> ON"));
            LocalizationManager.SetLanguage(lang);

            string path = File.Exists(DefaultPath) ? DefaultPath
                : EditorUtility.OpenFilePanel("Pick sample_vr_frames.ndjson", "", "ndjson");
            if (string.IsNullOrEmpty(path)) return;

            int good = 0, ignored = 0, bad = 0, nadirRows = 0, nadirOk = 0;
            int antennaChanges = 0, eclipseChanges = 0, pyChanges = 0, myChanges = 0;
            float altMin = float.MaxValue, altMax = float.MinValue;
            string firstError = null;
            TelemetrySample first = null, prev = null;
            var log = new StringBuilder();

            foreach (string line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (!TelemetryParser.TryParse(line, true, out var s, out var err, out bool ign))
                {
                    if (ign) ignored++; else { bad++; firstError ??= err; }
                    continue;
                }
                good++;
                first ??= s;

                float alt = s.posEciKm.magnitude - (s.earthRadiusKm > 0 ? s.earthRadiusKm : (float)EciMath.EarthRadiusKm);
                altMin = Mathf.Min(altMin, alt); altMax = Mathf.Max(altMax, alt);

                // Attitude check through the same ECI -> Unity conversion the scene uses (every frame, tumbling too):
                // the simulator's Earth direction in body axes, rotated by our Unity quaternion, must point at Earth.
                if (s.hasEarthDirBody)
                {
                    nadirRows++;
                    Quaternion q = EciMath.EciQuatToUnity(s.qw, s.qx, s.qy, s.qz);
                    Vector3 earthLocal = EciMath.EciToUnity(s.earthDirBody);     // body axes -> Unity local axes (same swap)
                    Vector3 nadir = -EciMath.EciToUnity(s.posEciKm).normalized;
                    if (Vector3.Dot(q * earthLocal, nadir) > 0.9999f) nadirOk++;
                }

                if (prev != null)
                {
                    if (s.antenna != prev.antenna) { antennaChanges++; log.AppendLine($"  {Utc(s)}  antenna -> {s.antenna}"); }
                    if (s.eclipse != prev.eclipse) { eclipseChanges++; log.AppendLine($"  {Utc(s)}  eclipse -> {s.eclipse}"); }
                    if (Step(prev.wingPyFraction, s.wingPyFraction)) { pyChanges++; log.AppendLine($"  {Utc(s)}  +Y wing {s.wingPyFraction:P0}"); }
                    if (Step(prev.wingMyFraction, s.wingMyFraction)) { myChanges++; log.AppendLine($"  {Utc(s)}  -Y wing {s.wingMyFraction:P0}"); }
                    if (s.aocsMode != prev.aocsMode) log.AppendLine($"  {Utc(s)}  AOCS {prev.aocsMode} -> {s.aocsMode} ({s.pointing})");
                }
                prev = s;
            }

            bool pass = good > 0 && bad == 0 && antennaChanges >= 1 && eclipseChanges >= 2
                        && pyChanges >= 1 && myChanges >= 1 && nadirRows > 0 && nadirOk == nadirRows
                        && altMax - altMin < 1f;

            string summary =
                $"{(pass ? "PASS" : "FAIL")}  {Path.GetFileName(path)}\n" +
                $"State frames parsed: {good}   ignored (hello): {ignored}   rejected: {bad}" + (firstError != null ? $" (first: {firstError})" : "") + "\n" +
                (first != null ? $"Row 1: {Utc(first)}  pos [{first.posEciKm.x:F3}, {first.posEciKm.y:F3}, {first.posEciKm.z:F3}] km  " +
                                 $"q(w,x,y,z) [{first.qw:F7}, {first.qx:F7}, {first.qy:F7}, {first.qz:F7}]\n" : "") +
                $"Altitude {altMin:F3} to {altMax:F3} km (expect 500.927 constant)\n" +
                $"Attitude check: {nadirOk}/{nadirRows} frames rotate the sim's Earth direction onto Earth (dot > 0.9999)\n" +
                $"Events:\n{log}";

            if (pass) Debug.Log("[EOSAT test] " + summary); else Debug.LogError("[EOSAT test] " + summary);
            EditorUtility.DisplayDialog("EOSAT parser test: " + (pass ? "PASS" : "FAIL"),
                summary.Length > 1500 ? summary.Substring(0, 1500) + "\n... (full log in Console)" : summary, "OK");
        }

        static bool Step(float a, float b) => (a < 0.001f && b >= 0.001f) || (a < 0.999f && b >= 0.999f);

        static string Utc(TelemetrySample s) => s.hasTime ? EciMath.FormatUtc(s.unixTime) : "seq " + s.seq;
    }
}
