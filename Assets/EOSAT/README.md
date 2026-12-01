# EOSAT-1 Visualizer (GNG1103 Group 13 prototype)

Open `Assets/Scenes/EOSAT_Visualization.unity` and press **Play**. A built-in simulated feed starts immediately.
Rebuild the scene any time with **EOSAT > Build Visualization Scene** (this overwrites that scene file).

## Controls
| Input | Action |
|---|---|
| Mouse drag | Orbit camera |
| Scroll | Zoom |
| 1 / 2 | Follow spacecraft / Earth view |
| H | Show/hide the quick guide |
| P / A | (simulated feed) toggle panels / cycle antenna stowed > deployed > jammed |
| F / B / G | (simulated feed) pause feed / send bad packet / fast spin |

## Using your SolidWorks model
1. In SolidWorks: **File > Save As > OBJ** (`*.obj`). Tick "save as one file" if asked; any units are fine.
2. Drag the `.obj` into `Assets/EOSAT/Models/` in Unity's Project window.
3. Click the imported model in the Project window, then **EOSAT > Use Selected As Spacecraft Model**.
   It is centred, scaled so the longest side is 37 cm, and the placeholder box is hidden.
4. Rotate the `CustomModel` object so its faces match the X/Y/Z arrows (OBJ files often arrive Y-up), then save the scene.
5. **EOSAT > Restore Placeholder Model** brings the box back.

The placeholder's solar panels and antenna animate. A single-mesh OBJ can't, so for animated deployables export
the panels/antenna as separate parts and assign their pivots to `DeployablesAnimator` on the Spacecraft object.

## Live telemetry (TCP)
Select **Telemetry**, set **Source = Tcp**, host/port (8100), then Play. Messages are JSON objects, newline-separated or back-to-back:
```json
{"t": 1791460000.0, "pos_eci_km": [6878.1, 0.0, 0.0], "q": [0.86, -0.48, 0.10, 0.14],
 "panels": "deployed", "antenna": "stowed", "eclipse": false}
```
Only `pos_eci_km` and `q` are required. `q` is body-to-ECI; untick *Quaternion Scalar First* if the tool sends `[x, y, z, w]`.
When the client's test tool format is known, adjust the field names in `Scripts/Telemetry.cs`.

To test the network path now: `python Tools/telemetry_test_server.py` (options: `--stall-every 30 --stall-for 8`, `--bad-every 15`, `--warp 1`).

## How it meets Deliverable B (Table 1 / target specs)
| # | Criterion | Implementation |
|---|---|---|
| 1 | ECI position over TCP into a scaled 3D scene | `TelemetryHub` + `TcpJsonClient`; 1 unit = 1000 km, ECI mapped to Unity with Z = north |
| 2 | Quaternion attitude on 10x23x37 cm model | `SpacecraftController` converts body-to-ECI quaternion; placeholder box is 10x23x37 cm |
| 3-4 | Body axes and frames of reference | Labelled X/Y/Z body axes on the spacecraft, ECI axes through Earth, yellow Sun vector |
| 5 | Smooth, no jumps, spin warning | Interpolation between 1 Hz samples at full frame rate; spin limited to 45 deg/s, warning above 30 deg/s |
| 6 | Stalled / bad data | Rejects malformed packets; screens dim below 1 Hz, above 60 % dropouts in 20 s or after 7 s of silence; the orbit keeps propagating, then re-joins smoothly |
| 7-8 | Panels / antenna state | Animated (30 s panel deploy, antenna stowed/deployed/jammed) with text labels |
| 9 | Eclipse / sunlight | From telemetry if sent, otherwise cylindrical Earth-shadow check |
| 10 | Recognisable Earth, day/night | Textured Earth rotated by Greenwich sidereal time; custom day/night shader with city lights |
| 11 | Both visible despite scale | Spacecraft drawn ~600,000x true size (~220 km long), Earth at true scale |
| 12-13 | Uncluttered HUD, quick guide | Two status lines, 22 px (~16 pt) text, one banner only when needed, first-run guide (H) |

The visualizer does no orbit propagation (constraint): orbit maths exists only in the simulated feed / test server.

## Combined scene setup (Nov 10 playtest changes)

