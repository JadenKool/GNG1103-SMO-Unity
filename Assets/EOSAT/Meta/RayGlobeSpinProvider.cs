// RayGlobeSpinProvider.cs - ISDK movement provider for LASER grabs of the MR globe (Globe Pivot's RayInteractable).
// ISDK's default ray movement starts the grab point at the globe's centre, so RotateInPlaceTransformer saw no swing.
// Here the grab point rides the laser at the globe's distance: sweeping the laser left / right moves it sideways,
// which RotateInPlaceTransformer turns into spin. The globe itself never moves (the transformer pins it).

using Oculus.Interaction;
using UnityEngine;

namespace Eosat.Meta
{
    public class RayGlobeSpinProvider : MonoBehaviour, IMovementProvider
    {
        [Tooltip("Closest the grab point may sit along the laser (m).")]
        public float minDistance = 0.25f;

        public IMovement CreateMovement() => new Movement(this);

        public class Movement : IMovement
        {
            readonly RayGlobeSpinProvider cfg;
            Pose source = Pose.identity;
            float hitDistance;

            public Movement(RayGlobeSpinProvider cfg) { this.cfg = cfg; }
            public Pose Pose { get; private set; } = Pose.identity;
            public bool Stopped => true;

            public void StopAndSetPose(Pose pose) { Pose = source = pose; }

            public void MoveTo(Pose target)
            {
                hitDistance = Mathf.Max(cfg ? cfg.minDistance : 0.25f, Vector3.Distance(target.position, source.position));
                UpdateTarget(target);
            }

            public void UpdateTarget(Pose target) => Pose = new Pose(target.position + target.forward * hitDistance, target.rotation);
            public void Tick() { }
        }
    }
}
