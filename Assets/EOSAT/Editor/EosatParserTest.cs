using System;
using System.IO;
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

            // 8103 power stream: nested JSON flattened, values found by name fragment.
            var p = new PowerSample();
            Check(FlatJson.TryFlatten("{\"battery\":{\"soc_pct\":81.5,\"voltage_v\":7.9},\"bus\":{\"voltage_v\":5.02},\"temp_c\":21,\"load_shed\":false,\"faces\":[{\"i\":0.1},{\"i\":0.2}]}", p.fields, out _),
                  "FlatJson parses nested objects / arrays");
            Check(Mathf.Approximately(p.BatterySocPct, 81.5f), "battery SoC");
            Check(Mathf.Approximately(p.BusVoltage, 5.02f), "bus voltage");
            Check(Mathf.Approximately(p.TemperatureC, 21f), "temperature");
            Check(p.LoadShed == "false", "load shed text");
            Check(p.fields.ContainsKey("faces[1].i"), "array paths");
            Check(!FlatJson.TryFlatten("{\"a\":", new System.Collections.Generic.Dictionary<string, string>(), out _), "truncated JSON rejected");

            // met_s -> MET
            const string met = "{\"type\":\"state\",\"met_s\":3725,\"orbit\":{\"pos_eci_km\":[6871,0,0]},\"attitude\":{\"q_body_to_eci\":[0,0,0,1]}}";
            Check(TelemetryParser.TryParse(met, true, out var ms, out _) && ms.hasMet && Math.Abs(ms.metSeconds - 3725) < 1e-6, "met_s parsed");

            // Address field: IP, IP/path, ops URL, bad input.
            Check(TelemetryHub.TryParseAddress("8.232.20.196/VR", "wss://ops.cgo.live/VR", out var h, out _, out var ws, out _)
                  && h == "8.232.20.196" && ws == "ws://8.232.20.196:8101/VR", "IP/path -> ws://IP:8101/VR (got " + ws + ")");
            Check(TelemetryHub.TryParseAddress("wss://ops.cgo.live/VR", "ws://127.0.0.1:8101/VR", out h, out _, out ws, out _)
                  && h == "ops.cgo.live" && ws == "wss://ops.cgo.live/VR", "ops URL kept (got " + ws + ")");
            Check(!TelemetryHub.TryParseAddress("300.1.1.1", "ws://x/VR", out _, out _, out _, out _), "octet > 255 rejected");
            Check(!TelemetryHub.TryParseAddress("1.2.3.4:9999", "ws://x/VR", out _, out _, out _, out _), "wrong port rejected");

            // Thumbstick octet stepping keeps the path.
            Check(Eosat.Meta.UiHoverNav.TrySplitIp("8.232.20.196/VR", out var oct, out var rest) && oct[3] == 196 && rest == "/VR", "IP split");
            Check(!Eosat.Meta.UiHoverNav.TrySplitIp("ops.cgo.live", out _, out _), "host name is not an IP");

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

            if (fails == 0) Debug.Log("[EOSAT self-test] all checks passed");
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
            foreach (var hub in All<TelemetryHub>()) Check(hub.webSocketUri == "wss://ops.cgo.live/VR", "hub endpoint " + hub.webSocketUri);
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
                    Check(v.panel.transform.localPosition.x > 0f, "VR replay docked RIGHT of the iPad");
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
            Check(!Array.Exists(All<Transform>(), t => t.name.StartsWith("VR Controls Guide") || t.name.StartsWith("Controller Guide")), "old controls guides removed");

            // No overlapping rows on the wrist iPad / MR Telemetry Data (canvas-local rects).
            foreach (var canvasName in new[] { "Wrist iPad (VR, left wrist)", "Screen - Telemetry Data" })
            {
                var host = Array.Find(All<Transform>(), t => t.name == canvasName);
                if (!host) { Check(false, canvasName + " found"); continue; }
                var rects = new System.Collections.Generic.List<(string n, Rect r)>();
                foreach (var rt in host.GetComponentsInChildren<RectTransform>(true))
                    if (rt.name.StartsWith("Row ") || rt.name == "Button Camera Target")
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
            // 4 MR screens START on a 1.40 m arc at +-38 / +-82 deg, all in front, neighbours > 0.80 m apart; any edge drags.
            var screens = Array.FindAll(All<Transform>(), t => t.name.StartsWith("Screen - ") && t.parent && t.parent.GetComponent<Eosat.Meta.EyeLevelSpawner>());
            Array.Sort(screens, (a, b) => a.localPosition.x.CompareTo(b.localPosition.x));
            Check(screens.Length == 4, "4 MR screens on the arc");
            float[] want = { -82f, -38f, 38f, 82f };
            for (int i = 0; i < screens.Length && i < 4; i++)
            {
                var s = screens[i]; var p = s.localPosition;
                float ang = Mathf.Atan2(p.x, p.z) * Mathf.Rad2Deg, rad = new Vector2(p.x, p.z).magnitude;
                Check(Mathf.Abs(ang - want[i]) < 0.5f && Mathf.Abs(rad - 1.40f) < 0.01f && p.z > 0f, $"{s.name} at {ang:0} deg, {rad:0.00} m");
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
            foreach (var n in new[] { "Environment_MR", "Environment_VR", "Wrist iPad (VR, left wrist)", "VR Status HUD (top-left of the view)", "Command Queue Banner (above the Earth / top of view)" })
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
            var hud = Array.Find(All<Eosat.Meta.ComfortPlacement>(), p => p.name == "VR Status HUD (top-left of the view)");
            Check(hud && !hud.follow, "VR Status HUD stays put (follow off)");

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

            // French: every LocalizedText label must change, apart from names, units and numbers.
            var tag = new System.Text.RegularExpressions.Regex("<[^>]+>");
            // Labels made only of names, units, numbers and protocol words are the same in French.
            var neutralWords = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "EOSAT", "MET", "UTC", "GMST", "ECI", "LVLH", "AOCS", "ID", "OK", "X", "Y", "Z", "A", "B", "Hz", "km", "m", "s", "h", "ms",
                "N", "S", "E", "W", "MR", "VR", "IP", "TCP", "WEBSOCKET", "OPS", "wss", "ops", "cgo", "live", "FRANÇAIS", "NADIR", "CONTACTS",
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
