// ReplayController.cs - Replay Mode: scrub back through this session's telemetry log.
// While replaying, the hub stops driving the scene with live frames (they are still logged) and this script
// feeds logged frames through hub.EmitReplay instead, so every model / panel shows the replayed moment.
// The timeline gets one clickable blue marker per error / anomaly (rejected frame, data gap, stuck panel, jam...);
// clicking it jumps a little before the event. "Live" returns to the live feed.

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Eosat.MR
{
    /// <summary>One replay window (MR tabletop console or VR panel beside the wrist iPad). All views stay in sync.</summary>
    [System.Serializable]
    public class ReplayView
    {
        public GameObject panel;
        public Slider timeline;
        public RectTransform markerRow;
        public Text timeText;
        public Text playLabel;
        public Text speedLabel;
        [Tooltip("Shown only in MR tabletop mode / only in VR mode (both off = shown in either).")]
        public bool mrOnly, vrOnly;
        [System.NonSerialized] public List<GameObject> markers = new List<GameObject>();
    }

    public class ReplayController : MonoBehaviour
    {
        public TelemetryHub hub;
        [Tooltip("Replay windows: the fixed MR tabletop console and the VR panel beside the wrist iPad. Each shows only in its mode.")]
        public ReplayView[] views = new ReplayView[0];
        [Header("Legacy single window (used as one more view if set)")]
        public GameObject panel;
        public Slider timeline;
        public RectTransform markerRow;
        public Text timeText;
        public Text playLabel;
        public Color markerColor = new Color(0.25f, 0.55f, 1f, 1f);
        [Tooltip("Seconds before an anomaly a marker jumps to.")]
        public float markerLeadSeconds = 2f;
        [Tooltip("Clickable width of each blue marker (canvas px). The visible tick is thinner.")]
        public float markerHitWidth = 46f;
        public float[] speeds = { 1f, 2f, 5f, 10f };

        public bool Replaying { get; private set; }
        public event System.Action<bool> ReplayChanged;

        // t1 = newest logged frame (live keeps logging); viewT1 = end of the slider span, frozen while paused so the thumb never creeps.
        float t0, t1, viewT1, markerT1 = -1f, cursor, lastScrub = -10f;
        bool playing, settingSlider, wasScrubbing;
        int speedIndex, lastPowerIdx = -1, errorCount = -1, lastSide = -1;
        TelemetrySample shown;                       // last (interpolated) sample sent to the scene
        readonly List<ReplayView> all = new List<ReplayView>();

        void Awake()
        {
            all.Clear();
            if (views != null) foreach (var v in views) if (v != null && v.panel) all.Add(v);
            if (panel && !all.Exists(v => v.panel == panel))
                all.Add(new ReplayView { panel = panel, timeline = timeline, markerRow = markerRow, timeText = timeText, playLabel = playLabel });
            foreach (var v in all)
            {
                v.markers ??= new List<GameObject>();
                if (v.timeline) { v.timeline.minValue = 0f; v.timeline.maxValue = 1f; v.timeline.onValueChanged.AddListener(OnScrub); }
                v.panel.SetActive(false);
            }
        }

        void OnEnable()
        {
            LocalizationManager.LanguageChanged += Label;
            Eosat.Meta.EnvironmentSwitcher.ModeChanged += OnModeChanged;
            if (hub) hub.SessionReset += GoLive;      // new source / address: the old log is gone, so leave Replay
            Label();
        }

        void OnDisable()
        {
            LocalizationManager.LanguageChanged -= Label;
            Eosat.Meta.EnvironmentSwitcher.ModeChanged -= OnModeChanged;
            if (hub) hub.SessionReset -= GoLive;
        }

        void OnModeChanged(Eosat.Meta.EnvironmentSwitcher.Mode _) => ShowPanels();

        static bool IsMR => !Eosat.Meta.EnvironmentSwitcher.Instance || Eosat.Meta.EnvironmentSwitcher.Instance.IsMR;

        /// <summary>Only the window that belongs to the current mode is visible (VR window never lingers in MR, and back).</summary>
        void ShowPanels()
        {
            bool mr = IsMR;
            foreach (var v in all)
            {
                bool modeOk = (!v.mrOnly || mr) && (!v.vrOnly || !mr);
                if (v.panel.activeSelf != (Replaying && modeOk)) v.panel.SetActive(Replaying && modeOk);
            }
        }

        public void ToggleReplay() => SetReplay(!Replaying);

        public void SetReplay(bool on)
        {
            if (!hub || on == Replaying) return;
            var log = hub.SessionLog;
            if (on && log.Count == 0) { Debug.Log("[Replay] Nothing logged yet."); ReplayChanged?.Invoke(false); return; }
            Replaying = on;
            hub.SetReplayMode(on);
            playing = false;
            ShowPanels();
            if (on)
            {
                t0 = log[0].t; t1 = viewT1 = log[log.Count - 1].t;
                errorCount = -1; markerT1 = -1f;
                SeekTo(Mathf.Max(t0, t1 - 60f), true);    // start one minute back
            }
            Label();
            ReplayChanged?.Invoke(on);
        }

        public void TogglePlay()
        {
            // PLAY at (or near) the live edge would stop at once: start from the beginning of the log instead.
            if (Replaying && ShouldRewind(playing, cursor, t1)) Seek(t0);
            playing = !playing; Label();
        }

        public static bool ShouldRewind(bool playing, float cursor, float end) => !playing && cursor >= end - 0.25f;
        public static string SpeedText(float speed) => $"SPEED  x{speed:0}";
        public void NextSpeed() { speedIndex = (speedIndex + 1) % speeds.Length; Label(); }
        public void GoLive() => SetReplay(false);

        void Update()
        {
            if (!Replaying) return;
            var log = hub.SessionLog;
            if (log.Count == 0) return;
            t0 = log[0].t; t1 = log[log.Count - 1].t;   // live frames keep being logged meanwhile
            bool scrubbing = Scrubbing;
            if (!scrubbing) RebuildMarkersIfNeeded(log);
            if (wasScrubbing && !scrubbing) Emit(true);   // released: one full resync (map prediction, ground track)
            wasScrubbing = scrubbing;

            if (playing && !scrubbing)                    // the laser owns the thumb while dragging; play resumes from there
            {
                cursor += Time.deltaTime * speeds[speedIndex];
                if (cursor >= t1) { cursor = t1; playing = false; Label(); }
                viewT1 = ViewEnd(viewT1, t1, cursor, playing);
                Emit(false);
            }
            float val = SliderValue(cursor, t0, viewT1);
            var s = shown;
            string sim = s != null && s.hasTime ? EciMath.FormatUtc(s.unixTime) : "--";
            string label = LocalizationManager.Tr($"REPLAY  {sim}   -{t1 - cursor:0} s from live   x{speeds[speedIndex]:0}");
            settingSlider = true;
            foreach (var v in all)
            {
                if (v.timeline && !scrubbing) v.timeline.value = val;
                if (v.timeText && v.timeText.text != label) v.timeText.text = label;
            }
            settingSlider = false;
        }

        bool Scrubbing => Time.unscaledTime - lastScrub < 0.25f;

        void OnScrub(float v)
        {
            if (settingSlider || !Replaying) return;
            lastScrub = Time.unscaledTime;
            Seek(Mathf.Lerp(t0, viewT1, v));
        }

        /// <summary>Jump the replay to log time t. Small moves (dragging the slider) glide; big jumps snap and clear the trail.</summary>
        public void Seek(float t) => SeekTo(t, Mathf.Abs(t - cursor) > 2f);

        void SeekTo(float t, bool jump)
        {
            cursor = Mathf.Clamp(t, t0, t1);
            lastPowerIdx = -1;
            Emit(jump);
        }

        /// <summary>Slider position for the cursor over the frozen span t0..end (0..1).</summary>
        public static float SliderValue(float cursor, float t0, float end) => end > t0 ? Mathf.Clamp01((cursor - t0) / (end - t0)) : 1f;

        /// <summary>The slider span only grows while PLAYING past its end; paused, it stays put however much live data arrives.</summary>
        public static float ViewEnd(float viewEnd, float liveEnd, float cursor, bool playing) => playing && cursor > viewEnd ? liveEnd : viewEnd;

        // Send the scene the moment under the cursor: interpolated between the logged frames around it (smooth scrubbing,
        // no 1 Hz steps), plus the newest power reading at or before it.
        void Emit(bool jump)
        {
            var log = hub.SessionLog;
            int i = LastAtOrBefore(log, cursor);
            int aIdx = -1, pIdx = -1, bIdx = -1;
            for (int j = i; j >= 0 && (aIdx < 0 || pIdx < 0); j--)
            {
                if (aIdx < 0 && log[j].kind == LogKind.Sample) aIdx = j;
                if (pIdx < 0 && log[j].kind == LogKind.Power) pIdx = j;
                if (i - j > 5000) break;                 // bounded search
            }
            for (int j = i + 1; j < log.Count && j - i < 5000; j++) if (log[j].kind == LogKind.Sample) { bIdx = j; break; }
            if (aIdx >= 0)
            {
                var a = log[aIdx];
                bool between = bIdx >= 0 && log[bIdx].t > a.t;
                float f = between ? (cursor - a.t) / (log[bIdx].t - a.t) : 0f;
                shown = between ? TelemetrySample.Lerp(a.sample, log[bIdx].sample, f) : a.sample;
                // Crossing an epoch jump / loop wrap between two frames: snap trails and maps instead of smearing.
                bool gap = between && TelemetrySample.Discontinuous(a.sample, log[bIdx].sample);
                int side = gap && f >= 0.5f ? bIdx : aIdx;
                if (gap && side != lastSide && (lastSide == aIdx || lastSide == bIdx)) jump = true;
                lastSide = side;
                hub.EmitReplay(shown, jump);
            }
            if (pIdx >= 0 && pIdx != lastPowerIdx) { lastPowerIdx = pIdx; hub.EmitReplayPower(log[pIdx].power); }
        }

        /// <summary>Index of the last entry with t <= time (log is in time order); -1 if none.</summary>
        public static int LastAtOrBefore(IReadOnlyList<LogEntry> log, float time)
        {
            int lo = 0, hi = log.Count - 1, ans = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (log[mid].t <= time) { ans = mid; lo = mid + 1; } else hi = mid - 1;
            }
            return ans;
        }

        void RebuildMarkersIfNeeded(IReadOnlyList<LogEntry> log)
        {
            int count = 0;
            for (int i = 0; i < log.Count; i++) if (log[i].IsError) count++;
            if (count == errorCount && Mathf.Approximately(markerT1, viewT1)) return;   // only when anomalies or the span change
            errorCount = count; markerT1 = viewT1;
            float span = Mathf.Max(0.001f, viewT1 - t0);
            foreach (var view in all)
            {
                foreach (var m in view.markers) if (m) Destroy(m);
                view.markers.Clear();
                if (!view.markerRow) continue;
                for (int i = 0; i < log.Count; i++)
                {
                    var e = log[i];
                    if (!e.IsError) continue;
                    float x = (e.t - t0) / span;
                    if (x > 1f) continue;                      // newer than the frozen span: appears when the span grows
                    // Generous invisible hit area (markerHitWidth px) around a thin blue tick that brightens / grows on hover.
                    var go = new GameObject("Marker " + e.kind, typeof(RectTransform), typeof(Image), typeof(Button));
                    var rt = (RectTransform)go.transform;
                    rt.SetParent(view.markerRow, false);
                    rt.anchorMin = new Vector2(x, 0f); rt.anchorMax = new Vector2(x, 1f);
                    rt.sizeDelta = new Vector2(markerHitWidth, 0f);
                    go.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0f);          // transparent, still raycast
                    var tick = new GameObject("Tick", typeof(RectTransform), typeof(Image));
                    var trt = (RectTransform)tick.transform;
                    trt.SetParent(rt, false);
                    trt.anchorMin = new Vector2(0.5f, 0.1f); trt.anchorMax = new Vector2(0.5f, 0.9f);
                    trt.sizeDelta = new Vector2(12f, 0f);
                    var tickImg = tick.GetComponent<Image>(); tickImg.color = Color.white; tickImg.raycastTarget = false;
                    var btn = go.GetComponent<Button>();
                    btn.targetGraphic = tickImg;
                    var cb = btn.colors;
                    cb.normalColor = markerColor; cb.highlightedColor = new Color(0.6f, 0.9f, 1f); cb.selectedColor = cb.highlightedColor;
                    cb.pressedColor = Color.white; cb.colorMultiplier = 1f; cb.fadeDuration = 0.05f;
                    btn.colors = cb;
                    go.AddComponent<MarkerHover>().tick = trt;
                    float when = e.t;
                    btn.onClick.AddListener(() => { playing = false; Label(); Seek(when - markerLeadSeconds); });
                    view.markers.Add(go);
                }
            }
        }

        void Label()
        {
            string t = LocalizationManager.Tr(playing ? "PAUSE" : "PLAY");
            string sp = LocalizationManager.Tr(SpeedText(speeds[speedIndex]));
            foreach (var v in all) { if (v.playLabel) v.playLabel.text = t; if (v.speedLabel) v.speedLabel.text = sp; }
            if (all.Count == 0 && playLabel) playLabel.text = t;
        }
    }

    /// <summary>Blue replay marker: the tick widens while the ray hovers it.</summary>
    public class MarkerHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public RectTransform tick;
        public void OnPointerEnter(PointerEventData e) { if (tick) tick.sizeDelta = new Vector2(22f, 0f); }
        public void OnPointerExit(PointerEventData e) { if (tick) tick.sizeDelta = new Vector2(12f, 0f); }
    }
}
