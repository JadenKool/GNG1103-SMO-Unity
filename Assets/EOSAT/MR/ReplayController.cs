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

        float t0, t1, cursor;
        bool playing, settingSlider;
        int speedIndex, lastSampleIdx = -1, lastPowerIdx = -1, errorCount = -1;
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
            Label();
        }

        void OnDisable()
        {
            LocalizationManager.LanguageChanged -= Label;
            Eosat.Meta.EnvironmentSwitcher.ModeChanged -= OnModeChanged;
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
                t0 = log[0].t; t1 = log[log.Count - 1].t;
                errorCount = -1;
                Seek(Mathf.Max(t0, t1 - 60f));        // start one minute back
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
            RebuildMarkersIfNeeded(log);

            if (playing)
            {
                cursor += Time.deltaTime * speeds[speedIndex];
                if (cursor >= t1) { cursor = t1; playing = false; Label(); }
                Emit(false);
            }
            float val = t1 > t0 ? (cursor - t0) / (t1 - t0) : 1f;
            var s = lastSampleIdx >= 0 && lastSampleIdx < log.Count ? log[lastSampleIdx].sample : null;
            string sim = s != null && s.hasTime ? EciMath.FormatUtc(s.unixTime) : "--";
            string label = LocalizationManager.Tr($"REPLAY  {sim}   -{t1 - cursor:0} s from live   x{speeds[speedIndex]:0}");
            settingSlider = true;
            foreach (var v in all)
            {
                if (v.timeline) v.timeline.value = val;
                if (v.timeText && v.timeText.text != label) v.timeText.text = label;
            }
            settingSlider = false;
        }

        void OnScrub(float v) { if (!settingSlider && Replaying) Seek(Mathf.Lerp(t0, t1, v)); }

        public void Seek(float t)
        {
            cursor = Mathf.Clamp(t, t0, t1);
            lastSampleIdx = lastPowerIdx = -1;
            Emit(true);
        }

        // Show the newest logged frame (and power reading) at or before the cursor.
        void Emit(bool jump)
        {
            var log = hub.SessionLog;
            int i = LastAtOrBefore(log, cursor);
            int sIdx = -1, pIdx = -1;
            for (int j = i; j >= 0 && (sIdx < 0 || pIdx < 0); j--)
            {
                if (sIdx < 0 && log[j].kind == LogKind.Sample) sIdx = j;
                if (pIdx < 0 && log[j].kind == LogKind.Power) pIdx = j;
                if (i - j > 5000) break;                 // bounded search
            }
            if (sIdx >= 0 && sIdx != lastSampleIdx) { lastSampleIdx = sIdx; hub.EmitReplay(log[sIdx].sample, jump); }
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
            if (count == errorCount && Time.frameCount % 120 != 0) return;   // positions also slide as the log grows
            errorCount = count;
            float span = Mathf.Max(0.001f, t1 - t0);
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