Everything below is built by **EOSAT > Build Combined Scene (MR tabletop + VR orbit)**. Rerun that menu, open `EOSAT_Combined`, then check or tune these in the Inspector.

**1. VR wrist iPad** (`OVRCameraRig/TrackingSpace/LeftHandAnchor/Wrist iPad (VR, left wrist)`)
- `WristTablet`: Face User **on** floats the iPad 13 cm above the wrist, turned toward your eyes. Turn it **off** for a rigid watch-face mount, then tune Rigid Local Position / Euler in the headset.
- Canvas: `TelemetryReadoutUI` (data), `TabletUIController` (Antenna / Solar Panels / MR-VR toggles), `OrbitTargetToggleUI` (camera target), `ConnectionUIManager` (Source Drop-down, IP field, keypad).
- **Connections** row = toggle: it shows or hides `Connections Panel (toggle)` through its On Value Changed → `GameObject.SetActive`.
- **Controls**: the iPad and MR Telemetry Data **Controls** rows show / hide the button callouts on both controllers (`ControllerButtonCallouts.SetShown`). **Replay** is docked to the right of the iPad (Euler 0, -15, 0) and moves / hides with the wrist.
- `Environment Switcher`: **VR Only Objects** = iPad; **MR Only Objects** = the Connection / Flight Map / Telemetry screens, so there is no Flight Map in VR.

**2. MR Earth + mini Sun** (`Environment_MR/Globe Pivot`)
- No `TabletopZoom` component = fixed size. `Environment Switcher > Tabletop Zoom` stays empty.
- `Grabbable`: One Grab Transformer **and** Two Grab Transformer = `RotateInPlaceTransformer`. Grabbing spins **only the Earth** about its polar axis (`EarthController.userSpinDeg`); the globe, orbit, satellite and mini Sun never move. Swing Gain 3.5 = degrees of spin per degree of hand movement around the axis.
- `MrSunLight`: Marker Distance 0.9 m. The `Sun` sphere is no longer in `TelemetryOverlay > Extra Data Objects`, so it is always visible.

**3. Moving screens** (each `Screen - …` root): see *Nov 29 update* below. Each of the 4 edge strips takes a laser grab (`RayPanelMoveProvider`) or a near grab. There are no layout slots.

**4. Data + deployables**
- `Systems/Deployables Control`: Deployables = MR model, Mirrors = VR spacecraft, Hub = Telemetry. A missing hub or animator is found or warned about at runtime. Manual overrides clear on a source switch or when data returns.
- Data states: **LIVE** / **DELAYED** / **GHOST** / **LOST** (`TelemetryHub.State`). The PREDICTION MODE veil follows `TelemetryHub.Degraded` (below 1 Hz, more than 60 % dropouts in 20 s, or 7 s silent). The orbit keeps propagating meanwhile (`SpacecraftController > Max Prediction Sec` 5400 s, attitude capped at 60 s), then re-joins smoothly.
- Tabletop overlay: ALT and VEL come from the received frames (same as the Telemetry screen). The orbit path only shows while the replay file is the live source. The status line shows the data state.

## Nov 11 features: setup steps

The builder does all of this too. These are the manual steps, or what to check after a rebuild.

## Nov 20 update (telemetry links, commands, flight map, VR views, replay)

Rebuild with **EOSAT > Build Combined Scene**, then run **EOSAT > Run Self-Tests**.

**Telemetry links**: there is no loading screen. The scene starts live. `TelemetryHub` keeps at most 7 s of frames (`MaxBufferSeconds`), only for smoothing. Between packets the spacecraft is extrapolated every frame.
- 8101: live simulation over WebSocket. The default is `wss://ops.cgo.live/VR`. In the address field you can also type an IP, `IP/VR` or a `ws(s)://` URL. The Connection screen and iPad have **OPS SERVER** and **/VR** buttons.
- 8103: power stream (battery, temperatures, bus voltage, generated / consumed, panel power, face currents, load shed). It goes to the same host and path on port 8103 (`Power Uri Override` changes that). It is parsed generically (`FlatJson` → `PowerSample`, fields found by name).
- 8104: command back-channel, same host and path (`Command Uri Override`). It carries `{"type":"command","command":"DEPLOY_PANEL_A", "approval":"FLIGHT_COMMANDER", ...}`.
- Catch system: the screens dim if the rate drops below 1 Hz, if more than 60 % of the last 20 s is missing, or after 7 s with no data. The orbit keeps propagating meanwhile. `TelemetryHub.Degraded` / `DegradedReason` hold the state.

