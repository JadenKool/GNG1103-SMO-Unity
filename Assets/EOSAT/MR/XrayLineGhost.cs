// XrayLineGhost.cs - copies a LineRenderer's points every frame onto this object's LineRenderer, which uses the
// EOSAT_OccludedOverlay material: the copy only shows where the original is hidden behind something opaque (the MR Earth).
// Put it on a child of the source line with an identity local pose (same local space).

using UnityEngine;

namespace Eosat.MR
{
    [RequireComponent(typeof(LineRenderer))]
    public class XrayLineGhost : MonoBehaviour
    {
        public LineRenderer source;
        LineRenderer line;
        Vector3[] points = new Vector3[0];

        void Awake()
        {
            line = GetComponent<LineRenderer>();
            if (source) { line.useWorldSpace = source.useWorldSpace; line.loop = source.loop; line.widthCurve = source.widthCurve; }
        }

        void LateUpdate()
        {
            if (!line) return;
            bool on = source && source.enabled && source.gameObject.activeInHierarchy && source.positionCount > 1;
            if (line.enabled != on) line.enabled = on;
            if (!on) { if (line.positionCount > 0) line.positionCount = 0; return; }   // no stale Orbit Path ghost in TCP mode
            int n = source.positionCount;
            if (points.Length != n) points = new Vector3[n];
            source.GetPositions(points);
            line.positionCount = n;
            line.SetPositions(points);
            line.widthMultiplier = source.widthMultiplier;
        }
    }
}
