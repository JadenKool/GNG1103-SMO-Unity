// WindowHoverBorder.cs - translucent white frame around a grabbable window (or the globe Move Ring):
//   rest (restAlpha) -> laser on the window content (contentHoverAlpha) -> laser on the grab edge (edgeHoverAlpha)
//   -> grabbing / dragging (grabAlpha). Smooth fade, never raycast (the frame renderers have no colliders).
// edgeInteractables = the ray / near-grab interactables of the drag edges; contentInteractables = the canvas ray / poke.

using Oculus.Interaction;
using UnityEngine;

namespace Eosat.Meta
{
    public class WindowHoverBorder : MonoBehaviour
    {
        public Renderer[] frame = new Renderer[0];
        [Tooltip("Grab interactables on the drag edges / ring (IInteractableView).")]
        public MonoBehaviour[] edgeInteractables = new MonoBehaviour[0];
        [Tooltip("Canvas ray / poke interactables: laser anywhere on the window.")]
        public MonoBehaviour[] contentInteractables = new MonoBehaviour[0];
        public Color color = Color.white;
        [Range(0f, 1f)] public float restAlpha = 0f, contentHoverAlpha = 0.35f, edgeHoverAlpha = 0.65f, grabAlpha = 0.85f;
        public float fadeSpeed = 12f;

        float alpha = -1f;
        MaterialPropertyBlock mpb;

        /// <summary>Strongest state wins: grabbing > edge hover > content hover > rest.</summary>
        public float TargetAlpha(bool grabbing, bool edgeHover, bool contentHover) =>
            grabbing ? grabAlpha : edgeHover ? edgeHoverAlpha : contentHover ? contentHoverAlpha : restAlpha;

        static InteractableState Strongest(MonoBehaviour[] list)
        {
            var s = InteractableState.Normal;
            foreach (var m in list)
            {
                if (!(m is IInteractableView v) || !m.isActiveAndEnabled) continue;
                if (v.State == InteractableState.Select) return InteractableState.Select;
                if (v.State == InteractableState.Hover) s = InteractableState.Hover;
            }
            return s;
        }

        void OnEnable() { alpha = -1f; Update(); }

        void Update()
        {
            var edge = Strongest(edgeInteractables);
            float target = TargetAlpha(edge == InteractableState.Select, edge == InteractableState.Hover, Strongest(contentInteractables) != InteractableState.Normal);
            float a = alpha < 0f ? target : Mathf.Lerp(alpha, target, 1f - Mathf.Exp(-fadeSpeed * Time.unscaledDeltaTime));
            if (alpha >= 0f && Mathf.Abs(a - alpha) < 1e-4f) return;
            alpha = a;
            mpb ??= new MaterialPropertyBlock();
            var c = color; c.a = alpha;
            mpb.SetColor("_BaseColor", c); mpb.SetColor("_Color", c);
            foreach (var r in frame)
            {
                if (!r) continue;
                r.SetPropertyBlock(mpb);
                r.enabled = alpha > 0.004f;
            }
        }
    }
}