**Deployables and commands**: Panel A (right hinge, wing +Y) and Panel B (left hinge, wing −Y) each go 0–90° from their telemetry fraction. A panel that stops between 2 % and 98 % for 10 s shows **STUCK** and leaves a replay marker. The panel rotation angle is ignored. The antenna is a binary half-wave dipole: stowed or deployed.
- The DEPLOY buttons (PANEL A, PANEL B, PANELS A + B, ANTENNA) never move the model. They send the command on 8104, and the banner at the top of the view says it is queued to the Flight Commander. The model moves, and the banner turns green ("executed"), only when telemetry shows the deployment.

**Live vs Replay**: live panels show only lat / lon / alt, deployments, battery / temperature and link / command status. **REPLAY** (Data Table button or iPad toggle) opens a pop-up **Replay window** 0.8 m ahead, slightly right, with a grab bar: grab the bar to put it wherever it is easiest to read. It lists all telemetry: raw ECI, quaternion, every power field and the command / anomaly log. Below the list is a timeline with blue marker buttons for rejects, gaps, stuck panels and a jammed antenna (46 px hit area each, the tick widens and brightens on hover). Click a marker to jump to it. **LIVE** returns to the live feed.

## Nov 21 comfort update

- **Simulation Mode** (switch under the DEPLOY buttons, MR Telemetry screen and iPad): the model resets to stowed and the deploy buttons preview the antenna pop and Panel A / B opening to 90° locally. Nothing is sent and telemetry deploy states are ignored; the banner says SIMULATION MODE. Switching it off returns the model to the telemetry state.
- **Command banner**: no command status on the iPad any more. The banner floats just above the MR Earth, or (VR) sits ~19° above the eye line and only glides back when you look more than 22° away (`ComfortPlacement`, lazy follow, not head-locked).
- **MR Earth**: grab spins only the Earth about its polar axis, gain 3.5; globe and mini Sun stay fixed.
- **Panels**: screens sit 0.9 m away (were 1.5 m) and are scaled so text looks slightly larger than before. Laser = push / pull + tilt only; grab bar = free move.
- **IP field**: point at an octet to highlight it; stick up / down or A / X (+1) changes it.
- **VR**: the controls guide is no longer pinned top-left; the iPad **Controls** toggle opens it centred, 0.8 m ahead. The VR Sun is 1.5x brighter and 1.3x bigger (`COMBINED_SunVR_Bright.mat`).
- **Replay**: grabbable pop-up window instead of the head-locked right panel.

**VR camera** (`OrbitalViewerLocomotion`): the left stick orbits the spacecraft, the right stick zooms. Both stop while a ray is on a panel. The iPad **VIEWPOINT** buttons:
- FREE
- EARTH: north up, looking at Earth
- SUN: north up, looking at the Sun
- NADIR: spacecraft-fixed
- PANEL: spacecraft-fixed, looking at the solar panel

NADIR and PANEL lock out above 10°/s spin (tumble lock). Set the solar panel face with `Solar Panel Normal Local`; the default is the zenith face, which is an assumption to check against the CAD.

**VR scene**:
- The Earth is translucent (`EarthDayNight` `_Alpha` 0.8, on a material copy; the MR globe stays solid).
- The next-orbit ground track is drawn on the Earth: yellow sunlit, violet eclipse, cyan station pass.
- A green Earth-centre vector sits next to the yellow Sun vector.
- The body axes are shown by default. The iPad toggle "Quaternion axes" hides them (`AxesToggle`).

**MR**:
- The globe is 84 cm across, and the Earth spin gain is 3.5.
- Screens are 0.72 mm/px at 0.9 m (Flight Map 0.52 mm/px); the iPad is 0.33 x 0.25 m.
- When a ray hovers a panel (`UiHoverNav`): the highlight follows the pointer, stick flicks move between buttons, the IP octet under the pointer is highlighted and steps with up / down or A / X, A / X clicks buttons, and holding the stick scrolls the replay list.

