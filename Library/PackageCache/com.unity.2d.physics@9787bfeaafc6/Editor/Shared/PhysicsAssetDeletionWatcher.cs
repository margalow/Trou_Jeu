using System.Collections.Generic;

using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Deleting a physics asset from the Project window does not reliably notify a component still referencing it in time to rebuild.
    // The reference resolves to missing, but the asset's own OnDestroy is not guaranteed to run first, and while it runs the asset still reads as present.
    // This watcher intercepts the deletion directly instead of depending on OnDestroy.
    // Every enabled pose, area and constraint referencing the asset about to be deleted is captured here, while the reference equality check is still valid.
    // Each captured component is then rebuilt, the same disable/enable recovery a stale shape already needs, once the delete has gone through.
    // An area reports the reference through ReferencesAsset, so its definition, contact, material and geometry slots count, including a composite's per-layer assets.
    // A missing reference is never used as a fallback to local data, so the rebuilt component correctly ends up with no body, shape or joint, or for a composite, with that layer dropped from the output.
    internal class PhysicsAssetDeletionWatcher : AssetModificationProcessor
    {
        private static AssetDeleteResult OnWillDeleteAsset(string assetPath, RemoveAssetOptions options)
        {
            var asset = AssetDatabase.LoadAssetAtPath<PhysicsAssetBase>(assetPath);
            if (asset == null)
                return AssetDeleteResult.DidNotDelete;

            List<Behaviour> affected = null;

            foreach (var pose in Object.FindObjectsByType<PhysicsPose>(FindObjectsInactive.Include))
            {
                if (pose.definitionAsset == asset)
                    (affected ??= new List<Behaviour>()).Add(pose);
            }

            foreach (var area in Object.FindObjectsByType<PhysicsArea>(FindObjectsInactive.Include))
            {
                if (area.ReferencesAsset(asset))
                    (affected ??= new List<Behaviour>()).Add(area);
            }

            foreach (var constraint in Object.FindObjectsByType<PhysicsConstraint>(FindObjectsInactive.Include))
            {
                if (constraint.definitionAssetBase == asset)
                    (affected ??= new List<Behaviour>()).Add(constraint);
            }

            if (affected == null)
                return AssetDeleteResult.DidNotDelete;

            EditorApplication.delayCall += () =>
            {
                foreach (var component in affected)
                {
                    if (component == null || !component.enabled)
                        continue;

                    component.enabled = false;
                    component.enabled = true;
                }
            };

            return AssetDeleteResult.DidNotDelete;
        }
    }
}
