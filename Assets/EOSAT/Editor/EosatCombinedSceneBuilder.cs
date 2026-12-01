using System.Collections.Generic;
using System.Linq;
using Eosat.Meta;
using Eosat.MR;
using Oculus.Interaction;
using Oculus.Interaction.DistanceReticles;
using Oculus.Interaction.Editor.QuickActions;
using Oculus.Interaction.Surfaces;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Eosat.EditorTools
{
    /// <summary>
    /// EOSAT > Build Combined Scene (MR tabletop + VR orbit)
    /// Builds Assets/Scenes/EOSAT_Combined.unity from the two existing scenes (both are left untouched):
    ///
    ///   Systems                       Telemetry (ONE shared hub), EventSystem, Deployables Control, Environment Switcher (B / Y)
    ///   VR Orbit Rig                  OrbitalViewerLocomotion (off in MR, rig at room origin)
    ///     OVRCameraRig (passthrough)  the ONLY camera rig
    ///     Play Space Layout           placed on the user at start (EyeLevelSpawner); stays with the player in both modes
    ///       Screen - Connection / Data Table / Flight Map / Telemetry Data   (MR only; 1.40 m arc, free placement, any edge drags)
    ///     TrackingSpace > Start Menu (MR launch card)   (the only thing shown until START TABLETOP / START ORBIT)
    ///     Left / RightHandAnchor > Controller Button Callouts   (both modes; Controls toggles show / hide)
    ///     LeftHandAnchor > Wrist iPad           (VR only: telemetry, deploy toggles, camera target, Connections; Replay docked right)
    ///   Environment_MR                White Platform, Globe Anchor (placement + Move Ring drag) > Globe Pivot (spin in place, mini Sun)
    ///   Environment_VR                VR Earth, Spacecraft, Sun
    /// </summary>
    public static class EosatCombinedSceneBuilder
    {
        const string MrPath = "Assets/Scenes/EOSAT_MR_Tabletop.unity";
        const string VrPath = "Assets/Scenes/EOSAT_Visualization.unity";
        public const string OutPath = "Assets/Scenes/EOSAT_Combined.unity";

        // Comfort: screens sit 0.9 m away (inside the 0.65-0.95 m focal range) and are scaled so every font keeps
        // a slightly LARGER angular size than the old 1.05 m-wide screens at 1.5 m.
        // Screen size: 1000 x 640 px at 0.82 mm per px = 0.82 x 0.52 m (Pass 7: +14 % angular text size).
        public const float ScreenW = 1000f, ScreenH = 640f, Px = 0.00082f;
        // Flight Map: wider canvas for the detailed layout (time, passes, link, map, plan strip, budgets).
        public const float MapW = 1600f, MapH = 940f, MapPx = 0.00062f;          // 0.99 x 0.58 m
        const float GlobeScale = 3.5f;          // Earth radius 0.12 m -> 0.42 m (84 cm across)
        const float GlobeSwingGain = 2.25f;     // RotateInPlaceTransformer: degrees of Earth spin per degree of hand swing (laser + near grab)
        const float EarthDistance = 1.2f;       // metres in front of the eyes
        public const float ScreenRadius = 1.48f; // screens START on an arc this far from the user (free placement after): neighbours ~1.1 m apart, clear of the globe
        // Telemetry Data screen: 1040 x 760 px at 0.76 mm per px = 0.79 x 0.58 m (readout, power meter, antenna bar).
        public const float TeleW = 1040f, TeleH = 760f, TelePx = 0.00076f;

        static readonly Color PanelBg = new Color(0.07f, 0.08f, 0.10f, 0.97f);
        static readonly Color BoxBg = new Color(0.13f, 0.15f, 0.18f, 1f);
        static readonly Color Idle = new Color(0.25f, 0.28f, 0.33f, 1f);
        static readonly Color Accent = new Color(0.2f, 0.75f, 1f, 1f);
        static readonly Color TextCol = new Color(0.92f, 0.94f, 0.97f, 1f);
        static readonly Color Dim = new Color(0.62f, 0.67f, 0.74f, 1f);

        [MenuItem("EOSAT/Build Combined Scene (MR tabletop + VR orbit)")]
        public static void Menu() => Debug.Log("[EOSAT Combined]\n" + Build());

        /// <summary>Batch (-executeMethod): import v3 CAD, refit both source scenes, build the combined scene, self-tests + audit. Exit code 1 on any error.</summary>
        public static void BatchPass2()
        {
            int errors = 0;
            void Count(string msg, string stack, LogType t) { if (t == LogType.Error || t == LogType.Exception || t == LogType.Assert) errors++; }
            Application.logMessageReceived += Count;
            try
            {
                Debug.Log("[EOSAT Pass 2] import: " + EosatV3CadImporter.Import());
                foreach (var path in new[] { VrPath, MrPath })
                {
                    EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    Debug.Log($"[EOSAT Pass 2] {path}: " + EosatSatelliteModel.UpdateOpenScene());
                }
                Debug.Log("[EOSAT Combined]\n" + Build());
                EosatParserTest.SelfTests();
                string audit = EosatParserTest.Audit();
                if (!audit.StartsWith("ALL OK")) Debug.LogError(audit); else Debug.Log(audit);
                Debug.Log("[EOSAT Pass 2] build target: " + EditorUserBuildSettings.activeBuildTarget);
            }
            catch (System.Exception e) { Debug.LogException(e); }
            finally { Application.logMessageReceived -= Count; }
            Debug.Log($"[EOSAT Pass 2] done, {errors} error(s)");
            EditorApplication.Exit(errors == 0 ? 0 : 1);
        }

        public static string Build()
        {
            var log = new List<string>();

            // Start from the MR scene, immediately re-pointed at the new path so the original is never saved over.
            var scene = EditorSceneManager.OpenScene(MrPath, OpenSceneMode.Single);
            EditorSceneManager.SaveScene(scene, OutPath);
            var vrScene = EditorSceneManager.OpenScene(VrPath, OpenSceneMode.Additive);
            SceneManager.SetActiveScene(scene);

            GameObject Find(Scene s, string name) => s.GetRootGameObjects().FirstOrDefault(g => g.name == name);
            GameObject Root(string name) { var g = new GameObject(name); SceneManager.MoveGameObjectToScene(g, scene); return g; }
            void Put(GameObject go, GameObject parent, string rename = null)
            {
                if (!go) { log.Add("MISSING: " + (rename ?? "?")); return; }
                if (go.scene != scene) SceneManager.MoveGameObjectToScene(go, scene);
                go.transform.SetParent(parent.transform, true);
                if (rename != null) go.name = rename;
            }

            var systems = Root("Systems");
            var orbitRig = Root("VR Orbit Rig");
            var envMR = Root("Environment_MR");
            var envVR = Root("Environment_VR");

            // ---------- MR side ----------
            var rigGo = Find(scene, "OVRCameraRig (passthrough)");
            Put(rigGo, orbitRig);
            rigGo.transform.localPosition = Vector3.zero; rigGo.transform.localRotation = Quaternion.identity;
            var mrTelemetry = Find(scene, "Telemetry");
            Put(mrTelemetry, systems);
            var hub = mrTelemetry.GetComponent<TelemetryHub>();
            hub.historySeconds = TelemetryHub.MaxBufferSeconds;   // 7 s smoothing buffer only; no loading screen, straight to live
            hub.port = TelemetryHub.TcpStatePort;                 // TCP only: state 8100, power 8102, requests 8104
            hub.teamId = "T13"; hub.sendStatusHeartbeat = true;   // 1 Hz §7 status on channel 1
            hub.source = DataSource.SimulatedLocal;               // Start Menu default; LIVE TCP switches to the simulator
            foreach (var feed in Object.FindObjectsByType<SampleReplayFeed>(FindObjectsInactive.Include)) { feed.fileName = SampleReplayFeed.PowerFile; EditorUtility.SetDirty(feed); }
            hub.staleAfterSeconds = TelemetryHub.PredictedAfterSeconds; hub.maxGapSeconds = TelemetryHub.PredictedAfterSeconds;
            EditorUtility.SetDirty(hub);
            Put(Find(scene, "EventSystem"), systems);
            Put(Find(scene, "Sun Light"), envMR, "Sun Light (MR)");
            var globe = Find(scene, "Globe Pivot");
            Put(globe, envMR);
            Put(Find(scene, "Environment (Earth rotation + Sun)"), envMR, "Environment (MR Earth rotation + Sun)");
            var fallbackGo = Find(scene, "Desktop Fallback");
            Put(fallbackGo, envMR, "Desktop Fallback (MR, no headset)");
            foreach (var go in scene.GetRootGameObjects().Where(g => g.name.StartsWith("Passthrough Toggle") || g.name.StartsWith("Wrist Summon") || g.name.StartsWith("Floating Tablet")).ToList())
            { log.Add("Removed " + go.name); Object.DestroyImmediate(go); }

            // ---------- VR side ----------
            var vrTelemetry = Find(vrScene, "Telemetry");
            var xrOrigin = Find(vrScene, "XR Origin (orbit view)");
            Put(Find(vrScene, "Sun Light"), envVR, "Sun Light (VR)");
            Put(Find(vrScene, "Sun"), envVR, "Sun (VR)");
            var eci = Find(vrScene, "ECI Frame");
            Put(eci, envVR, "ECI Frame (VR Earth, 1 unit = 1000 km)");
            var vrSpacecraftGo = Find(vrScene, "Spacecraft");
            Put(vrSpacecraftGo, envVR, "Spacecraft (VR)");
            Put(Find(vrScene, "Environment"), envVR, "Environment (VR Earth rotation)");
            var hudGo = Find(vrScene, "HUD");
            Put(hudGo, envVR, "HUD (VR, replaced by the screens)");
            if (hudGo) hudGo.SetActive(false);

            // Re-point every reference from the VR scene's Telemetry to the shared one; drop refs into the old XRI rig.
            int remapped = 0, dropped = 0;
            foreach (var comp in envVR.GetComponentsInChildren<Component>(true))
            {
                if (!comp || comp is Transform) continue;
                var so = new SerializedObject(comp);
                var it = so.GetIterator();
                bool changed = false;
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference || !it.objectReferenceValue) continue;
                    var obj = it.objectReferenceValue;
                    var go = obj is Component c ? c.gameObject : obj as GameObject;
                    if (!go) continue;
                    if (go == vrTelemetry)
                    {
                        it.objectReferenceValue = obj is Component cc ? mrTelemetry.GetComponent(cc.GetType()) : (Object)mrTelemetry;
                        changed = true; remapped++;
                    }
                    else if (xrOrigin && go.transform.IsChildOf(xrOrigin.transform))
                    {
                        it.objectReferenceValue = null; changed = true; dropped++;
                    }
                }
                if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            }
            log.Add($"VR environment: {remapped} telemetry refs -> shared hub, {dropped} refs to the old XRI rig cleared");
            EditorSceneManager.CloseScene(vrScene, true);

            // ---------- Rig settings shared by both modes ----------
            var ovrManager = rigGo.GetComponent<OVRManager>();
            if (ovrManager) { ovrManager.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel; EditorUtility.SetDirty(ovrManager); }
            var centerT = rigGo.transform.Find("TrackingSpace/CenterEyeAnchor");
            var cam = centerT.GetComponent<Camera>();
            cam.nearClipPlane = 0.03f;
            cam.farClipPlane = 1000f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            EditorUtility.SetDirty(cam);
            var passLayer = rigGo.GetComponent<OVRPassthroughLayer>();
            RenderSettings.skybox = null;

            // ================= MR: big Earth at eye level, satellite ON its orbit =================
            foreach (var old in globe.GetComponents<PlaceInFrontOnStart>()) Object.DestroyImmediate(old);
            foreach (var old in globe.GetComponents<EyeLevelSpawner>()) Object.DestroyImmediate(old);
            // Globe Anchor = where the globe is (placement + Move Ring drag); Globe Pivot (child) = spin in place only.
            var anchor = new GameObject("Globe Anchor");
            anchor.transform.SetParent(envMR.transform, false);
            anchor.transform.SetPositionAndRotation(new Vector3(0f, 1.30f, EarthDistance), Quaternion.identity);
            // Ring interactions first, while the anchor has no other Grabbable / colliders below it to bind to.
            BuildGlobeMoveRing(anchor, MakeTransparent("COMBINED_WindowBorder", Color.white), log);
            globe.transform.SetParent(anchor.transform, false);
            globe.transform.localPosition = Vector3.zero; globe.transform.localRotation = Quaternion.identity;
            globe.transform.localScale = Vector3.one * GlobeScale;
            var spawner = anchor.AddComponent<EyeLevelSpawner>();
            // Upper-chest height (12 cm below the eyes). Placed only when a scene is launched from the Start Menu (headset on, looking ahead).
            SetProps(spawner, ("target", anchor.transform), ("head", centerT), ("forwardDistance", EarthDistance), ("heightOffset", -0.12f), ("rightOffset", 0f),
                              ("recenterInput", false), ("spawnOnStart", false));
            // Fixed size: no thumbstick zoom (EnvironmentSwitcher auto-finds a TabletopZoom, so none may exist).
            foreach (var z in Object.FindObjectsByType<TabletopZoom>(FindObjectsInactive.Include)) Object.DestroyImmediate(z);
            foreach (var icon in globe.GetComponentsInChildren<ReticleDataIcon>(true)) Object.DestroyImmediate(icon);
            // Rotate in place only: one transformer for one- and two-hand grabs; never moves or scales the globe.
            var globeGrab = globe.GetComponent<Grabbable>();
            foreach (var old in globe.GetComponents<ITransformer>().OfType<MonoBehaviour>().ToList()) Object.DestroyImmediate(old);
            var spin = globe.AddComponent<RotateInPlaceTransformer>();
            // The MR EarthController sits on the MR environment root; its earthBody is the globe's Earth.
            var mrEarth = envMR.GetComponentsInChildren<EarthController>(true).FirstOrDefault(e => e.earthBody && e.earthBody.IsChildOf(globe.transform));
            // Whole-system spin: the grab turns the Globe Pivot about its polar axis, so Earth, ground stations, orbit, satellite
            // and the miniature Sun all turn together (stations stay under their links). EarthController keeps true GMST inside.
            SetProps(spin, ("swingGain", GlobeSwingGain), ("viewer", centerT));
            // Serialized fields (warns in the Console if ISDK renames them) - Grabbable picks these up in Start.
            if (globeGrab) SetProps(globeGrab, ("_oneGrabTransformer", spin), ("_twoGrabTransformer", spin));
            log.Add("MR globe: fixed size and place; grab spins the whole system (Earth, stations, orbit, satellite, Sun) about the polar axis");
            // Laser / distance grab: back to each interaction's own ISDK provider (object rides rigidly on the ray).
            foreach (var mp in globe.GetComponents<MoveAtSourceProvider>()) Object.DestroyImmediate(mp);
            foreach (var ri in globe.GetComponentsInChildren<RayInteractable>(true)) { var p = ri.GetComponent<IMovementProvider>(); if (p != null) { ri.InjectOptionalMovementProvider(p); EditorUtility.SetDirty(ri); } }
            foreach (var dg in globe.GetComponentsInChildren<DistanceGrabInteractable>(true)) { var p = dg.GetComponent<IMovementProvider>(); if (p != null) { dg.InjectOptionalMovementProvider(p); EditorUtility.SetDirty(dg); } }
            foreach (var dh in globe.GetComponentsInChildren<Oculus.Interaction.HandGrab.DistanceHandGrabInteractable>(true)) { var p = dh.GetComponent<IMovementProvider>(); if (p != null) { dh.InjectOptionalMovementProvider(p); EditorUtility.SetDirty(dh); } }
            // No distance-grab magnet on the globe: its wide cone stole the pointer from nearby screens and buttons.
            int removedDistance = 0;
            foreach (var mb in globe.GetComponentsInChildren<MonoBehaviour>(true)
                         .Where(m => m is DistanceGrabInteractable || m is Oculus.Interaction.HandGrab.DistanceHandGrabInteractable).ToList())
            {
                if (!mb) continue;
                var go = mb.gameObject;
                if (go != globe) { Object.DestroyImmediate(go); removedDistance++; } else { Object.DestroyImmediate(mb); removedDistance++; }
            }
            var globeCol = globe.GetComponent<SphereCollider>();
            if (globeCol) { globeCol.radius = 0.12f; EditorUtility.SetDirty(globeCol); }          // exactly the Earth surface (0.42 m)
            // The distance grab was the globe's only remote grab: laser (ray) grab in its place, so Trigger on the globe spins it.
            bool addedRay = false;
            if (!globe.GetComponentInChildren<RayInteractable>(true)) { QuickActionsAPI.AddRayGrabInteraction(globe); addedRay = true; }
            foreach (var cs in globe.GetComponentsInChildren<ColliderSurface>(true)) if (globeCol) SetProps(cs, ("_collider", globeCol));
            // Laser grab point rides the ray at the globe's distance (ISDK's default starts it at the centre = no spin).
            var raySpin = globe.GetComponent<RayGlobeSpinProvider>();
            if (!raySpin) raySpin = globe.AddComponent<RayGlobeSpinProvider>();
            foreach (var ri in globe.GetComponentsInChildren<RayInteractable>(true))
            {
                ri.InjectOptionalMovementProvider(raySpin); EditorUtility.SetDirty(ri);
                var so = new SerializedObject(ri); var tb = so.FindProperty("_tiebreakerScore");
                if (tb != null) { tb.intValue = -10; so.ApplyModifiedPropertiesWithoutUndo(); }    // screens and buttons always win the ray
            }
            log.Add($"MR globe: {removedDistance} distance-grab interactable(s) removed, {(addedRay ? "ray grab added" : "ray grab kept")} (Earth-surface collider, tiebreaker -10), near-hand grab kept");

            var mrSc = globe.GetComponentsInChildren<SpacecraftController>(true).First();
            var vrSc = vrSpacecraftGo.GetComponent<SpacecraftController>();
            var overlay = globe.GetComponentInChildren<TelemetryOverlay>(true);
            // Older scenes serialized 60 s, which froze the orbit after a minute without data.
            foreach (var sc in new[] { mrSc, vrSc }) if (sc) { sc.maxPredictionSec = 5400f; EditorUtility.SetDirty(sc); }

            // Miniature Sun: always visible (was only shown with the Data overlay), 3 Earth radii out along the real Sun direction.
            foreach (var ms in envMR.GetComponentsInChildren<MrSunLight>(true))
            {
                ms.markerDistance = 0.9f;
                if (ms.sunMarker) ms.sunMarker.gameObject.SetActive(true);
                if (overlay && overlay.extraDataObjects != null && ms.sunMarker)
                    overlay.extraDataObjects = overlay.extraDataObjects.Where(g => g != ms.sunMarker.gameObject).ToArray();
                EditorUtility.SetDirty(ms);
                log.Add("MR miniature Sun: always on, " + ms.markerDistance + " m from the globe centre");
            }

            // Satellite model: off the "hovering above the globe" stand and onto the true orbital position.
            var hover = globe.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.StartsWith("Hovering EOSAT-1"));
            DeployablesAnimator mrAnim = null;
            if (hover)
            {
                foreach (var m in hover.GetComponents<DetailViewMirror>()) Object.DestroyImmediate(m);
                foreach (var c in hover.GetComponents<SatelliteDeployControl>()) Object.DestroyImmediate(c);
                mrAnim = hover.GetComponent<DeployablesAnimator>();
                Transform visuals = mrSc.visualRoot ? mrSc.visualRoot.transform : mrSc.transform;
                hover.SetParent(visuals, false);
                hover.localPosition = Vector3.zero; hover.localRotation = Quaternion.identity; hover.localScale = Vector3.one;
                hover.name = "EOSAT-1 model (on orbit, attitude + deployables)";
                var model = hover.Find("Model");
                if (model) { model.localScale = Vector3.one * 0.04f; model.gameObject.SetActive(true); }   // ~3.7 cm body: clears the surface at true altitude
                // Body X / Y / Z axes (red / green / blue); they turn with the telemetry quaternion the controller writes.
                var axesGo = new GameObject("Body Axes (quaternion, X red / Y green / Z blue)");
                axesGo.transform.SetParent(hover, false);
                var axes = axesGo.AddComponent<QuaternionAxesGizmo>();
                axes.length = 0.03f; axes.width = 0.0015f;
                axesGo.AddComponent<AxesToggle>();
                log.Add("Satellite model moved from the hover stand onto the orbiting spacecraft (true altitude)");
            }
            var leader = globe.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.StartsWith("Leader"));
            if (leader) { if (overlay) overlay.leaderLine = null; Object.DestroyImmediate(leader.gameObject); }

            // Orbit trail: world-space TrailRenderer -> local-space, clamped trail.
            var oldTrail = mrSc.GetComponent<TrailRenderer>();
            var trailGo = new GameObject("Orbit Trail (local space, clamped)");
            trailGo.transform.SetParent(mrSc.transform.parent, false);
            var line = trailGo.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.sharedMaterial = oldTrail ? oldTrail.sharedMaterial : AssetDatabase.GetBuiltinExtraResource<Material>("Sprites-Default.mat");
            line.widthCurve = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(1f, 1f));
            line.widthMultiplier = 0.004f;
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.85f, 0.2f), 0f), new GradientColorKey(new Color(1f, 0.85f, 0.2f), 1f) },
                         new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 1f) });
            line.colorGradient = grad;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.numCapVertices = 2;
            var localTrail = trailGo.AddComponent<LocalSpaceTrail>();
            localTrail.target = mrSc.transform; localTrail.frame = mrSc.transform.parent; localTrail.hub = mrSc.hub;
            if (oldTrail) { mrSc.trail = null; Object.DestroyImmediate(oldTrail); EditorUtility.SetDirty(mrSc); }
            log.Add("MR trail: TrailRenderer (world space, 60 s) replaced by LocalSpaceTrail (40 s / 200 points, moves with the globe)");
            // X-ray: yellow dot + ghost orbit drawn ONLY where the satellite / orbit is behind the solid MR Earth (ZTest Greater).
            BuildXray(mrSc, line, globe, mrEarth, log);

            // White platform to walk on (MR only).
            var platform = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            platform.name = "White Platform (MR floor)";
            Object.DestroyImmediate(platform.GetComponent<Collider>());
            platform.transform.SetParent(envMR.transform, false);
            platform.transform.localPosition = new Vector3(0f, -0.01f, 0.6f);
            platform.transform.localScale = new Vector3(4.4f, 0.01f, 4.4f);               // 2.2 m radius
            platform.GetComponent<Renderer>().sharedMaterial = MakeLit("COMBINED_WhitePlatform", new Color(0.95f, 0.95f, 0.95f), 0f, 0.2f);
            platform.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var platSpawner = platform.AddComponent<EyeLevelSpawner>();
            SetProps(platSpawner, ("target", platform.transform), ("head", centerT), ("forwardDistance", 0.6f), ("heightOffset", -0.01f), ("placeOnFloor", true), ("recenterInput", false),
                                  ("spawnOnStart", false));   // placed by the globe's spawner, same frame

            // ================= Deployables: one control for the MR and the VR model =================
            var vrAnim = vrSpacecraftGo.GetComponent<DeployablesAnimator>();
            if (vrSc) { vrSc.deployables = null; EditorUtility.SetDirty(vrSc); }     // was written every frame from telemetry, wiping manual toggles
            var deployGo = new GameObject("Deployables Control (antenna + solar panels)");
            deployGo.transform.SetParent(systems.transform, false);
            var deploy = deployGo.AddComponent<SatelliteDeployControl>();
            deploy.deployables = mrAnim; deploy.mirrors = vrAnim ? new[] { vrAnim } : new DeployablesAnimator[0];
            deploy.hub = hub; deploy.followTelemetry = true;
            // v3 SolidWorks model on both spacecraft: Panel A (+x) follows wing_py, Panel B (-x) follows wing_my, antenna.
            foreach (var a in new[] { mrAnim, vrAnim })
            {
                if (!a) continue;
                var container = EosatV3CadImporter.ContainerOf(a);
                if (container) EosatV3CadImporter.Apply(container, a); else log.Add("MISSING: model container for " + a.name);
                a.antennaDeploySeconds = 0.25f;                     // matches the C# default (older scenes serialized 5 s)
                EditorUtility.SetDirty(a);
            }
            if (overlay) { overlay.deploy = deploy; EditorUtility.SetDirty(overlay); }
            log.Add("Deployables: one control drives MR model" + (vrAnim ? " + VR model" : "") + "; Panel A / B follow telemetry only, commands queue to the Flight Commander");

            // ================= Play-space layout: screens, slots, VR console =================
            var layout = new GameObject("Play Space Layout (placed on the user at start)");
            layout.transform.SetParent(orbitRig.transform, false);
            layout.transform.localPosition = new Vector3(0f, 1.45f, 0f);
            var layoutSpawner = layout.AddComponent<EyeLevelSpawner>();
            // Screen centres at eye level: no looking down.
            SetProps(layoutSpawner, ("target", layout.transform), ("head", centerT), ("forwardDistance", 0f), ("heightOffset", 0f), ("recenterInput", false),
                                    ("spawnOnStart", false));
            // One spawn for globe, screen arc and platform: the globe's spawner places all three from the same head pose.
            var spso = new SerializedObject(spawner);
            var followers = spso.FindProperty("syncFollowers");
            followers.arraySize = 2;
            followers.GetArrayElementAtIndex(0).objectReferenceValue = layoutSpawner;
            followers.GetArrayElementAtIndex(1).objectReferenceValue = platSpawner;
            spso.ApplyModifiedPropertiesWithoutUndo();

            var frameMat = MakeTransparent("COMBINED_WindowBorder", Color.white);       // alpha comes from WindowHoverBorder
            // Button callouts on both controllers (both modes); the Controls rows on the iPad and Telemetry Data toggle them.
            var callouts = BuildControllerCallouts(rigGo.transform.Find("TrackingSpace/LeftHandAnchor"), rigGo.transform.Find("TrackingSpace/RightHandAnchor"), centerT);

            // Free placement, no snap slots: the screens START on a 1.40 m arc (far enough back to pull any of them closer).
            // Far left Connection (-82), inner left Data Table (-38), inner right Flight Map (+38), far right Telemetry Data (+82);
            // neighbours 44 deg apart = 1.05 m chord, all in front (z > 0), well clear of the 0.42 m globe 1.20 m ahead.
            Pose Arc(float deg) { var yaw = Quaternion.Euler(0f, deg, 0f); return new Pose(yaw * Vector3.forward * ScreenRadius, yaw); }

            var screens = new List<GameObject>();
            // Screen 1 - Connection
            var s1 = BuildScreen("Screen - Connection", layout.transform, Arc(-82f), frameMat, out var c1);
            var conn = BuildConnectionUI(c1, hub);
            AddOverlay(c1, hub, mrSc, 0.55f);
            // Screen 2 - Flight Map
            var s2 = BuildScreen("Screen - Flight Map", layout.transform, Arc(38f), frameMat, out var c2, MapW, MapH, MapPx);
            BuildFlightMapUI(c2, hub, mrSc, vrSc);
            AddOverlay(c2, hub, mrSc, 0.8f);
            // Replay (session log scrubber) - grabbable pop-up window, opened from the Data Table / iPad.
            var trackingSpace = rigGo.transform.Find("TrackingSpace");
            var replay = BuildReplayPanel(layout.transform, systems.transform, hub, deploy, out var mrReplayPanel);
            // Screen 3 - Telemetry Data
            var s3 = BuildScreen("Screen - Telemetry Data", layout.transform, Arc(82f), frameMat, out var c3, TeleW, TeleH, TelePx);
            var tabletUi = BuildTelemetryUI(c3, hub, overlay, deploy, replay, callouts);
            foreach (var r in c3.GetComponentsInChildren<TelemetryReadoutUI>(true)) { r.spacecraft = mrSc; EditorUtility.SetDirty(r); }
            AddOverlay(c3, hub, mrSc, 0.8f);
            LanguageRow(c1, 724, 18, 240, 64);
            // Screen 0 - Data Table (connection + live key / value pairs at 1 Hz), taller for the extra rows
            var s0 = BuildScreen("Screen - Data Table", layout.transform, Arc(-38f), frameMat, out var c0, ScreenW, 820f, Px);
            BuildDataTableUI(c0, hub, deploy, replay);
            AddOverlay(c0, hub, mrSc, 0.55f);
            screens.AddRange(new[] { s0, s1, s2, s3 });
            foreach (var c in new[] { c0, c1, c2, c3 })
            {
                QuickActionsAPI.AddRayCanvasInteraction(c.gameObject);
                QuickActionsAPI.AddPokeCanvasInteraction(c.gameObject);
                // Laser anywhere on the window fades its white border in.
                var hb = c.GetComponentInParent<WindowHoverBorder>(true);
                hb.contentInteractables = c.GetComponentsInChildren<IInteractableView>(true).OfType<MonoBehaviour>().ToArray();
                EditorUtility.SetDirty(hb);
            }
            log.Add($"Screens: Data Table / Connection / Flight Map ({MapW * MapPx:0.00} x {MapH * MapPx:0.00} m) / Telemetry Data ({TeleW * TelePx:0.00} x {TeleH * TelePx:0.00} m) start on a {ScreenRadius} m arc (+-38 / +-82 deg); " +
                    "no snap slots; laser or hand on ANY edge drags (4 ray grabs per screen), always upright; white border fades in on hover");

            // ---------- VR scene extras: translucent Earth, ground track, Earth vector, axes toggle ----------
            var vrEarth = envVR.GetComponentInChildren<EarthController>(true);
            VrSceneExtras(vrEarth, vrSc, vrSpacecraftGo, log);
            // Vectors shorter than the 0.494-unit altitude; no 3D quaternion text; roll / pitch / yaw on the body axes.
            foreach (var sv in vrSpacecraftGo.GetComponentsInChildren<SunVector>(true)) { sv.length = 0.36f; EditorUtility.SetDirty(sv); }
            foreach (var ag in vrSpacecraftGo.GetComponentsInChildren<AttitudeGuides>(true)) { ag.travelLength = 0.36f; ag.showQuaternionGuide = false; EditorUtility.SetDirty(ag); }
            // VR: no 3D "X ROLL / Y PITCH / Z YAW" text over the spacecraft (roll / pitch / yaw stay on the status HUD and iPad);
            // the RGB body-axis lines stay, toggled by AxesToggle.
            foreach (var r in vrSpacecraftGo.GetComponentsInChildren<RollAxisDisplay>(true)) Object.DestroyImmediate(r);
            int hiddenLabels = 0;
            foreach (var tm in vrSpacecraftGo.GetComponentsInChildren<TextMesh>(true))
                if (tm.name == "Label X" || tm.name == "Label Y" || tm.name == "Label Z") { tm.gameObject.SetActive(false); hiddenLabels++; }
            if (mrSc && !mrSc.GetComponent<RollAxisDisplay>()) mrSc.gameObject.AddComponent<RollAxisDisplay>().spacecraft = mrSc;
            log.Add($"Attitude: quaternion text off; VR body-axis labels hidden ({hiddenLabels}), no RollAxisDisplay in VR; Sun / travel vectors 0.36 units");
            var axesUi = new GameObject("Axes Toggle (UI target)").AddComponent<AxesToggle>();
            axesUi.transform.SetParent(systems.transform, false);

            // ---------- VR orbit ----------
            var orbit = orbitRig.AddComponent<OrbitalViewerLocomotion>();
            SetProps(orbit, ("earthCenter", eci.transform), ("satellite", vrSpacecraftGo.transform), ("head", centerT),
                            ("spacecraft", vrSc), ("earth", vrEarth));
            orbit.enabled = false;

            // Controller navigation of any panel the ray hovers (sticks move between buttons / IP octets, A / X click).
            new GameObject("UI Hover Navigation (sticks + A / X on panels)").AddComponent<UiHoverNav>().transform.SetParent(systems.transform, false);

            // ================= VR: left-wrist iPad with docked Controls guide (above) + Replay =================
            var leftAnchor = rigGo.transform.Find("TrackingSpace/LeftHandAnchor");
            var ipad = BuildWristIpad(leftAnchor, hub, deploy, orbit, vrSc, replay, axesUi, callouts, out var ipadUi);
            foreach (var c in ipad.transform.parent.GetComponentsInChildren<Canvas>(true))
            {
                if (c.GetComponent<VrControlsLegend>()) continue;               // display-only: no ray / poke, never blocks the laser
                // Interactors live on CHILD objects of the canvas (QuickActions): a second pair made every click fire twice.
                if (c.GetComponentInChildren<PointableCanvas>(true) || c.transform.parent.GetComponentInParent<Canvas>(true) && c.transform.parent.GetComponentInParent<Canvas>(true) != c) continue;
                QuickActionsAPI.AddRayCanvasInteraction(c.gameObject);
                QuickActionsAPI.AddPokeCanvasInteraction(c.gameObject);
            }
            var ipadMount = ipad.transform.parent.parent.gameObject;             // Wrist iPad (VR, left wrist)
            ipadMount.SetActive(false);

            // Command banner (both modes): floats above the MR Earth, lazily follows the top of the view in VR. Never on the iPad.
            var banner = BuildCommandBanner(centerT, trackingSpace, anchor.transform, deploy);
            var startMenu = BuildStartMenu(trackingSpace, centerT, cam, hub);
            // Both Controls rows (MR Telemetry Data + wrist iPad) mirror the shared shown state on both controllers.
            var controlsRows = Object.FindObjectsByType<Toggle>(FindObjectsInactive.Include).Where(t => t.name == "Row Controls").ToArray();
            foreach (var co in rigGo.GetComponentsInChildren<ControllerButtonCallouts>(true)) { co.toggles = controlsRows; EditorUtility.SetDirty(co); }
            log.Add($"Controller callouts: {rigGo.GetComponentsInChildren<ControllerButtonCallouts>(true).Length} controllers, {controlsRows.Length} Controls toggles");
            log.Add("Added: 7 s smoothing buffer, Data Table, command banner, Replay (fixed MR console + VR panel beside the iPad), EN/FR, v3 CAD model (two panels), Simulation Mode, body axes toggle, UI stick navigation, controller button callouts");
            log.Add("VR: wrist iPad on LeftHandAnchor (above the controller ring); Controls guide docked above it; Replay takes its spot (iPad slides right)");

            // Any snap-back zones the Quick Actions may have added: screens must stay where they are released.
            foreach (var go in Object.FindObjectsByType<GameObject>(FindObjectsInactive.Include))
                if (go && go.name.StartsWith("ISDK_SnapZone")) Object.DestroyImmediate(go);

            // ---------- White rays ----------
            string rayMatPath = "Assets/EOSAT/Materials/EOSAT_WhiteRay.mat";
            var rayMat = AssetDatabase.LoadAssetAtPath<Material>(rayMatPath);
            if (!rayMat) { rayMat = new Material(Shader.Find("Interaction/OculusRayVisual")); AssetDatabase.CreateAsset(rayMat, rayMatPath); }
            rayMat.shader = Shader.Find("Interaction/OculusRayVisual");
            rayMat.SetColor("_Color", Color.white);
            rayMat.SetFloat("_Feather", 0f);
            EditorUtility.SetDirty(rayMat);
            int rays = 0;
            foreach (var rv in rigGo.GetComponentsInChildren<RayInteractorRayVisual>(true))
            {
                var so = new SerializedObject(rv);
                so.FindProperty("_hoverColor").colorValue = Color.white;
                so.FindProperty("_selectColor").colorValue = Color.white;
                so.FindProperty("_maxRayVisualLength").floatValue = 3f;
                so.FindProperty("_hideWhenNoInteractable").boolValue = false;
                so.FindProperty("_minRayVisualStartOffset").floatValue = 0.02f;
                so.ApplyModifiedPropertiesWithoutUndo();
                rv.transform.localScale = new Vector3(0.002f, 0.002f, rv.transform.localScale.z);
                var rend = so.FindProperty("_renderer").objectReferenceValue as Renderer;
                if (rend) { rend.sharedMaterial = rayMat; EditorUtility.SetDirty(rend); }
                EditorUtility.SetDirty(rv);
                rays++;
            }
            log.Add($"Rays: {rays} solid white lasers (2 mm, up to 3 m, always visible)");

            // ---------- Switcher ----------
            var swGo = new GameObject("Environment Switcher (B / Y)");
            swGo.transform.SetParent(systems.transform, false);
            var sw = swGo.AddComponent<EnvironmentSwitcher>();
            var sso = new SerializedObject(sw);
            sso.FindProperty("environmentVR").objectReferenceValue = envVR;
            sso.FindProperty("environmentMR").objectReferenceValue = envMR;
            sso.FindProperty("startMode").enumValueIndex = (int)EnvironmentSwitcher.Mode.MR;
            sso.FindProperty("orbitalLocomotion").objectReferenceValue = orbit;
            sso.FindProperty("tabletopZoom").objectReferenceValue = null;   // fixed-size Earth
            sso.FindProperty("centerEyeCamera").objectReferenceValue = cam;
            sso.FindProperty("passthroughLayer").objectReferenceValue = passLayer;
            // No skybox in VR: the procedural one drew its own sun disc (the "second sun") and a grey horizon. Space is black.
            sso.FindProperty("vrSkybox").objectReferenceValue = null;
            sso.FindProperty("mrSkybox").objectReferenceValue = EosatSpaceBackground.EnsureMaterial(out _);   // star field instead of grey when there is no passthrough
            sso.FindProperty("mrFloorPlatform").objectReferenceValue = platform;                              // auto-hidden while real-room passthrough is live
            // VR: wrist iPad only (the guide is shown from the iPad toggle and hides itself in MR). MR: the floating screens.
            SetArray(sso.FindProperty("vrOnlyObjects"), ipadMount);
            SetArray(sso.FindProperty("mrOnlyObjects"), s0, s1, s2, s3, mrReplayPanel);
            // Start Menu first: nothing else shows (and B / Y / V do nothing) until START TABLETOP or START ORBIT.
            sso.FindProperty("waitForStartMenu").boolValue = true;
            sso.FindProperty("mrPlacement").objectReferenceValue = spawner;
            SetArray(sso.FindProperty("sessionObjects"), banner);
            // RECENTER VIEW re-snaps the banner besides re-placing the MR layout / VR orbit.
            var snaps = sso.FindProperty("recenterSnaps");
            var snapList = new[] { banner }.Select(g => g.GetComponent<ComfortPlacement>()).Where(p => p).ToArray();
            snaps.arraySize = snapList.Length;
            for (int i = 0; i < snapList.Length; i++) snaps.GetArrayElementAtIndex(i).objectReferenceValue = snapList[i];
            sso.ApplyModifiedPropertiesWithoutUndo();
            foreach (var b in Object.FindObjectsByType<Button>(FindObjectsInactive.Include).Where(b => b.name == "Button Recenter View"))
            { UnityEventTools.AddPersistentListener(b.onClick, sw.RecenterCurrentView); EditorUtility.SetDirty(b); }
            startMenu.switcher = sw; EditorUtility.SetDirty(startMenu);
            tabletUi.switcher = sw; EditorUtility.SetDirty(tabletUi);
            ipadUi.switcher = sw; EditorUtility.SetDirty(ipadUi);
            log.Add("Switcher: waits for the Start Menu, then MR or VR; MR resets the rig to room space BEFORE showing MR; first MR places the globe on the gaze");

            // Desktop preview (no headset): nothing to pin to the view any more; screens are clickable with the mouse.
            var fb = fallbackGo ? fallbackGo.GetComponent<MrDesktopFallback>() : null;
            if (fb)
            {
                fb.cam = cam; fb.handTablet = null; fb.tabletCanvas = null; fb.desktopHint = null; fb.tablet = tabletUi; fb.connection = conn;
                fb.placer = null; fb.focus = null; fb.hideOnDesktop = null; fb.previewRoom = null;
                EditorUtility.SetDirty(fb);
            }

            // Saved state = Start Menu open: environments, screens, iPad and banner all off until a mode is launched.
            envMR.SetActive(false);
            envVR.SetActive(false);
            foreach (var go in new[] { s0, s1, s2, s3, banner }) go.SetActive(false);

            int rigs = Object.FindObjectsByType<OVRCameraRig>(FindObjectsInactive.Include).Length;
            int mains = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include).Count(c => c.CompareTag("MainCamera"));
            int listeners = Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include).Count(a => a.enabled);
            int dirLights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include).Count(l => l.type == LightType.Directional);
            int snapI = Object.FindObjectsByType<SnapInteractor>(FindObjectsInactive.Include).Length;
            int snapA = Object.FindObjectsByType<SnapInteractable>(FindObjectsInactive.Include).Length;
            log.Add($"Check: {rigs} OVRCameraRig, {mains} MainCamera, {listeners} AudioListener, {dirLights} directional lights (1 per environment), {snapI} SnapInteractors, {snapA} SnapInteractables");

            log.Add($"Localization: LocalizedText on {LocalizeStaticTexts()} static labels");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            var list = EditorBuildSettings.scenes.Where(s => s.path != OutPath).ToList();
            list.Insert(0, new EditorBuildSettingsScene(OutPath, true));
            EditorBuildSettings.scenes = list.ToArray();
            log.Add("Saved " + OutPath);
            return string.Join("\n", log);
        }

        // =====================================================================================
        // Screens, grab bars, slots
        // =====================================================================================

        static GameObject BuildScreen(string name, Transform parent, Pose start, Material frameMat, out Canvas canvas,
                                      float w = ScreenW, float h = ScreenH, float px = Px)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.SetLocalPositionAndRotation(start.position, start.rotation);
            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true; rb.useGravity = false; rb.interpolation = RigidbodyInterpolation.Interpolate;

            // Canvas
            var cgo = new GameObject("Canvas", typeof(RectTransform));
            cgo.transform.SetParent(root.transform, false);
            canvas = cgo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var scaler = cgo.AddComponent<CanvasScaler>(); scaler.dynamicPixelsPerUnit = 2f;
            cgo.AddComponent<GraphicRaycaster>();
            var crt = (RectTransform)cgo.transform;
            crt.sizeDelta = new Vector2(w, h);
            crt.localScale = Vector3.one * px;
            var bg = Stretch(crt, "Background"); Img(bg, PanelBg, true);

            // Drag rim: four 5.5 cm strips just OUTSIDE the canvas (like a desktop window frame). They are the ONLY colliders
            // of the screen, so clicks on buttons / sliders inside never start a drag. Each has a translucent white frame quad.
            float halfH = h * px * 0.5f, halfW = w * px * 0.5f;
            const float Rim = 0.055f, Depth = 0.03f;
            var border = new GameObject("Drag Border (laser or hand on any edge to move)");
            border.transform.SetParent(root.transform, false);
            var strips = new List<Collider>();
            var frame = new List<Renderer>();
            void Strip(string n, Vector3 pos, Vector2 size)
            {
                var sgo = new GameObject(n); sgo.transform.SetParent(border.transform, false); sgo.transform.localPosition = pos;
                var col = sgo.AddComponent<BoxCollider>(); col.size = new Vector3(size.x, size.y, Depth);
                strips.Add(col);
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                q.name = "Frame (visual)";
                Object.DestroyImmediate(q.GetComponent<Collider>());
                q.transform.SetParent(sgo.transform, false);
                q.transform.localPosition = new Vector3(0f, 0f, -0.001f);                  // just in front, toward the user
                q.transform.localScale = new Vector3(size.x, size.y, 1f);
                var r = q.GetComponent<Renderer>(); r.sharedMaterial = frameMat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.enabled = false;                                                         // WindowHoverBorder fades it in
                frame.Add(r);
            }
            float fullW = w * px + 2f * Rim;
            Strip("Top", new Vector3(0f, halfH + Rim * 0.5f, 0f), new Vector2(fullW, Rim));
            Strip("Bottom", new Vector3(0f, -halfH - Rim * 0.5f, 0f), new Vector2(fullW, Rim));
            Strip("Left", new Vector3(-halfW - Rim * 0.5f, 0f, 0f), new Vector2(Rim, h * px));
            Strip("Right", new Vector3(halfW + Rim * 0.5f, 0f, 0f), new Vector2(Rim, h * px));

            // ISDK: near grab + one laser (ray) grab PER EDGE. Laser: the grabbed point rides the ray (sideways, up / down)
            // plus push / pull; near grab moves it freely. UprightPanelTransformer: never pitches or rolls, keeps facing you.
            QuickActionsAPI.AddGrabInteraction(root);
            var mover = root.AddComponent<RayPanelMoveProvider>();
            mover.minDistance = 0.45f; mover.maxDistance = 2.4f;
            RayGrabPerCollider(root, strips, mover, 0);
            foreach (var dg in root.GetComponentsInChildren<DistanceGrabInteractable>(true)) { dg.InjectOptionalMovementProvider(mover); EditorUtility.SetDirty(dg); }
            var upright = root.AddComponent<UprightPanelTransformer>();
            var grabbable = root.GetComponent<Grabbable>();
            if (grabbable)
            {
                grabbable.InjectOptionalKinematicWhileSelected(true);     // hovers where released
                grabbable.InjectOptionalThrowWhenUnselected(false);
                SetProps(grabbable, ("_oneGrabTransformer", upright), ("_twoGrabTransformer", upright));
                EditorUtility.SetDirty(grabbable);
            }
            var hover = root.AddComponent<WindowHoverBorder>();
            hover.frame = frame.ToArray();
            hover.edgeInteractables = root.GetComponentsInChildren<IInteractableView>(true).OfType<MonoBehaviour>().ToArray();   // canvas ones are added later
            return root;
        }

        // QuickActions binds a ray grab to ONE collider. Give every collider its own copy (under that collider), all driving the
        // same Grabbable and movement provider, so ANY edge / the whole ring can be grabbed with the laser.
        static List<RayInteractable> RayGrabPerCollider(GameObject owner, IList<Collider> cols, IMovementProvider mover, int tiebreaker)
        {
            var before = new HashSet<RayInteractable>(owner.GetComponentsInChildren<RayInteractable>(true));
            QuickActionsAPI.AddRayGrabInteraction(owner);
            var added = owner.GetComponentsInChildren<RayInteractable>(true).First(r => !before.Contains(r));
            var template = added.gameObject;
            var result = new List<RayInteractable>();
            for (int i = 0; i < cols.Count; i++)
            {
                var go = i == 0 ? template : Object.Instantiate(template);
                go.name = "ISDK_RayGrabInteraction (" + cols[i].name + ")";
                go.transform.SetParent(cols[i].transform, false);
                go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity; go.transform.localScale = Vector3.one;
                foreach (var cs in go.GetComponentsInChildren<ColliderSurface>(true)) SetProps(cs, ("_collider", cols[i]));
                var ri = go.GetComponentInChildren<RayInteractable>(true);
                ri.InjectOptionalMovementProvider(mover);
                var so = new SerializedObject(ri); var tb = so.FindProperty("_tiebreakerScore");
                if (tb != null) { tb.intValue = tiebreaker; so.ApplyModifiedPropertiesWithoutUndo(); }
                EditorUtility.SetDirty(ri);
                result.Add(ri);
            }
            return result;
        }

        // ---------------- Globe Move Ring: hover / grab under the globe to move it (the Earth itself only spins) ----------------
        static void BuildGlobeMoveRing(GameObject anchor, Material ringMat, List<string> log)
        {
            var rb = anchor.AddComponent<Rigidbody>();
            rb.isKinematic = true; rb.useGravity = false; rb.interpolation = RigidbodyInterpolation.Interpolate;
            var ring = new GameObject("Globe Move Ring (hover & grab to move globe)");
            ring.transform.SetParent(anchor.transform, false);
            ring.transform.localPosition = new Vector3(0f, -0.48f, 0f);                   // 6 cm under the 0.42 m Earth's south pole
            var col = ring.AddComponent<BoxCollider>(); col.size = new Vector3(0.52f, 0.06f, 0.52f);
            var lr = ring.AddComponent<LineRenderer>();
            lr.useWorldSpace = false; lr.loop = true; lr.positionCount = 64;
            for (int i = 0; i < 64; i++) { float a = i * Mathf.PI * 2f / 64f; lr.SetPosition(i, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 0.24f); }
            lr.widthMultiplier = 0.018f; lr.sharedMaterial = ringMat; lr.numCornerVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            QuickActionsAPI.AddGrabInteraction(anchor);                                     // near hand / controller grab on the ring
            var mover = anchor.AddComponent<RayPanelMoveProvider>();
            mover.minDistance = 0.45f; mover.maxDistance = 2.4f;
            RayGrabPerCollider(anchor, new List<Collider> { col }, mover, 5);              // beats the Earth's -10 when aiming under the globe
            foreach (var dg in anchor.GetComponentsInChildren<DistanceGrabInteractable>(true)) { dg.InjectOptionalMovementProvider(mover); EditorUtility.SetDirty(dg); }
            var upright = anchor.AddComponent<UprightPanelTransformer>();
            upright.faceUser = false;                                                       // pure XYZ move: the polar axis never tilts or turns
            var grabbable = anchor.GetComponent<Grabbable>();
            if (grabbable)
            {
                grabbable.InjectOptionalKinematicWhileSelected(true);
                grabbable.InjectOptionalThrowWhenUnselected(false);
                SetProps(grabbable, ("_oneGrabTransformer", upright), ("_twoGrabTransformer", upright));
                EditorUtility.SetDirty(grabbable);
            }
            var hover = anchor.AddComponent<WindowHoverBorder>();
            hover.frame = new Renderer[] { lr };
            hover.edgeInteractables = anchor.GetComponentsInChildren<IInteractableView>(true).OfType<MonoBehaviour>().ToArray();
            hover.restAlpha = 0.18f; hover.contentHoverAlpha = 0.18f; hover.edgeHoverAlpha = 0.65f; hover.grabAlpha = 0.90f;
            log.Add("MR globe: Globe Anchor (placement + Move Ring drag, upright, 0.45-2.4 m) holds Globe Pivot (spin in place); ring ray tiebreaker +5");
        }

        // ---------------- X-ray: satellite dot + ghost orbit visible only behind the solid MR Earth ----------------
        static void BuildXray(SpacecraftController mrSc, LineRenderer trail, GameObject globe, EarthController mrEarth, List<string> log)
        {
            var shader = Shader.Find("EOSAT/OccludedOverlay");
            if (!shader) { log.Add("MISSING: EOSAT/OccludedOverlay shader - no X-ray"); Debug.LogError("[EOSAT Combined] EOSAT/OccludedOverlay shader not found"); return; }
            Material Mat(string name, Color c, UnityEngine.Rendering.CullMode cull)
            {
                string path = $"Assets/EOSAT/Materials/{name}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!m) { m = new Material(shader); AssetDatabase.CreateAsset(m, path); }
                m.shader = shader; m.SetColor("_BaseColor", c); m.SetFloat("_Cull", (float)cull);
                m.renderQueue = 3100;
                EditorUtility.SetDirty(m);
                return m;
            }
            // Front faces only on the dot: it is larger than the satellite body, so it never shows through the satellite's own model.
            var dotMat = Mat("COMBINED_SatXrayMarker", new Color(1f, 0.88f, 0.18f, 0.92f), UnityEngine.Rendering.CullMode.Back);
            var ghostMat = Mat("COMBINED_OrbitXrayGhost", new Color(1f, 0.88f, 0.35f, 0.28f), UnityEngine.Rendering.CullMode.Off);

            var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dot.name = "Satellite X-Ray Marker (behind Earth)";
            Object.DestroyImmediate(dot.GetComponent<Collider>());
            dot.transform.SetParent(mrSc.transform, false);
            float s = mrSc.transform.lossyScale.x;
            dot.transform.localScale = Vector3.one * (0.028f / Mathf.Max(1e-4f, s));     // 2.8 cm across in the room
            var dr = dot.GetComponent<Renderer>(); dr.sharedMaterial = dotMat; dr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; dr.receiveShadows = false;

            int ghosts = 0;
            var lines = new List<LineRenderer> { trail };
            var orbitPath = globe.GetComponentsInChildren<LineRenderer>(true).FirstOrDefault(l => l.name.StartsWith("Orbit Path"));
            if (orbitPath) lines.Add(orbitPath);
            foreach (var src in lines)
            {
                if (!src) continue;
                var g = new GameObject("X-Ray Ghost (behind Earth)");
                g.transform.SetParent(src.transform, false);
                var gl = g.AddComponent<LineRenderer>();
                gl.useWorldSpace = src.useWorldSpace; gl.loop = src.loop; gl.widthCurve = src.widthCurve; gl.widthMultiplier = src.widthMultiplier;
                gl.sharedMaterial = ghostMat; gl.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; gl.positionCount = 0;
                g.AddComponent<XrayLineGhost>().source = src;
                ghosts++;
            }
            var earthMat = mrEarth && mrEarth.earthBody && mrEarth.earthBody.GetComponent<Renderer>() ? mrEarth.earthBody.GetComponent<Renderer>().sharedMaterial : null;
            bool depth = earthMat && earthMat.renderQueue < 3100 && (!earthMat.HasProperty("_ZWrite") || earthMat.GetFloat("_ZWrite") > 0.5f);
            log.Add($"MR X-ray: yellow satellite dot + {ghosts} ghost orbit line(s) drawn only behind the Earth; Earth writes depth: {depth}");
        }

        // ---------------- MR Start Menu: the only thing visible until a mode is launched ----------------
        static StartMenuController BuildStartMenu(Transform trackingSpace, Transform centerEye, Camera cam, TelemetryHub hub)
        {
            var cgo = new GameObject("Start Menu (MR launch card)", typeof(RectTransform));
            cgo.transform.SetParent(trackingSpace, false);
            var place = cgo.AddComponent<ComfortPlacement>();
            place.head = centerEye; place.distance = 1.0f; place.up = 0.04f; place.follow = false;    // placed once, just above the gaze
            var canvas = cgo.AddComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace; canvas.sortingOrder = 20; canvas.worldCamera = cam;
            var scaler = cgo.AddComponent<CanvasScaler>(); scaler.dynamicPixelsPerUnit = 2f;
            cgo.AddComponent<GraphicRaycaster>();
            var rt = (RectTransform)cgo.transform;
            rt.sizeDelta = new Vector2(900, 620); rt.localScale = Vector3.one * 0.0006f;          // 0.54 x 0.37 m at 1 m
            Img(Stretch(rt, "Background"), PanelBg, true);
            Txt(rt, "Title", "<b>EOSAT-1</b>", 60, TextAnchor.MiddleLeft, TextCol, 40, 26, 520, 80);
            Txt(rt, "Subtitle", "Mission Operations XR", 30, TextAnchor.MiddleLeft, Dim, 40, 104, 560, 44);
            LanguageRow(cgo.GetComponent<Canvas>(), 620, 34, 240, 64);
            Txt(rt, "Source Header", "<color=#4DC8FF>DATA SOURCE</color>", 22, TextAnchor.MiddleLeft, TextCol, 40, 176, 820, 34);
            var sim = Btn(rt, "Button Simulation", "SIMULATION (local)", 40, 214, 400, 80, Accent, 28);
            var tcpLive = Btn(rt, "Button Tcp Live", "LIVE TCP", 460, 214, 400, 80, Idle, 28);
            var status = Txt(rt, "Source Status", "", 20, TextAnchor.MiddleLeft, Dim, 40, 300, 820, 34);
            var mrBtn = Btn(rt, "Button Start Tabletop", "TABLETOP SCENE", 40, 360, 400, 120, Accent, 30);
            var vrBtn = Btn(rt, "Button Start Orbit", "ORBIT SCENE", 460, 360, 400, 120, Idle, 30);
            Txt(rt, "Hint", "Point the laser and pull the trigger. B / Y switches scenes later.", 20, TextAnchor.MiddleLeft, Dim, 40, 510, 620, 60);
            var recenter = Btn(rt, "Button Recenter", "RECENTER", 680, 516, 180, 50, Idle, 22);   // bottom-right corner
            var menu = cgo.AddComponent<StartMenuController>();
            UnityEventTools.AddPersistentListener(recenter.onClick, menu.Recenter);
            menu.hub = hub; menu.placement = place; menu.simulationButton = sim; menu.tcpButton = tcpLive; menu.sourceStatus = status;
            menu.idleColor = Idle; menu.activeColor = Accent;
            UnityEventTools.AddPersistentListener(sim.onClick, menu.UseSimulation);
            UnityEventTools.AddPersistentListener(tcpLive.onClick, menu.UseTcpLive);
            UnityEventTools.AddPersistentListener(mrBtn.onClick, menu.StartTabletop);
            UnityEventTools.AddPersistentListener(vrBtn.onClick, menu.StartOrbit);
            QuickActionsAPI.AddRayCanvasInteraction(cgo);
            QuickActionsAPI.AddPokeCanvasInteraction(cgo);
            return menu;
        }

        static void AddOverlay(Canvas canvas, TelemetryHub hub, SpacecraftController sc, float dim)
        {
            var rt = Stretch((RectTransform)canvas.transform, "Prediction Mode Overlay (data lost)");
            rt.gameObject.AddComponent<CanvasGroup>();
            Img(rt, new Color(0.02f, 0.03f, 0.05f, 0.82f), false);
            Vector2 size = ((RectTransform)canvas.transform).sizeDelta;
            var msg = Txt(rt, "Message", "", 32, TextAnchor.MiddleCenter, TextCol, 40, 120, size.x - 80, size.y - 240);
            var ov = rt.gameObject.AddComponent<DataLossOverlay>();
            ov.hub = hub; ov.spacecraft = sc; ov.message = msg; ov.dimAlpha = dim;
        }

        // ---------------- Screen 1: Connection ----------------
        static ConnectionUIManager BuildConnectionUI(Canvas canvas, TelemetryHub hub)
        {
            var root = (RectTransform)canvas.transform;
            Txt(root, "Title", "<b>CONNECTION</b>", 44, TextAnchor.MiddleLeft, TextCol, 36, 22, 600, 60);
            var status = Txt(root, "Status", "", 32, TextAnchor.MiddleLeft, TextCol, 36, 90, 930, 44);
            var detail = Txt(root, "Detail", "", 24, TextAnchor.MiddleLeft, Dim, 36, 134, 930, 36);

            var sim = Btn(root, "Button SIM", "SIMULATION", 36, 185, 454, 84, Idle, 32);
            var tcp = Btn(root, "Button TCP 8100", "TCP 8100 / 8102", 510, 185, 454, 84, Idle, 32);

            Txt(root, "IP Label", "Simulator IP address (TCP 8100 / 8102 / 8104)", 24, TextAnchor.MiddleLeft, Dim, 36, 290, 560, 34);
            // Input field
            var fieldRt = Box(root, "IP Input Field", 36, 328, 560, 76);
            var fieldImg = Img(fieldRt, new Color(0.02f, 0.02f, 0.03f, 1f), true);
            var field = fieldRt.gameObject.AddComponent<InputField>();
            var fText = Txt(fieldRt, "Text", "", 40, TextAnchor.MiddleLeft, TextCol, 18, 8, 524, 60); fText.supportRichText = false;
            var ph = Txt(fieldRt, "Placeholder", "e.g. 192.168.1.20", 34, TextAnchor.MiddleLeft, new Color(1, 1, 1, 0.3f), 18, 8, 524, 60);
            field.targetGraphic = fieldImg; field.textComponent = fText; field.placeholder = ph; field.characterLimit = 32;
            field.text = hub ? hub.host : "127.0.0.1";

            var set = Btn(root, "Button SET IP", "SET IP", 36, 420, 180, 76, Accent, 30);
            var local = Btn(root, "Button Localhost", "127.0.0.1", 228, 420, 190, 76, Idle, 28);
            var clear = Btn(root, "Button Clear", "CLEAR", 430, 420, 166, 76, Idle, 28);
            var hostStatus = Txt(root, "IP Status", "State 8100, power 8102 and requests 8104 use this IP.", 22, TextAnchor.UpperLeft, Dim, 36, 504, 560, 62);
            hostStatus.resizeTextForBestFit = true; hostStatus.resizeTextMinSize = 18; hostStatus.resizeTextMaxSize = 22; hostStatus.verticalOverflow = VerticalWrapMode.Truncate;

            var conn = canvas.gameObject.AddComponent<ConnectionUIManager>();
            conn.hub = hub; conn.simulatedButton = sim; conn.tcpButton = tcp;
            conn.statusText = status; conn.detailText = detail; conn.hostField = field; conn.hostStatus = hostStatus;
            conn.idleColor = Idle; conn.activeColor = Accent;
            UnityEventTools.AddPersistentListener(set.onClick, conn.ApplyCustomHost);
            UnityEventTools.AddPersistentListener(local.onClick, conn.UseLocalhost);
            UnityEventTools.AddPersistentListener(clear.onClick, conn.KeypadClear);

            // Keypad (a headset over Link has no system keyboard)
            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "0", "DEL" };
            for (int i = 0; i < keys.Length; i++)
            {
                float x = 632 + (i % 3) * 112, y = 290 + (i / 3) * 82;
                var b = Btn(root, "Key " + keys[i], keys[i], x, y, 104, 74, BoxBg, keys[i] == "DEL" ? 24 : 34);
                if (keys[i] == "DEL") UnityEventTools.AddPersistentListener(b.onClick, conn.KeypadBackspace);
                else UnityEventTools.AddStringPersistentListener(b.onClick, conn.KeypadPress, keys[i]);
            }
            return conn;
        }

        // ---------------- Screen 2: Flight Map ----------------
        static void BuildFlightMapUI(Canvas canvas, TelemetryHub hub, SpacecraftController mrSc, SpacecraftController vrSc)
        {
            // 1600 x 940 canvas. Left column: Time, Next passes, Link, Budgets. Right: map, then the plan strip.
            var root = (RectTransform)canvas.transform;
            var map = canvas.gameObject.AddComponent<FlightMapUI>();
            map.spacecraft = mrSc; map.alternate = vrSc; map.hub = hub;
            Txt(root, "Title", "<b>FLIGHT MAP</b>", 42, TextAnchor.MiddleLeft, TextCol, 24, 8, 400, 54);
            map.simChip = Chip(root, "Chip Sim", 1180, 14, 180);
            map.rateChip = Chip(root, "Chip Rate", 1376, 14, 200);

            // ---- Left column ----
            const float lx = 20, lw = 400;
            // y 70..930, 10 px gaps; every text box clips (RectMask2D) and truncates so nothing spills into the next section.
            // Pass 7: Time 70..230, passes 240..500, link 510..700, budgets 710..930; no text under 20 px.
            var time = Section(root, "Time", "TIME", lx, 70, lw, 160);
            map.dateText = Txt(time, "Date", "--", 24, TextAnchor.MiddleLeft, Dim, 16, 34, lw - 32, 30);
            map.clockText = Txt(time, "Clock", "--:--:--", 52, TextAnchor.MiddleLeft, TextCol, 16, 62, lw - 32, 62);
            map.metText = Txt(time, "MET", "MET --", 22, TextAnchor.MiddleLeft, Dim, 16, 124, lw - 32, 30);

            // One table header only: FlightMapUI writes it (localized) as the first line of passTable.
            var passes = Section(root, "Next passes", "NEXT PASSES", lx, 240, lw, 260);
            passes.gameObject.AddComponent<RectMask2D>();
            map.passHeadline = Txt(passes, "Headline", "--", 24, TextAnchor.MiddleLeft, TextCol, 16, 34, lw - 32, 32);
            map.passCountdown = Txt(passes, "Countdown", "", 36, TextAnchor.MiddleLeft, new Color(0.3f, 0.85f, 1f), 16, 66, lw - 32, 44);
            map.passTable = Txt(passes, "Table", "", 20, TextAnchor.UpperLeft, TextCol, 16, 114, lw - 32, 140);
            map.passTable.lineSpacing = 1.12f; map.passTable.horizontalOverflow = HorizontalWrapMode.Overflow;
            map.passTable.verticalOverflow = VerticalWrapMode.Truncate;

            var link = Section(root, "Link", "LINK", lx, 510, lw, 190);
            link.gameObject.AddComponent<RectMask2D>();
            map.linkText = Txt(link, "Link", "", 22, TextAnchor.UpperLeft, TextCol, 16, 38, lw - 32, 140);
            map.linkText.lineSpacing = 1.08f; map.linkText.verticalOverflow = VerticalWrapMode.Truncate;

            var budgets = Section(root, "Budgets", "BUDGETS", lx, 710, lw, 220);
            budgets.gameObject.AddComponent<RectMask2D>();
            map.budgetsText = Txt(budgets, "Budgets", "", 22, TextAnchor.UpperLeft, TextCol, 16, 36, lw - 32, 124);
            map.budgetsText.lineSpacing = 1.04f; map.budgetsText.verticalOverflow = VerticalWrapMode.Truncate;
            map.budgetsText.resizeTextForBestFit = true; map.budgetsText.resizeTextMinSize = 20; map.budgetsText.resizeTextMaxSize = 22;
            map.socFill = FilledBar(budgets, "SoC Bar", 16, 168, lw - 32, 22, new Color(0.204f, 0.827f, 0.6f, 1f));

            // ---- Map (2:1 equirectangular) ----
            var mapRt = Box(root, "Map (equirectangular)", 440, 70, 1140, 570);
            var raw = mapRt.gameObject.AddComponent<RawImage>();
            raw.texture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/EOSAT/Textures/earth_atmos_2048.jpg");
            raw.color = new Color(0.8f, 0.8f, 0.8f, 1f); raw.raycastTarget = false;
            Img(Center(mapRt, "Equator", 1140, 2), new Color(1, 1, 1, 0.25f), false);
            Img(Center(mapRt, "Prime Meridian", 2, 570), new Color(1, 1, 1, 0.25f), false);
            var size = new Vector2(1140, 570);
            // Ground stations
            for (int s = 0; s < OrbitPredictor.Stations.Length; s++)
            {
                var st = OrbitPredictor.Stations[s];
                var m = Center(mapRt, "Station " + st.name, 14, 14);
                m.anchoredPosition = FlightMapUI.MapPosition(st.latDeg, st.lonDeg, size);
                m.localRotation = Quaternion.Euler(0, 0, 45);
                Img(m, new Color(0.3f, 1f, 0.55f, 1f), false);
                var lbl = Txt(mapRt, "Station Label " + st.name, st.name.ToUpperInvariant(), 20, TextAnchor.MiddleLeft, new Color(0.6f, 1f, 0.7f), 0, 0, 170, 26);
                lbl.rectTransform.anchorMin = lbl.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                lbl.rectTransform.pivot = new Vector2(0f, 0.5f);
                lbl.rectTransform.anchoredPosition = m.anchoredPosition + new Vector2(12f, 0f);
            }
            var dotsRoot = Center(mapRt, "Ground Track", 0, 0);
            map.trackDots = Dots(dotsRoot, "past", 110, 7, new Color(0.3f, 0.85f, 1f, 0.9f));
            map.nextOrbitDots = Dots(dotsRoot, "next orbit (solid)", 190, 5, Color.white);
            map.laterDots = Dots(dotsRoot, "later orbits (dotted)", 150, 4, new Color(1, 1, 1, 0.45f));
            for (int i = 0; i < 6; i++)
            {
                var c = Txt(dotsRoot, "AOS Callout " + i, "", 20, TextAnchor.MiddleLeft, new Color(0.3f, 1f, 0.55f), 0, 0, 290, 26);
                c.rectTransform.anchorMin = c.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                c.rectTransform.pivot = new Vector2(0f, 0.5f);
                c.enabled = false; map.passCallouts.Add(c);
            }
            var marker = Center(mapRt, "Satellite Marker", 24, 24);
            map.markerImage = Img(marker, new Color(1f, 0.85f, 0.2f, 1f), false);
            Img(Center(marker, "Core", 8, 8), new Color(0.1f, 0.1f, 0.1f, 1f), false);
            Txt(marker, "Name", "EOSAT-1", 22, TextAnchor.MiddleLeft, TextCol, 28, -4, 160, 30);
            map.mapRect = mapRt; map.marker = marker;
            map.readout = Txt(root, "Readout", "", 22, TextAnchor.MiddleLeft, TextCol, 440, 644, 1140, 32);

            // ---- Plan strip: next orbit, then 24 h ----
            const float px0 = 440, labelW = 170, barX = px0 + labelW, barW = 1580 - barX;
            map.nextOrbitLabel = Txt(root, "Next Orbit Label", "NEXT ORBIT", 20, TextAnchor.MiddleLeft, Accent, px0, 680, 1140, 28);
            map.nextOrbitContacts = PlanRow(root, "CONTACTS", px0, 710, labelW, barX, barW);
            map.nextOrbitEclipse = PlanRow(root, "ECLIPSE", px0, 738, labelW, barX, barW);
            Txt(root, "Day Label", "NEXT 24 H", 20, TextAnchor.MiddleLeft, Accent, px0, 774, 300, 28);
            map.dayContacts = PlanRow(root, "CONTACTS", px0, 804, labelW, barX, barW);
            var activities = PlanRow(root, "ACTIVITIES", px0, 832, labelW, barX, barW);
            Txt(activities, "None", "no activity plan (no MCS URL configured)", 20, TextAnchor.MiddleLeft, Dim, 8, 0, barW - 16, 24);
            map.dayEclipse = PlanRow(root, "ECLIPSE", px0, 860, labelW, barX, barW);
            for (int hr = 0; hr <= 24; hr += 4)
            {
                var tick = Txt(root, "Tick +" + hr + "h", "+" + hr + "h", 20, TextAnchor.UpperCenter, Dim, barX + barW * hr / 24f - 34, 890, 68, 26);
                tick.raycastTarget = false;
            }
        }

        static Text Chip(RectTransform root, string name, float x, float y, float w)
        {
            var rt = Box(root, name, x, y, w, 44); Img(rt, BoxBg, false);
            return Txt(rt, "Label", "--", 20, TextAnchor.MiddleCenter, TextCol, 0, 0, w, 44);
        }

        static RectTransform Section(RectTransform root, string name, string title, float x, float y, float w, float h)
        {
            var rt = Box(root, name, x, y, w, h); Img(rt, BoxBg, false);
            Txt(rt, "Header", "<color=#4DC8FF>" + title + "</color>", 20, TextAnchor.MiddleLeft, TextCol, 16, 6, w - 32, 30);
            return rt;
        }

        static List<Image> Dots(RectTransform parent, string name, int count, float size, Color c)
        {
            var list = new List<Image>();
            var group = Center(parent, name, 0, 0);
            for (int i = 0; i < count; i++) { var d = Img(Center(group, "dot", size, size), c, false); d.enabled = false; list.Add(d); }
            return list;
        }

        static RectTransform PlanRow(RectTransform root, string label, float x, float y, float labelW, float barX, float barW)
        {
            Txt(root, "Plan Label " + label + " " + y, label, 20, TextAnchor.MiddleLeft, Dim, x, y - 1, labelW, 26);
            var row = Box(root, "Plan Row " + label + " " + y, barX, y, barW, 24);
            Img(row, new Color(0.02f, 0.02f, 0.03f, 1f), false);
            return row;
        }

        // ---------------- Screen 3: Telemetry Data ----------------
        static TabletUIController BuildTelemetryUI(Canvas canvas, TelemetryHub hub, TelemetryOverlay overlay, SatelliteDeployControl deploy,
                                                   ReplayController replay, ControllerButtonCallouts callouts)
        {
            var root = (RectTransform)canvas.transform;
            Txt(root, "Title", "<b>TELEMETRY DATA</b>", 44, TextAnchor.MiddleLeft, TextCol, 36, 18, 600, 60);
            // Left: the readout is clipped to its box (RectMask2D + Truncate), so long frames never spill over the buttons.
            var box = Box(root, "Satellite Data", 28, 88, 556, 644); Img(box, BoxBg, false);
            box.gameObject.AddComponent<RectMask2D>();
            Txt(box, "Header", "<color=#4DC8FF>SATELLITE DATA</color>", 24, TextAnchor.MiddleLeft, TextCol, 20, 10, 516, 34);
            // y: readout 50..436 (24 px), power meter 440..574, antenna bar 578..638.
            var data = Txt(box, "Readout", "Waiting for telemetry...", 24, TextAnchor.UpperLeft, TextCol, 20, 50, 516, 386);
            data.lineSpacing = 1.06f; data.verticalOverflow = VerticalWrapMode.Truncate;
            var readout = canvas.gameObject.AddComponent<TelemetryReadoutUI>();
            readout.hub = hub; readout.dataText = data;
            PowerMeter(box, 20, 440, 516, 74, readout);
            AntennaBar(box, 20, 578, 516, readout, deploy);

            // Right column x 604, w 408: overlay (88..150), deploy (166..438), MR / VR (444), Replay (512), Controls (580),
            // RECENTER VIEW (648..704). Rows 62 px, 6 px gaps.
            const float rx = 604, rw = 408;
            var ui = canvas.gameObject.AddComponent<TabletUIController>();
            ui.telemetry = overlay; ui.satellite = deploy;
            ui.dataToggle = Row(root, "Row Data Overlay", "Data Overlay", 88, out ui.dataStatus, rx, rw, 62);
            ui.simToggle = DeployButtons(root, deploy, rx, 166, rw, 52, 22, out ui.panelsStatus, out ui.antennaStatus);
            ui.arVrToggle = Row(root, "Row MR / VR View", "Switch Scene", 444, out ui.arVrStatus, rx, rw, 62);
            var replayToggle = Row(root, "Row Replay", "Replay", 512, out _, rx, rw, 62);
            UnityEventTools.AddPersistentListener(replayToggle.onValueChanged, replay.SetReplay);
            replayToggle.gameObject.AddComponent<ReplayToggleSync>().replay = replay;
            Btn(root, "Button Recenter View", "RECENTER VIEW", rx, 648, rw, 56, new Color(0.30f, 0.38f, 0.48f, 1f), 24);   // wired to the switcher later
            var controls = Row(root, "Row Controls", "Controls", 580, out var controlsStatus, rx, rw, 62);
            controlsStatus.text = "on controllers";
            controls.isOn = true;
            if (callouts) UnityEventTools.AddPersistentListener(controls.onValueChanged, callouts.SetShown);
            return ui;
        }

        // Deploy commands: A, B, A&B, Antenna. Live: they only queue a command to the Flight Commander (8104) and the
        // model moves when telemetry shows the deployment (status on the CommandQueueBanner, not here).
        // Simulation Mode switch: the same buttons preview the deployment locally (nothing sent).
        // Height used: 116 + 3 h.
        static Toggle DeployButtons(RectTransform root, SatelliteDeployControl deploy, float x, float y, float w, float h, int font,
                                    out Text panelsStatus, out Text antennaStatus)
        {
            var hdr = Txt(root, "Deploy Header", "<color=#4DC8FF>DEPLOY  (Flight Director approval)</color>", Mathf.Max(22, font - 4), TextAnchor.MiddleLeft, TextCol, x, y, w, 30);
            hdr.resizeTextForBestFit = true; hdr.resizeTextMinSize = 18; hdr.resizeTextMaxSize = hdr.fontSize; hdr.verticalOverflow = VerticalWrapMode.Truncate;
            float bw = (w - 10) / 2f;
            var a = Btn(root, "Button Deploy Panel A", "PANEL A", x, y + 34, bw, h, Idle, font);
            var b = Btn(root, "Button Deploy Panel B", "PANEL B", x + bw + 10, y + 34, bw, h, Idle, font);
            var ab = Btn(root, "Button Deploy Panels A+B", "PANELS A + B", x, y + 44 + h, bw, h, Idle, font);
            var ant = Btn(root, "Button Deploy Antenna", "ANTENNA", x + bw + 10, y + 44 + h, bw, h, Idle, font);
            UnityEventTools.AddPersistentListener(a.onClick, deploy.DeployPanelA);
            UnityEventTools.AddPersistentListener(b.onClick, deploy.DeployPanelB);
            UnityEventTools.AddPersistentListener(ab.onClick, deploy.DeployPanelsAB);
            UnityEventTools.AddPersistentListener(ant.onClick, deploy.DeployAntenna);
            var sim = Row(root, "Row Simulation Mode", "Simulation Mode", y + 54 + 2 * h, out var simStatus, x, w, h);
            simStatus.text = "";
            UnityEventTools.AddPersistentListener(sim.onValueChanged, deploy.SetSimulationMode);
            panelsStatus = Txt(root, "Panels Status", "", Mathf.Max(20, font - 6), TextAnchor.MiddleLeft, new Color(0.3f, 0.78f, 1f, 1f), x, y + 60 + 3 * h, w, 28);
            antennaStatus = Txt(root, "Antenna Status", "", Mathf.Max(20, font - 6), TextAnchor.MiddleLeft, new Color(0.3f, 0.78f, 1f, 1f), x, y + 88 + 3 * h, w, 28);
            return sim;
        }

        static Toggle Row(RectTransform root, string name, string label, float y, out Text status, float x = 590, float w = 380, float h = 118)
        {
            var rt = Box(root, name, x, y, w, h);
            var bg = Img(rt, BoxBg, true);
            var toggle = rt.gameObject.AddComponent<Toggle>();
            // Short rows (< 84 px): label on top, status on the bottom line, both inside the row.
            bool shortRow = h < 84f, narrow = w < 300f;
            // Narrow rows (iPad 2-column toggles, language): 22 px, never wraps ("Connections", "FRANÇAIS" stay on one line).
            // Narrow labels get a one-line box (30 px), so best fit shrinks the font instead of wrapping to a second line.
            rt.gameObject.AddComponent<RectMask2D>();   // nothing (FR labels, long status) ever leaves its row
            int lblMax = narrow ? 24 : 26;
            var lbl = Txt(rt, "Label", "<b>" + label + "</b>", lblMax, TextAnchor.MiddleLeft, TextCol, 20,
                          shortRow ? 4 : narrow ? 13 : 10, w - (narrow ? 104 : 120), shortRow ? 34 : narrow ? 32 : 40);
            // Shrink (to 18 px) rather than wrap or run under the switch ("Changer de scène").
            lbl.resizeTextForBestFit = true; lbl.resizeTextMinSize = 18; lbl.resizeTextMaxSize = lblMax; lbl.verticalOverflow = VerticalWrapMode.Truncate;
            status = Txt(rt, "Status", "", 21, TextAnchor.MiddleLeft, new Color(0.3f, 0.78f, 1f, 1f), 20, shortRow ? h - 34f : Mathf.Max(48f, h - 52f), w - 40, shortRow ? 30 : 36);
            status.resizeTextForBestFit = true; status.resizeTextMinSize = 16; status.resizeTextMaxSize = 21; status.verticalOverflow = VerticalWrapMode.Truncate;
            var sw = Box(rt, "Switch", w - 100, 16, 80, 36); Img(sw, Idle, false);
            var on = Stretch(sw, "On"); var onImg = Img(on, Accent, false);
            toggle.targetGraphic = bg; toggle.graphic = onImg; toggle.isOn = false;
            return toggle;
        }

        static void SetArray(SerializedProperty p, params GameObject[] items)
        {
            p.arraySize = items.Length;
            for (int i = 0; i < items.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = items[i];
        }

        // ---------------- VR: iPad on the left wrist ----------------
        public const float IpadW = 1100f, IpadH = 820f, IpadPx = 0.00035f;  // 0.385 x 0.287 m
        public const float LegendW = 1100f, LegendH = 180f, LegendGap = 0.050f;   // strip centre 5 cm above the iPad top -> 1.85 cm clear

        static Canvas BuildWristIpad(Transform leftHand, TelemetryHub hub, SatelliteDeployControl deploy, OrbitalViewerLocomotion orbit,
                                     SpacecraftController sc, ReplayController replay, AxesToggle axes,
                                     ControllerButtonCallouts callouts, out TabletUIController ui)
        {
            var mount = new GameObject("Wrist iPad (VR, left wrist)");
            mount.transform.SetParent(leftHand, false);
            // Unit-scale content root: the iPad canvas AND the docked guide / replay panels live here, so metre offsets work and
            // WristTablet hides / shows them together when the wrist loses tracking (their own on / off state is kept).
            var contentRoot = new GameObject("Content Root (iPad + docked panels)").transform;
            contentRoot.SetParent(mount.transform, false);
            var cgo = new GameObject("Canvas", typeof(RectTransform));
            cgo.transform.SetParent(contentRoot, false);
            var wrist = mount.AddComponent<WristTablet>();
            // Real-tablet mount: rigid on the left controller (tilts with the hand), lightly smoothed. Offsets: tune in the headset.
            SetProps(wrist, ("wristAnchor", leftHand), ("faceUser", false));
            var wso = new SerializedObject(wrist); SetArray(wso.FindProperty("content"), contentRoot.gameObject); wso.ApplyModifiedPropertiesWithoutUndo();

            var canvas = cgo.AddComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace;
            var scaler = cgo.AddComponent<CanvasScaler>(); scaler.dynamicPixelsPerUnit = 2f;
            cgo.AddComponent<GraphicRaycaster>();
            var root = (RectTransform)cgo.transform;
            root.sizeDelta = new Vector2(IpadW, IpadH); root.localScale = Vector3.one * IpadPx;
            Img(Stretch(root, "Bezel"), new Color(0.02f, 0.02f, 0.025f, 1f), true);
            var screen = Box(root, "Screen", 14, 14, IpadW - 28, IpadH - 28); Img(screen, PanelBg, true);

            // Left: glanceable telemetry (lat / lon / alt, panels, antenna, battery / temp, link)
            Txt(screen, "Title", "<b>EOSAT-1</b>", 36, TextAnchor.MiddleLeft, TextCol, 22, 8, 210, 50);
            LanguageRow(screen, 248, 6, 246, 52);                                   // wide enough for "FRANÇAIS" on one line
            var box = Box(screen, "Telemetry Data", 18, 66, 480, 700); Img(box, BoxBg, false);
            box.gameObject.AddComponent<RectMask2D>();
            // y: readout 14..414 (23 px), power meter 418..578, antenna bar 584..644.
            var data = Txt(box, "Readout", "Waiting for telemetry...", 23, TextAnchor.UpperLeft, TextCol, 18, 14, 450, 400);
            data.lineSpacing = 1.08f; data.verticalOverflow = VerticalWrapMode.Truncate;
            var readout = cgo.AddComponent<TelemetryReadoutUI>(); readout.hub = hub; readout.dataText = data; readout.spacecraft = sc; readout.deploy = deploy;
            PowerMeter(box, 18, 418, 444, 96, readout);
            AntennaBar(box, 18, 584, 444, readout, deploy);

            // Right column
            ui = cgo.AddComponent<TabletUIController>();
            ui.satellite = deploy;
            const float rx = 512, rw = 546;
            // No command status here: queued / executed commands show on the banner (top of view), not on the wrist.
            ui.simToggle = DeployButtons(screen, deploy, rx, 6, rw, 56, 26, out ui.panelsStatus, out ui.antennaStatus);   // y 6 .. 290

            // Viewpoints (tumble lock greys out the two spacecraft-fixed ones)
            Txt(screen, "Views Header", "<color=#4DC8FF>VIEWPOINT</color>", 22, TextAnchor.MiddleLeft, TextCol, rx, 294, rw, 30);
            var vp = cgo.AddComponent<ViewpointButtonsUI>();
            vp.orbit = orbit; vp.idleColor = Idle; vp.activeColor = Accent;
            string[] viewNames = { "FREE", "EARTH", "SUN", "NADIR", "PANEL" };
            float vw = (rw - 4 * 8) / 5f;
            for (int i = 0; i < 5; i++) vp.buttons[i] = Btn(screen, "Button View " + viewNames[i], viewNames[i], rx + i * (vw + 8), 326, vw, 62, Idle, 23);
            vp.status = Txt(screen, "View Status", "", 20, TextAnchor.MiddleLeft, Dim, rx, 390, rw, 28);
            vp.status.resizeTextForBestFit = true; vp.status.resizeTextMinSize = 16; vp.status.resizeTextMaxSize = 20; vp.status.verticalOverflow = VerticalWrapMode.Truncate;

            // Toggles (2 columns): MR / VR | Connections, Controls | Replay, Axes | Status HUD, then Camera Target full width.
            float tw = (rw - 10) / 2f;
            ui.arVrToggle = Row(screen, "Row MR / VR View", "Switch Scene", 422, out ui.arVrStatus, rx, tw, 84);
            var connToggle = Row(screen, "Row Connections", "Connections", 422, out var connRowStatus, rx + tw + 10, tw, 84);
            connRowStatus.text = "Source & IP";
            var controlsToggle = Row(screen, "Row Controls", "Controls", 514, out var controlsStatus, rx, tw, 84);
            controlsStatus.text = "Above iPad";
            BuildVrControlsLegend(contentRoot);
            controlsToggle.isOn = true;
            if (callouts) UnityEventTools.AddPersistentListener(controlsToggle.onValueChanged, callouts.SetShown);
            var replayToggle = Row(screen, "Row Replay", "Replay", 514, out var replayStatus, rx + tw + 10, tw, 84);
            replayStatus.text = "Full view";
            UnityEventTools.AddPersistentListener(replayToggle.onValueChanged, replay.SetReplay);
            replayToggle.gameObject.AddComponent<ReplayToggleSync>().replay = replay;
            // VR Replay: takes the iPad's spot (full size); the iPad slides to its right meanwhile.
            AddVrReplayView(contentRoot, replay, hub, deploy);
            var slide = contentRoot.gameObject.AddComponent<IpadReplaySlideLayout>();
            slide.replay = replay; slide.ipad = cgo.transform; slide.slideRight = IpadW * IpadPx + 0.015f;
            var axesToggle = Row(screen, "Row Axes", "Body axes", 606, out var axesStatus, rx, rw, 84);   // full width (status HUD removed)
            axesStatus.text = "Visible";
            axesToggle.isOn = true;
            UnityEventTools.AddPersistentListener(axesToggle.onValueChanged, axes.SetVisible);
            var cam = Btn(screen, "Button Camera Target", "", rx, 698, tw, 74, new Color(0.2f, 0.55f, 1f, 1f), 23);
            var rc = Btn(screen, "Button Recenter View", "RECENTER VIEW", rx + tw + 10, 698, tw, 74, new Color(0.30f, 0.38f, 0.48f, 1f), 23);   // wired to the switcher later
            foreach (var b in new[] { cam, rc })
            {
                b.gameObject.AddComponent<RectMask2D>();
                var l = b.GetComponentInChildren<Text>(); l.resizeTextMinSize = 16; l.resizeTextMaxSize = 23;
            }
            var t = cgo.AddComponent<OrbitTargetToggleUI>();
            t.orbit = orbit; t.button = cam; t.label = cam.GetComponentInChildren<Text>(); t.background = cam.GetComponent<Image>();
            t.label.text = OrbitTargetToggleUI.EarthText;

            // Connections panel: covers the telemetry box while the Connections toggle is on.
            var panel = Box(screen, "Connections Panel (toggle)", 18, 66, 480, 700); Img(panel, new Color(0.10f, 0.12f, 0.15f, 1f), true);
            Txt(panel, "Title", "<color=#4DC8FF><b>CONNECTIONS</b></color>", 24, TextAnchor.MiddleLeft, TextCol, 16, 6, 300, 36);
            var dd = SourceDropdown(panel, 16, 46, 448, 58);
            var status = Txt(panel, "Status", "", 22, TextAnchor.MiddleLeft, TextCol, 16, 110, 450, 32);
            var detail = Txt(panel, "Detail", "", 18, TextAnchor.MiddleLeft, Dim, 16, 142, 450, 28);
            var fieldRt = Box(panel, "IP Input Field", 16, 176, 310, 56);
            var fieldImg = Img(fieldRt, new Color(0.02f, 0.02f, 0.03f, 1f), true);
            var field = fieldRt.gameObject.AddComponent<InputField>();
            var fText = Txt(fieldRt, "Text", "", 26, TextAnchor.MiddleLeft, TextCol, 12, 4, 290, 48); fText.supportRichText = false;
            var ph = Txt(fieldRt, "Placeholder", "e.g. 192.168.1.20", 24, TextAnchor.MiddleLeft, new Color(1, 1, 1, 0.3f), 12, 4, 290, 48);
            field.targetGraphic = fieldImg; field.textComponent = fText; field.placeholder = ph; field.characterLimit = 32;
            field.text = hub ? hub.host : "127.0.0.1";
            var set = Btn(panel, "Button SET IP", "SET IP", 336, 176, 128, 56, Accent, 24);
            var hostStatus = Txt(panel, "IP Status", "", 20, TextAnchor.UpperLeft, Dim, 16, 236, 450, 42);
            hostStatus.resizeTextForBestFit = true; hostStatus.resizeTextMinSize = 16; hostStatus.resizeTextMaxSize = 20; hostStatus.verticalOverflow = VerticalWrapMode.Truncate;
            var conn = cgo.AddComponent<ConnectionUIManager>();
            conn.hub = hub; conn.sourceDropdown = dd; conn.statusText = status; conn.detailText = detail;
            conn.hostField = field; conn.hostStatus = hostStatus; conn.idleColor = Idle; conn.activeColor = Accent;
            UnityEventTools.AddPersistentListener(set.onClick, conn.ApplyCustomHost);
            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "0", "DEL" };
            for (int i = 0; i < keys.Length; i++)
            {
                var b = Btn(panel, "Key " + keys[i], keys[i], 16 + (i % 6) * 75, 282 + (i / 6) * 64, 69, 58, BoxBg, keys[i] == "DEL" ? 18 : 26);
                if (keys[i] == "DEL") UnityEventTools.AddPersistentListener(b.onClick, conn.KeypadBackspace);
                else UnityEventTools.AddStringPersistentListener(b.onClick, conn.KeypadPress, keys[i]);
            }
            var local = Btn(panel, "Button Localhost", "127.0.0.1", 16, 414, 219, 66, Idle, 24);
            var clear = Btn(panel, "Button Clear", "CLEAR", 245, 414, 219, 66, Idle, 24);
            UnityEventTools.AddPersistentListener(local.onClick, conn.UseLocalhost);
            UnityEventTools.AddPersistentListener(clear.onClick, conn.KeypadClear);
            UnityEventTools.AddPersistentListener(connToggle.onValueChanged, panel.gameObject.SetActive);
            panel.gameObject.SetActive(false);

            AddOverlay(canvas, hub, sc, 0.7f);
            return canvas;
        }

        // ---------------- EN / FR toggle (on = French) ----------------
        static void LanguageRow(Component parent, float x, float y, float w, float h)
        {
            var t = Row((RectTransform)parent.transform, "Row Language (EN / FR)", "FRANÇAIS", y, out _, x, w, h);
            t.gameObject.AddComponent<LanguageToggle>();
        }

        // ---------------- Antenna deployment bar bound to TelemetryReadoutUI ----------------
        static Sprite FillSprite => AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");

        static Image FilledBar(RectTransform parent, string name, float x, float y, float w, float h, Color fill)
        {
            var bg = Box(parent, name, x, y, w, h); Img(bg, new Color(0.02f, 0.02f, 0.03f, 1f), false);
            var f = Img(Stretch(bg, "Fill"), fill, false);
            f.sprite = FillSprite; f.type = Image.Type.Filled; f.fillMethod = Image.FillMethod.Horizontal; f.fillAmount = 0f;
            return f;
        }

        /// <summary>Power meter (channel 2) right above the antenna bar: title 32 px tall, SoC bar 22 px, detail lines 20-22 px.</summary>
        static void PowerMeter(RectTransform parent, float x, float y, float w, float detailH, TelemetryReadoutUI readout)
        {
            readout.powerTitleText = Txt(parent, "Power Title", "POWER  NO STREAM", 24, TextAnchor.MiddleLeft, TextCol, x, y, w, 32);
            readout.powerSocFill = FilledBar(parent, "Battery SoC Bar", x, y + 36, w, 22, new Color(0.204f, 0.827f, 0.6f, 1f));
            var d = Txt(parent, "Power Detail", "", 22, TextAnchor.UpperLeft, TextCol, x, y + 64, w, detailH);
            d.lineSpacing = 1.04f; d.verticalOverflow = VerticalWrapMode.Truncate;
            d.resizeTextForBestFit = true; d.resizeTextMinSize = 20; d.resizeTextMaxSize = 22;
            readout.powerDetailText = d;
        }

        static void AntennaBar(RectTransform parent, float x, float y, float w, TelemetryReadoutUI readout, SatelliteDeployControl deploy)
        {
            readout.antennaText = Txt(parent, "Antenna %", "ANTENNA  --", 26, TextAnchor.MiddleLeft, TextCol, x, y, w, 34);
            readout.antennaFill = FilledBar(parent, "Antenna Bar", x, y + 38, w, 22, Accent);
            readout.deploy = deploy;
        }

        // ---------------- Screen 0: Data Table ----------------
        static void BuildDataTableUI(Canvas canvas, TelemetryHub hub, SatelliteDeployControl deploy, ReplayController replay)
        {
            var root = (RectTransform)canvas.transform;
            Txt(root, "Title", "<b>DATA TABLE</b>  <size=24><color=#9AA6B8>live values, 1 Hz</color></size>", 44, TextAnchor.MiddleLeft, TextCol, 36, 14, 700, 56);
            var rb = Btn(root, "Button Replay", "REPLAY", 790, 16, 180, 56, Idle, 26);
            UnityEventTools.AddPersistentListener(rb.onClick, replay.ToggleReplay);
            var box = Box(root, "Table", 30, 80, 940, 720); Img(box, BoxBg, false);
            box.gameObject.AddComponent<RectMask2D>();
            Img(Box(box, "Column Divider", 300, 10, 2, 700), new Color(1, 1, 1, 0.12f), false);
            var keys = Txt(box, "Keys", "", 26, TextAnchor.UpperLeft, Dim, 18, 12, 270, 700);
            var vals = Txt(box, "Values", "", 26, TextAnchor.UpperLeft, TextCol, 318, 12, 610, 700);
            // One line per row in both columns (long values are clipped, never wrapped), so keys and values stay aligned.
            keys.horizontalOverflow = vals.horizontalOverflow = HorizontalWrapMode.Overflow;
            keys.verticalOverflow = vals.verticalOverflow = VerticalWrapMode.Truncate;
            keys.lineSpacing = vals.lineSpacing = 1.05f;
            keys.horizontalOverflow = vals.horizontalOverflow = HorizontalWrapMode.Overflow;   // one row per line, keeps columns aligned
            var t = canvas.gameObject.AddComponent<DataTableUI>();
            t.hub = hub; t.deploy = deploy; t.keysText = keys; t.valuesText = vals; t.refreshHz = 1f; t.showRaw = false;
        }

        // ---------------- Command banner: above the MR Earth, or lazily following the top of the view in VR ----------------
        static GameObject BuildCommandBanner(Transform centerEye, Transform trackingSpace, Transform mrGlobe, SatelliteDeployControl deploy)
        {
            var cgo = new GameObject("Command Queue Banner (above the Earth / top of view)", typeof(RectTransform));
            cgo.transform.SetParent(trackingSpace, false);
            var place = cgo.AddComponent<ComfortPlacement>();
            place.head = centerEye; place.distance = 0.95f; place.up = 0.32f; place.follow = true;   // ~19 deg above the eye line
            place.anchorAbove = mrGlobe; place.aboveHeight = 0.42f + 0.22f;                         // just over the MR Earth's north pole
            var canvas = cgo.AddComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace; canvas.sortingOrder = 15;
            var scaler = cgo.AddComponent<CanvasScaler>(); scaler.dynamicPixelsPerUnit = 2f;
            var rt = (RectTransform)cgo.transform; rt.sizeDelta = new Vector2(1300, 150); rt.localScale = Vector3.one * 0.0006f;   // 0.78 x 0.09 m
            Img(Stretch(rt, "Background"), new Color(0.06f, 0.06f, 0.08f, 0.9f), false);
            var text = Txt(rt, "Text", "", 28, TextAnchor.MiddleCenter, TextCol, 20, 8, 1260, 134);
            var banner = cgo.AddComponent<CommandQueueBanner>();
            banner.deploy = deploy; banner.text = text;
            return cgo;
        }

        // ---------------- Replay: fixed MR tabletop console + VR panel docked left of the wrist iPad ----------------
        // One ReplayController drives both views; each view is visible only in its own mode.
        static ReplayController BuildReplayPanel(Transform layout, Transform systems, TelemetryHub hub, SatelliteDeployControl deploy, out GameObject mrPanel)
        {
            var ctrlGo = new GameObject("Replay Controller");
            ctrlGo.transform.SetParent(systems, false);
            var ctrl = ctrlGo.AddComponent<ReplayController>();
            ctrl.hub = hub;
            // MR: fixed console below-front of the globe's sight line, tilted up toward the operator (no grab, no pop-up).
            var mr = BuildReplayView("Replay Console (MR tabletop, fixed)", layout, hub, deploy, ctrl, 0.00044f, out var view);
            // Lectern spot: 0.45 m ahead, 0.42 m under the screen line, tilted 35 deg up; clear of the globe (centre 1.2 m ahead, r 0.42 m).
            mr.transform.localPosition = new Vector3(0f, -0.42f, 0.45f);
            mr.transform.localRotation = Quaternion.Euler(35f, 0f, 0f);
            view.mrOnly = true;
            ctrl.views = new[] { view };
            mrPanel = mr;
            return ctrl;
        }

        static void AddVrReplayView(Transform contentRoot, ReplayController ctrl, TelemetryHub hub, SatelliteDeployControl deploy)
        {
            // Same size and spot as the iPad (1100 x 820 px at IpadPx), large type; IpadReplaySlideLayout moves the iPad aside.
            var vr = BuildReplayView("Replay (VR, main tablet spot)", contentRoot, hub, deploy, ctrl, IpadPx, out var view, large: true);
            vr.transform.localPosition = Vector3.zero;
            vr.transform.localRotation = Quaternion.identity;
            view.vrOnly = true;
            var list = ctrl.views.ToList(); list.Add(view); ctrl.views = list.ToArray();
            EditorUtility.SetDirty(ctrl);
        }

        static GameObject BuildReplayView(string name, Transform parent, TelemetryHub hub, SatelliteDeployControl deploy, ReplayController ctrl,
                                          float px, out ReplayView view, bool large = false)
        {
            // Two layouts: MR console 760 x 1000 px; VR tablet takeover 1100 x 820 px with large type.
            float W = large ? IpadW : 760f, H = large ? IpadH : 1000f;
            int titleF = large ? 34 : 36, timeF = large ? 26 : 22, rowF = large ? 26 : 22, btnF = large ? 30 : 28;
            float keyW = large ? 360f : 250f, valW = large ? 660f : 420f;
            float listY = large ? 100f : 98f, listH = large ? 520f : 700f, markY = large ? 628f : 800f, markH = large ? 48f : 44f;
            float slideY = large ? 680f : 846f, slideH = large ? 52f : 40f, btnY = large ? 744f : 906f, btnH = large ? 64f : 70f;
            float sx = large ? 60f : 36f, sw = W - 2f * sx;

            var cgo = new GameObject(name, typeof(RectTransform));
            cgo.transform.SetParent(parent, false);
            var canvas = cgo.AddComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace; canvas.sortingOrder = 12;
            var scaler = cgo.AddComponent<CanvasScaler>(); scaler.dynamicPixelsPerUnit = 2f;
            cgo.AddComponent<GraphicRaycaster>();
            var rt = (RectTransform)cgo.transform;
            rt.sizeDelta = new Vector2(W, H); rt.localScale = Vector3.one * px;
            Img(Stretch(rt, "Background"), PanelBg, true);
            Txt(rt, "Title", "<b>REPLAY</b>  <size=22><color=#9AA6B8>scrub the session log, stick scrolls</color></size>", titleF, TextAnchor.MiddleLeft, TextCol, 20, 8, W - 40, 48);
            var timeText = Txt(rt, "Time", "", timeF, TextAnchor.MiddleLeft, new Color(1f, 0.75f, 0.3f), 20, 60, W - 40, 34);

            // Scrollable key / value list (DataTableUI with raw values + power fields + command log)
            var scrollRt = Box(rt, "Scroll View", 16, listY, W - 32, listH);
            Img(scrollRt, BoxBg, true);
            var sr = scrollRt.gameObject.AddComponent<ScrollRect>();
            var viewport = Stretch(scrollRt, "Viewport");
            Img(viewport, new Color(1, 1, 1, 0.01f), true);
            viewport.gameObject.AddComponent<RectMask2D>();
            var content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(viewport, false);
            content.anchorMin = new Vector2(0f, 1f); content.anchorMax = new Vector2(1f, 1f); content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            var hl = content.gameObject.AddComponent<HorizontalLayoutGroup>();
            hl.padding = new RectOffset(14, 14, 10, 10); hl.spacing = 16;
            hl.childControlWidth = hl.childControlHeight = true; hl.childForceExpandWidth = false; hl.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var keys = Txt(content, "Keys", "", rowF, TextAnchor.UpperLeft, Dim, 0, 0, keyW, 10);
            var vals = Txt(content, "Values", "", rowF, TextAnchor.UpperLeft, TextCol, 0, 0, valW, 10);
            keys.gameObject.AddComponent<LayoutElement>().preferredWidth = keyW;
            vals.gameObject.AddComponent<LayoutElement>().preferredWidth = valW;
            keys.lineSpacing = vals.lineSpacing = 1.05f;
            sr.content = content; sr.viewport = viewport; sr.horizontal = false; sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped; sr.scrollSensitivity = 30f;
            var table = cgo.AddComponent<DataTableUI>();
            table.hub = hub; table.deploy = deploy; table.keysText = keys; table.valuesText = vals; table.refreshHz = 2f; table.showRaw = true;

            // Timeline: clickable blue anomaly markers above the slider (tall row = easy laser target)
            var markers = Box(rt, "Anomaly Markers (click to jump)", sx, markY, sw, markH);
            Img(markers, new Color(0.02f, 0.02f, 0.03f, 1f), false);
            var sliderGo = DefaultControls.CreateSlider(new DefaultControls.Resources());
            sliderGo.name = "Timeline";
            var srt = (RectTransform)sliderGo.transform;
            srt.SetParent(rt, false);
            srt.anchorMin = srt.anchorMax = new Vector2(0f, 1f); srt.pivot = new Vector2(0f, 1f);
            srt.anchoredPosition = new Vector2(sx, -slideY); srt.sizeDelta = new Vector2(sw, slideH);
            float bw = (sw - 2 * 24f) / 3f;
            var play = Btn(rt, "Button Play", "PLAY", sx, btnY, bw, btnH, Accent, btnF);
            var speed = Btn(rt, "Button Speed", "SPEED", sx + bw + 24f, btnY, bw, btnH, Idle, btnF - 2);
            var live = Btn(rt, "Button Live", "LIVE", sx + 2 * (bw + 24f), btnY, bw, btnH, new Color(0.15f, 0.6f, 0.3f, 1f), btnF);
            QuickActionsAPI.AddRayCanvasInteraction(cgo);
            QuickActionsAPI.AddPokeCanvasInteraction(cgo);
            UnityEventTools.AddPersistentListener(play.onClick, ctrl.TogglePlay);
            UnityEventTools.AddPersistentListener(speed.onClick, ctrl.NextSpeed);
            UnityEventTools.AddPersistentListener(live.onClick, ctrl.GoLive);
            view = new ReplayView { panel = cgo, timeline = sliderGo.GetComponent<Slider>(), markerRow = markers, timeText = timeText,
                                    playLabel = play.GetComponentInChildren<Text>(), speedLabel = speed.GetComponentInChildren<Text>() };
            cgo.SetActive(false);
            return cgo;
        }

        // ---------------- VR scene: translucent Earth, colour-coded ground track, Earth vector, axes toggle ----------------
        static void VrSceneExtras(EarthController earth, SpacecraftController sc, GameObject spacecraftGo, List<string> log)
        {
            // Sun a little brighter and bigger so it is easy to find (Look at Sun / Earth-up views) without washing out the scene.
            var sunR = earth && earth.sunVisual ? earth.sunVisual.GetComponent<Renderer>() : null;
            if (sunR && sunR.sharedMaterial)
            {
                const string sunPath = "Assets/EOSAT/Materials/COMBINED_SunVR_Bright.mat";
                const float glow = 1.5f, grow = 1.3f;
                if (AssetDatabase.GetAssetPath(sunR.sharedMaterial) != sunPath)   // never brighten twice
                {
                    var m = AssetDatabase.LoadAssetAtPath<Material>(sunPath);
                    if (!m) { m = new Material(sunR.sharedMaterial); AssetDatabase.CreateAsset(m, sunPath); }
                    else m.CopyPropertiesFromMaterial(sunR.sharedMaterial);
                    foreach (var prop in new[] { "_BaseColor", "_Color", "_EmissionColor" })
                        if (m.HasProperty(prop)) { var c = m.GetColor(prop); m.SetColor(prop, new Color(c.r * glow, c.g * glow, c.b * glow, c.a)); }
                    EditorUtility.SetDirty(m);
                    sunR.sharedMaterial = m;
                    earth.sunVisual.localScale *= grow;
                    log.Add($"VR Sun: colour / glow x{glow}, size x{grow}");
                }
            }

            if (earth && earth.earthBody)
            {
                var r = earth.earthBody.GetComponent<Renderer>();
                if (r && r.sharedMaterial && r.sharedMaterial.HasProperty("_Alpha"))
                {
                    const string path = "Assets/EOSAT/Materials/COMBINED_EarthVR_Translucent.mat";
                    var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                    if (!m) { m = new Material(r.sharedMaterial); AssetDatabase.CreateAsset(m, path); }
                    else m.CopyPropertiesFromMaterial(r.sharedMaterial);
                    m.SetFloat("_Alpha", 0.8f);
                    EditorUtility.SetDirty(m);
                    r.sharedMaterial = m;
                    log.Add("VR Earth: translucent copy of its material (alpha 0.8); MR globe stays solid");
                }
                var gt = new GameObject("Ground Track (next orbit, colour-coded)");
                gt.transform.SetParent(earth.earthBody, false);
                var lr = gt.AddComponent<LineRenderer>();
                lr.widthMultiplier = 0.035f; lr.numCapVertices = 2;
                lr.sharedMaterial = AssetDatabase.GetBuiltinExtraResource<Material>("Sprites-Default.mat");
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                gt.AddComponent<GroundTrackOverlay>().spacecraft = sc;
                log.Add("VR ground track: next orbit on the Earth, yellow sunlit / violet eclipse / cyan station pass");
            }
            if (!spacecraftGo) return;
            var sunVec = spacecraftGo.GetComponentInChildren<SunVector>(true);
            if (sunVec)
            {
                var ev = new GameObject("Earth Vector (to Earth centre)");
                ev.transform.SetParent(sunVec.transform, false);
                var lr = ev.AddComponent<LineRenderer>();
                lr.widthMultiplier = 0.005f; lr.numCapVertices = 2;
                lr.sharedMaterial = MakeTransparent("COMBINED_EarthVector", new Color(0.3f, 1f, 0.6f, 1f));
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                sunVec.earthLine = lr;
                EditorUtility.SetDirty(sunVec);
                log.Add("VR: Earth-centre vector (green) next to the Sun vector (yellow)");
            }
            foreach (var t in spacecraftGo.GetComponentsInChildren<Transform>(true))
                if (t.name == "Body Axes" && !t.GetComponent<AxesToggle>()) t.gameObject.AddComponent<AxesToggle>();
        }

        // ---------------- VR: Controls guide strip docked above the iPad (display only) ----------------
        static VrControlsLegend BuildVrControlsLegend(Transform contentRoot)
        {
            var go = new GameObject("VR Controls Guide (above iPad)", typeof(RectTransform));
            go.transform.SetParent(contentRoot, false);
            go.transform.localPosition = new Vector3(0f, IpadH * IpadPx * 0.5f + LegendGap, 0f);
            go.transform.localRotation = Quaternion.identity;
            var canvas = go.AddComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 2f;            // no GraphicRaycaster: never takes a laser
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = new Vector2(LegendW, LegendH); rt.localScale = Vector3.one * IpadPx;   // 0.33 x 0.045 m
            var strip = Stretch(rt, "Strip");
            Img(strip, new Color(0.04f, 0.05f, 0.07f, 0.88f), false);
            Text Row2(string n, float y)
            {
                var t = Txt(strip, n, "", 24, TextAnchor.MiddleLeft, TextCol, 24, y, LegendW - 48, 72);
                t.resizeTextForBestFit = true; t.resizeTextMinSize = 18; t.resizeTextMaxSize = 24;   // French is longer
                t.verticalOverflow = VerticalWrapMode.Truncate;
                return t;
            }
            var legend = go.AddComponent<VrControlsLegend>();
            legend.visual = strip.gameObject;
            legend.leftRow = Row2("Legend Left", 14); legend.rightRow = Row2("Legend Right", 94);
            legend.leftRow.text = VrControlsLegend.LeftText; legend.rightRow.text = VrControlsLegend.RightText;
            return legend;
        }

        // ---------------- Controller button callouts (both controllers, both modes) ----------------
        // Button spots / label offsets are controller-local metres for Quest Touch Plus (Quest 3); tune per headset in the Inspector.
        static ControllerButtonCallouts BuildControllerCallouts(Transform leftHand, Transform rightHand, Transform head)
        {
            ControllerButtonCallouts.CalloutDef D(string id, string hint, Vector3 at, Vector3 label, string mr, string vr, bool hideInVR = false) =>
                new ControllerButtonCallouts.CalloutDef { id = id, anchorChildHint = hint, fallbackAnchorLocal = at, labelOffsetLocal = label,
                                                          mrLabel = mr, vrLabel = vr, hideInVR = hideInVR };
            // Short labels (<= 22 chars) on a wide outer fan, 7+ cm apart; GRIP well outside the hand. Right mirrors left (+x).
            Vector3 Y = new Vector3(-0.14f, 0.16f, 0.02f), Stick = new Vector3(-0.18f, 0.09f, 0.01f), X = new Vector3(-0.19f, 0.02f, -0.01f),
                    Trig = new Vector3(-0.16f, -0.05f, 0.08f), Grip = new Vector3(-0.18f, -0.11f, -0.02f);
            Vector3 M(Vector3 v) => new Vector3(-v.x, v.y, v.z);
            var left = new[]
            {
                D("THUMBSTICK", "thumbstick", new Vector3(0.012f, 0.008f, 0.01f), Stick, "Click: Passthrough", "Orbit 360°"),
                D("Y", "button_y", new Vector3(-0.006f, 0.006f, 0.022f), Y, "Switch Scene", "Switch Scene"),
                D("X", "button_x", new Vector3(-0.012f, 0.004f, 0.008f), X, "Click UI", "Recenter / Click"),
                D("TRIGGER", "trigger", new Vector3(0.002f, -0.01f, 0.03f), Trig, "Click / Drag / Spin", "Click UI"),
                D("GRIP", "grip", new Vector3(0.012f, -0.03f, -0.005f), Grip, "Hand Grab", "", true),
            };
            var right = new[]
            {
                D("THUMBSTICK", "thumbstick", new Vector3(-0.012f, 0.008f, 0.01f), M(Stick), "Click: Passthrough", "Zoom"),
                D("B", "button_b", new Vector3(0.006f, 0.006f, 0.022f), M(Y), "Switch Scene", "Switch Scene"),
                D("A", "button_a", new Vector3(0.012f, 0.004f, 0.008f), M(X), "Click UI", "Recenter / Click"),
                D("TRIGGER", "trigger", new Vector3(-0.002f, -0.01f, 0.03f), M(Trig), "Click / Drag / Spin", "Click UI"),
                D("GRIP", "grip", new Vector3(-0.012f, -0.03f, -0.005f), M(Grip), "Hand Grab", "", true),
            };
            var lineMat = AssetDatabase.GetBuiltinExtraResource<Material>("Sprites-Default.mat");
            ControllerButtonCallouts first = null;
            foreach (var (hand, ctrl, defs) in new[] { (leftHand, OVRInput.Controller.LTouch, left), (rightHand, OVRInput.Controller.RTouch, right) })
            {
                if (!hand) { Debug.LogWarning("[EOSAT Combined] hand anchor missing - no controller callouts there"); continue; }
                var go = new GameObject("Controller Button Callouts");
                go.transform.SetParent(hand, false);
                var c = go.AddComponent<ControllerButtonCallouts>();
                c.controller = ctrl; c.head = head; c.callouts = defs; c.lineMaterial = lineMat; c.pillSprite = FillSprite;
                if (!first) first = c;
            }
            return first;
        }

        // ---------------- Localization: LocalizedText on every Text no script writes to ----------------
        static int LocalizeStaticTexts()
        {
            var written = new HashSet<Object>();
            foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!mb || mb is Graphic || mb is InputField) continue;
                var it = new SerializedObject(mb).GetIterator();
                while (it.Next(true))
                    if (it.propertyType == SerializedPropertyType.ObjectReference && (it.objectReferenceValue is Text || it.objectReferenceValue is TextMesh))
                        written.Add(it.objectReferenceValue);
            }
            int n = 0;
            foreach (var t in Object.FindObjectsByType<Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (written.Contains(t) || string.IsNullOrEmpty(t.text) || t.GetComponent<LocalizedText>() || t.GetComponentInParent<Dropdown>(true)) continue;
                var field = t.GetComponentInParent<InputField>(true);
                if (field && field.placeholder != t) continue;          // typed text stays as typed; placeholders are translated
                t.gameObject.AddComponent<LocalizedText>();
                n++;
            }
            // Static 3D labels (SUN, ECI axes...). Body-axis letters are rewritten live by RollAxisDisplay: leave those.
            foreach (var tm in Object.FindObjectsByType<TextMesh>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (written.Contains(tm) || string.IsNullOrEmpty(tm.text) || tm.text.Trim().Length <= 1 || tm.GetComponent<LocalizedText>()) continue;
                tm.gameObject.AddComponent<LocalizedText>();
                n++;
            }
            return n;
        }

        static Dropdown SourceDropdown(RectTransform parent, float x, float y, float w, float h)
        {
            var go = DefaultControls.CreateDropdown(new DefaultControls.Resources());
            go.name = "Source Drop-down";
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y); rt.sizeDelta = new Vector2(w, h);
            var dd = go.GetComponent<Dropdown>();
            dd.options = new List<Dropdown.OptionData> { new("SIMULATION (local)"), new("TCP 8100 / 8102") };
            dd.SetValueWithoutNotify(0);
            ((RectTransform)dd.template).sizeDelta = new Vector2(0f, h * 2.3f);       // room for both options
            var item = dd.template.GetComponentInChildren<Toggle>(true);
            if (item) { ((RectTransform)item.transform).sizeDelta = new Vector2(0f, h); ((RectTransform)item.transform.parent).sizeDelta = new Vector2(0f, h); }
            foreach (var txt in go.GetComponentsInChildren<Text>(true)) { txt.font = UiFont; txt.fontSize = 26; txt.color = Color.black; }
            dd.RefreshShownValue();
            return dd;
        }

        // =====================================================================================
        // Small UI helpers (legacy uGUI, pixel coordinates from the top-left corner)
        // =====================================================================================
        static Font UiFont => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        static RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f); rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y); rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        static RectTransform Center(Transform parent, string name, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero; rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        static RectTransform Stretch(RectTransform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }

        static Image Img(RectTransform rt, Color c, bool raycast)
        {
            var i = rt.gameObject.AddComponent<Image>(); i.color = c; i.raycastTarget = raycast; return i;
        }

        static Text Txt(Transform parent, string name, string text, int size, TextAnchor align, Color c, float x, float y, float w, float h)
        {
            var rt = Box(parent, name, x, y, w, h);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = UiFont; t.fontSize = size; t.alignment = align; t.color = c; t.text = text;
            t.supportRichText = true; t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        static Button Btn(Transform parent, string name, string label, float x, float y, float w, float h, Color bg, int fontSize)
        {
            var rt = Box(parent, name, x, y, w, h);
            var img = Img(rt, bg, true);
            var b = rt.gameObject.AddComponent<Button>(); b.targetGraphic = img;
            var colors = b.colors; colors.highlightedColor = new Color(0.85f, 0.93f, 1f, 1f); colors.pressedColor = new Color(0.6f, 0.75f, 0.9f, 1f); colors.fadeDuration = 0.08f; b.colors = colors;
            // 10 px side insets; best fit shrinks long (French) labels instead of clipping them.
            var t = Txt(rt, "Label", "<b>" + label + "</b>", fontSize, TextAnchor.MiddleCenter, TextCol, 10, 0, w - 20, h);
            t.resizeTextForBestFit = true; t.resizeTextMinSize = Mathf.Min(fontSize, Mathf.Max(16, fontSize - 6)); t.resizeTextMaxSize = fontSize;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            return b;
        }

        static void SetProps(Object target, params (string name, object value)[] props)
        {
            var so = new SerializedObject(target);
            foreach (var (name, value) in props)
            {
                var p = so.FindProperty(name);
                if (p == null) { Debug.LogWarning($"[EOSAT Combined] {target.GetType().Name} has no property '{name}'"); continue; }
                switch (value)
                {
                    case float f: p.floatValue = f; break;
                    case bool b: p.boolValue = b; break;
                    case int i: p.intValue = i; break;
                    case Object o: p.objectReferenceValue = o; break;
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static Material MakeLit(string name, Color c, float metal, float smooth)
        {
            string path = $"Assets/EOSAT/Materials/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", c); m.SetFloat("_Metallic", metal); m.SetFloat("_Smoothness", smooth);
            EditorUtility.SetDirty(m);
            return m;
        }

        static Material MakeTransparent(string name, Color c)
        {
            string path = $"Assets/EOSAT/Materials/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("Universal Render Pipeline/Unlit")); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find("Universal Render Pipeline/Unlit");
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