**Flight Map** (0.83 m wide screen at 0.9 m):
- Time: date, UTC clock, MET, sim / rate chips.
- Next passes: in contact or LOS-in countdown, plus a station table with AOS / LOS / max elevation.
- Link box.
- Ground track: the next orbit (94.5 min) solid and later orbits dotted, with markers for INUVIK / IQALUIT / SVALBARD / O'HIGGINS / TROLL and AOS callouts.
- Plan strip: the next orbit, then 24 h with contacts / activities / eclipse.
- Budgets.

Passes and eclipses come from `OrbitPredictor`: circular propagation of the observed orbit, refreshed every 20 s. Budgets the stream does not provide (data fill, activity plan) show "no MCS URL configured" instead of invented numbers.

**Quaternion axis visualizer**
1. Under the satellite model (the object `SpacecraftController` rotates), add an empty child `Body Axes`, position 0, rotation 0.
2. Add **QuaternionAxesGizmo**. Length is in the model's local units (MR model: 0.03; scale up for larger models). Width is in metres.
3. Press Play. X = red, Y = green, Z = blue arrows follow the telemetry quaternion every frame (they are created at runtime and not saved in the scene).

**Antenna deployment %**: the feed may send `"antenna": {"fraction": 0.45}` or `{"percent": 45}`. If it does, the bar under the telemetry readout shows it. If it doesn't, it shows the animated state with "(state)". `TelemetryReadoutUI` has the Antenna Fill (filled Image) and Antenna Text fields.

**Data table**: `Screen - Data Table` (MR) > `DataTableUI` with Keys / Values Text. Refresh Hz is 1. Errors show red and warnings orange. **Show Raw** (on only in the Replay panel) adds ECI, quaternions, all power fields and the command log.

**EN / FR**: there is a "FRANÇAIS" toggle (`LanguageToggle`) on the Connection screen and the iPad. Code-set text goes through `LocalizationManager.Tr()`. Static labels have `LocalizedText`. Add new translations to `LocalizationManager.Fr` (English phrase → French). The choice is saved in PlayerPrefs.

**Controller callouts**: `Left/RightHandAnchor/Controller Button Callouts` > `ControllerButtonCallouts`. Dark pill labels joined to each button by a curved line; text follows the mode (MR / VR) and language. Grip is hidden in VR, Left Wrist in MR, and the set hides while the controller is untracked. Button spots (`fallbackAnchorLocal`) and label spots (`labelOffsetLocal`) are controller-local metres: tune them in the Inspector for Quest 2 vs Quest 3 controllers.

## Nov 29 update (Start Menu, window edges, Globe Anchor, x-ray)

- **Start Menu** (`Start Menu (MR launch card)`, `StartMenuController`): the only thing shown at launch, 1.0 m ahead at eye height, in passthrough. It has the title, EN / FR, the data source (**SIMULATION (local)**, the default, or **OPS LIVE** `wss://ops.cgo.live/VR`), then **START TABLETOP (MR)** or **START ORBIT (VR)**. Until a mode is picked, everything else is hidden and B / Y / V do nothing (`EnvironmentSwitcher.waitForStartMenu`, `ReadyToSwitch`, `BeginSession`).
- **MR placement**: the globe and screens are placed once, from your gaze, the first time MR starts (Start Tabletop, or the first switch to MR after Start Orbit). After that `EyeLevelSpawner` never re-places by itself (no HMD-mounted re-place). Switching to MR always resets the VR orbit camera to the room first (`ResetToRoom`).
- **Screens**: they start on a 1.40 m arc at -82 / -38 / +38 / +82°. Grab any edge (top, bottom, left or right; 5.5 cm strips) with the laser or a hand. The grabbed point rides the laser, and the stick or a hand push / pull sets the distance (0.45 to 2.4 m). There is no pill and no snap slot. A white border (`WindowHoverBorder`) is hidden at rest, faint on canvas hover, stronger on edge hover and strongest while grabbed.
- **Globe**: `Globe Anchor` (placement and move) holds `Globe Pivot` (spin only). Grab the faint ring under the Earth (`Globe Move Ring`) to move the whole globe, which stays upright. Grab the Earth itself to spin it.
- **X-ray**: a 2.8 cm yellow dot on the MR satellite and a ghost orbit line show through the Earth when they are behind it (`EOSAT/OccludedOverlay`, ZTest Greater). The MR Earth must stay opaque so it writes depth.
- **VR Status HUD**: it no longer follows the head.

