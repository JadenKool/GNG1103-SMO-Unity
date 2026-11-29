using UnityEngine;

namespace Eosat
{
    /// <summary>Keeps axis labels facing the camera.</summary>
    [DefaultExecutionOrder(300)]   // after OrbitalViewerLocomotion (200) and ComfortPlacement (250): no 1-frame jitter
    public class Billboard : MonoBehaviour
    {
        void LateUpdate()
        {
            var cam = Camera.main;
            if (cam) transform.rotation = cam.transform.rotation;
        }
    }
}
