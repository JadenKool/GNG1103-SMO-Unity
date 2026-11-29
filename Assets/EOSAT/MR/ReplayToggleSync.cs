using UnityEngine;
using UnityEngine.UI;

namespace Eosat.MR
{
    /// <summary>Keeps a Replay toggle showing the real replay state (LIVE button, mode switch, empty log...).</summary>
    [RequireComponent(typeof(Toggle))]
    public class ReplayToggleSync : MonoBehaviour
    {
        public ReplayController replay;
        Toggle toggle;

        void Awake() { toggle = GetComponent<Toggle>(); }
        void OnEnable() { if (replay) { replay.ReplayChanged += Sync; Sync(replay.Replaying); } }
        void OnDisable() { if (replay) replay.ReplayChanged -= Sync; }
        void Sync(bool on) { if (toggle && toggle.isOn != on) toggle.SetIsOnWithoutNotify(on); }
    }
}