## Nov 30 update (Pass 4: globe laser spin, recenter, replay, iPad, callouts)

- **Globe laser spin**: the laser grab now starts at the Earth's centre (`RayGlobeSpinProvider`), so `RotateInPlaceTransformer` spins the Earth by the sideways sweep of the laser across your view (240°/m, so a 25 cm sweep turns it 60°). A near-hand grab on the surface still turns the grabbed point. The globe never moves while spinning.
- **Start Menu**: it waits until your head is steady before placing itself, keeps eye height between 1.05 and 1.75 m, re-centres when the headset is put back on, and has a **RECENTER** button.
- **RECENTER VIEW** (MR Telemetry screen and VR iPad): MR re-places the globe and screens in front of you; VR resets the orbit camera. Both also re-snap the HUD and the command banner (`EnvironmentSwitcher.RecenterCurrentView`).
- **Replay**: pause freezes the satellite exactly (no prediction drift), the slider no longer creeps while paused, and scrubbing interpolates between logged samples (`TelemetrySample.Lerp`).
- **VR iPad**: rigidly mounted to the left controller with light smoothing (Face User off). Replay takes over the iPad's main spot (large 1100×820 layout) while the normal iPad slides to the right (`IpadReplaySlideLayout`). FRANÇAIS and Connections fit on one line.
- **Controller callouts**: short labels on a wider fan (≥ 7 cm apart, max 24 characters), smaller text (22 px, 0.3 mm/px), drawn above other UI.
- Physical headset checks: NOT TESTED (requires physical headset).

## Nov 30 update (Pass 5: Flight Map fit, iPad above the controller ring, VR controls guide, no status HUD)

- **Flight Map left column**: rebalanced (Time / Next passes / Link / Budgets, 10 px gaps). One pass-table header only. LINK shows all 4 lines (headline 32 pt). BUDGETS is one item per line and ends above the SoC bar. All three boxes clip (`RectMask2D`).
- **VR iPad**: mounted 20 cm above and 9 cm ahead of the left controller, tilted 36°, so the Quest 2 tracking ring no longer covers the bottom rows.
- **VR controls**: in VR the 3D controller pills are hidden (`ControllerButtonCallouts.hideInVrMode`). A display-only **VR Controls Guide** strip sits 1.6 cm above the iPad (`VrControlsLegend`) and follows the same Controls toggle. Left stick orbits, right stick zooms (matches `OrbitalViewerLocomotion`). MR keeps the 3D callouts.
- **VR Status HUD removed** (the iPad already shows the readout); the iPad Body axes row is full width.
- Physical headset checks: NOT TESTED (requires physical headset).

## Nov 30 update (Pass 6: "Switch Scene" naming, higher spawn)

- **Switch Scene**: the MR / VR toggles, the B / Y callouts and the VR Controls Guide now say **Switch Scene** (FR "Changer de scène"). The Start Menu buttons read **TABLETOP SCENE** / **ORBIT SCENE**. Status lines: "TABLETOP SCENE | ..." / "ORBIT SCENE | L stick orbit, R stick zoom". A thumbstick click is still **Passthrough**.
- **Spawn height**: the globe sits 12 cm below eye level (was 28), the screens at eye level (was 14 cm below), the Start Menu 4 cm above the gaze. Eye-height clamp is 0.95 to 1.80 m; the Start Menu band is 1.15 to 1.85 m.
- Narrow iPad toggle labels shrink (22 down to 16 px) instead of wrapping.
- Physical headset checks: NOT TESTED (requires physical headset).

## Dec 1 update (Pass 7: ICD Issue 2, power meter, readability)

**Protocol (EOSAT1_VR_kit, ICD smo-vr/1 Issue 2).** One address drives all three channels:

