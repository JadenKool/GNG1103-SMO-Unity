// CommandQueueBanner.cs - banner listing deploy requests to the flight director (channel 3) and their answers (and Simulation Mode).
// Placed by ComfortPlacement: floats above the MR Earth, or lazily follows the top of the view in VR - never on the iPad.
// The satellite model does not change when a command is sent; the banner is the only feedback until telemetry
// shows the deployment, then the line turns green ("executed") for a few seconds and disappears.

using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace Eosat.MR
{
    [RequireComponent(typeof(CanvasGroup))]
    public class CommandQueueBanner : MonoBehaviour
    {
        public SatelliteDeployControl deploy;
        public Text text;
        public float fadeSeconds = 0.3f;

        CanvasGroup group;
        float nextText;
        readonly StringBuilder sb = new StringBuilder(256);

        void Awake() { group = GetComponent<CanvasGroup>(); group.alpha = 0f; group.blocksRaycasts = false; }

        void Update()
        {
            bool any = deploy && (deploy.Commands.Count > 0 || deploy.SimulationMode);
            group.alpha = Mathf.MoveTowards(group.alpha, any ? 1f : 0f, Time.unscaledDeltaTime / Mathf.Max(0.01f, fadeSeconds));
            if (!any || !text || Time.unscaledTime < nextText) return;
            nextText = Time.unscaledTime + 0.25f;
            sb.Clear();
            if (deploy.SimulationMode) sb.Append("<color=#C88CFF><b>SIMULATION MODE</b></color>  local preview - nothing is sent to the Flight Commander");
            foreach (var c in deploy.Commands)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(Line(c, Time.time));
            }
            text.text = LocalizationManager.Tr(sb.ToString());
        }

        /// <summary>
        /// One banner line with the flight director's real answer (ICD §7a): PENDING (R1) amber, SENT green,
        /// DECLINED: note red, REJECTED: reason amber, EXPIRED grey; executed once telemetry shows the deployment.
        /// </summary>
        public static string Line(PendingCommand c, float now)
        {
            string head = "<b>" + c.Label + "</b>  ";
            string id = string.IsNullOrEmpty(c.id) ? "" : " (" + c.id + ")";
            if (c.verified) return "<color=#39FF6A>" + head + "executed - telemetry confirms</color>";
            switch (c.state)
            {
                case RequestState.NotSent: return "<color=#FFB000>" + head + "</color><color=#FF6A6A>requests link down - not sent</color>";
                case RequestState.Sent: return "<color=#39FF6A>" + head + "SENT" + id + "</color>  <color=#9AA6B8>waiting for telemetry</color>";
                case RequestState.Declined: return "<color=#FF6A6A>" + head + "DECLINED" + id + (string.IsNullOrEmpty(c.note) ? "" : ": " + c.note) + "</color>";
                case RequestState.Rejected: return "<color=#FFB000>" + head + "REJECTED" + (string.IsNullOrEmpty(c.note) ? "" : ": " + c.note) + "</color>";
                case RequestState.Expired: return "<color=#9AA6B8>" + head + "EXPIRED" + id + "</color>";
                default:
                    return "<color=#FFB000>" + head + "PENDING" + id + "</color>  <color=#9AA6B8>flight director deciding ("
                           + Mathf.FloorToInt(now - c.queuedAt) + " s)</color>";
            }
        }
    }
}
