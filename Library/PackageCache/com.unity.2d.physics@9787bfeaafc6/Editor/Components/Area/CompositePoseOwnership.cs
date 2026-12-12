using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Finds which composite owns a given pose, under the single-owner rule.
    // A pose is referenced by exactly one PhysicsAreaComposite through exactly one Pose layer.
    // The truth lives in the layer lists, not on the pose, so the owner is found by scanning rather than reading a stored back-reference.
    // The editor guards keep a second owner from being created; anything that slips in via cloning or a hand-edited file is resolved here by taking the first match in scan order.
    internal static class CompositePoseOwnership
    {
        // Find the single composite and Pose-layer index that owns the pose.
        // Returns the first match in scan order, which is the deterministic owner when a stray duplicate exists.
        // Returns false with a null composite and an index of -1 when no Pose layer references the pose.
        internal static bool TryFindOwner(PhysicsPose pose, out PhysicsAreaComposite composite, out int layerIndex)
        {
            composite = null;
            layerIndex = -1;

            if (pose == null)
                return false;

            // An asset-backed composite cannot reference a scene pose, so its layers never match a scene pose here.
            var composites = Object.FindObjectsByType<PhysicsAreaComposite>(FindObjectsInactive.Include);
            foreach (var candidate in composites)
            {
                var geo = candidate.activeGeometry;
                if (geo == null)
                    continue;

                for (var i = 0; i < geo.layerCount; i++)
                {
                    var layer = geo[i];
                    if (layer.layerKind == PhysicsAreaComposite.LayerKind.Pose && layer.pose == pose)
                    {
                        composite = candidate;
                        layerIndex = i;
                        return true;
                    }
                }
            }

            return false;
        }

        // Whether the pose is already owned by a Pose layer other than the one at (exceptComposite, exceptIndex).
        // Used by the assign guard (nothing at the target layer yet, so any owner is "another") and by the header's duplicate check.
        internal static bool IsOwnedByOther(PhysicsPose pose, PhysicsAreaComposite exceptComposite, int exceptIndex)
        {
            if (pose == null)
                return false;

            var composites = Object.FindObjectsByType<PhysicsAreaComposite>(FindObjectsInactive.Include);
            foreach (var candidate in composites)
            {
                var geo = candidate.activeGeometry;
                if (geo == null)
                    continue;

                for (var i = 0; i < geo.layerCount; i++)
                {
                    if (candidate == exceptComposite && i == exceptIndex)
                        continue;

                    var layer = geo[i];
                    if (layer.layerKind == PhysicsAreaComposite.LayerKind.Pose && layer.pose == pose)
                        return true;
                }
            }

            return false;
        }
    }
}