| Channel | Content | TCP | WebSocket (local) | Cloud |
|---|---|---|---|---|
| 1 | state (+ 1 Hz status from the headset) | 8100 | 8101 `/vr` | `wss://ops.c2o.live/vr` |
| 2 | state + power block | 8102 | 8103 `/vr` | `wss://ops.c2o.live/vr/power` |
| 3 | deploy requests / replies | 8104 | 8105 `/vr/requests` | `wss://ops.c2o.live/vr/requests` |

- Address field accepts ports 8100 / 8102 (TCP), 8101 / 8103 (WS) or 443 (wss). Main stream on 8102 = no extra power client.
- Requests: `{"type":"request","request":"deploy_antenna","team":"T13"}`. Replies on the banner: PENDING (R1) amber, SENT green, DECLINED: note red, REJECTED: reason amber, EXPIRED grey. The model only moves when telemetry shows the deployment.
- Status heartbeat (§7): 1 Hz on channel 1, bits 1 RX_OK, 2 PARSE_OK, 4 RENDERING, 8 DATA_FRESH, 16 DEPLOY_SHOWN, 32 FRAMERATE_OK; state OK when bits 0-3 are all set.
- Solar wings stay fixed flaps (0-90° from `deploy.wing_*.fraction`); `sada_angle_deg` is never used.
- Local replay reads `StreamingAssets/sample_vr_power.ndjson` (falls back to `sample_vr_frames.ndjson`).

**Power meter** (VR iPad + MR Telemetry Data, above the antenna bar): "BATT 95%  +4.2 W CHG" (green charging, amber / red discharging), SoC bar (green ≥ 50 %, amber 25-49 %, red < 25 %), "GEN · USE · BUS · °C" and "WINGS A · B" with LOAD SHED S{n} / STR A/B OFF badges; "POWER  NO STREAM" after 15 s. Flight Map budgets and the Data Table show the same values.

**Readability:** screens 0.82 mm/px (map 0.62, telemetry 0.76) on a 1.48 m arc; iPad 0.35 mm/px mounted 22 cm above the controller; text 20 px minimum, best fit on buttons, toggles and status lines; short iPad subtitles; Follow Satellite button #C25E00. All new strings have French.

- Physical headset checks: NOT TESTED (requires physical headset).

## Dec 1 update (Pass 8: replay stability, orbit direction, one address, TCP only)

**TCP only.** WebSocket and the ops server are gone (client, buttons, `/vr`). Sources: SIMULATION or TCP: state 8100 (or 8102), power 8102, requests 8104, all on one IP. The address field takes `192.168.1.20`, `:8100` / `:8102` or `tcp://`; `ws://` / `wss://` are refused. Start Menu: SIMULATION or LIVE TCP.

- **New source / new address = new session:** the hub leaves Replay, clears the log, buffer and freshness state, then fires `SessionReset` and `Resynced`. The model, trails, ground track and Flight Map wait for the new first frame and snap to it, so there's no 3 s glide across the orbit and old 2026-08-20 frames don't mix with live ones.
- **No crazy Earth spin:** `TelemetrySample.Lerp` never blends across a time jump > 120 s, time going backwards (loop wrap), a missing timestamp or > 45° of orbit. Replay snaps there instead.
- **Replay slider:** the thumb belongs to the laser while dragging. Play pauses its advance and resumes from the dropped spot. One full resync on release. The 24 h Flight Map prediction and the VR ground track wait for 0.2 s of rest and redraw when the replayed clock moves > 90 s.
- **Flight direction:** the orbit pole and rate (per sim second) come from `vel_eci` on every frame (first frame, Replay and live), else from the last 2 frames < 120 s apart. A map jump > 25° restarts the past track (no backwards dots).
- **VR comfort:** in Follow Satellite, a new source blinks the view, and any satellite jump > 0.5 units re-frames the camera on the space side instead of carrying the player across space.
- **One address everywhere:** the MR Connection screen and the iPad Connections panel share the typed address as you type, and SET IP / 127.0.0.1 / CLEAR update both.

- Physical headset checks: NOT TESTED (requires physical headset).

## Credits
- Earth day and night textures: NASA Blue Marble / Earth at Night derived maps, via the three.js examples repository (MIT).
- Code drafted with Claude (Anthropic) AI assistance. Cite per course policy.
