using System;
using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Tracks which CompositeGeometry layer cards are open per PhysicsAreaComposite, in the order they were opened (last is the most recent).
    // Editor-only, in-memory inspector navigation state, with no runtime meaning.
    // The presence of a record is meaningful on its own: no record means the composite has never been touched this session (a fresh scene load),
    // while a record holding an empty list means the user deliberately closed everything; the geometry tool's entry seeding treats the two differently.
    // Keyed by EntityId rather than holding a UnityEngine.Object reference, so a destroyed component leaves nothing to clean up.
    // Written by CompositeGeometryDrawer's CompositeView on any open/close, and by the geometry tool when a scene selection restates the open set.
    // Read by CompositeView to restore its open cards, by the inspector-side layer hint (CompositeLayerHintPreview), and by the tool's entry seeding.
    // Only meaningful when the composite's geometry is local or shown through the component's inspector: an asset opened in its own inspector records nothing here.
    internal static partial class PhysicsCompositeActiveLayer
    {
        [AutoStaticsCleanup] private static readonly Dictionary<EntityId, List<int>> s_OpenByEntityId = new();

        // Raised whenever a composite's open set is recorded, so another view of the same composite (a second inspector, or one following the scene selection) can restore itself.
        // NoAutoStaticsCleanup: subscribers attach and detach with their inspector, so auto-nulling on a play-mode transition would drop a live subscription that only re-attaches on reselect; the OnCodeUnloading hook below owns the cleanup.
        [NoAutoStaticsCleanup]
        internal static event Action<PhysicsAreaComposite> OpenChanged;

        [OnCodeUnloading]
        private static void OnCodeUnloading() => OpenChanged = null;

        // Replace the recorded open set. Any write marks the composite as visited, so writing an empty set records a deliberate everything-closed.
        // An identical rewrite of an existing record is dropped without raising the event, which is what lets a follower's own write settle without looping.
        internal static void SetOpen(PhysicsAreaComposite composite, IReadOnlyList<int> openIndices)
        {
            if (composite == null || openIndices == null)
                return;

            var key = composite.GetEntityId();
            if (s_OpenByEntityId.TryGetValue(key, out var recorded) && SameOrder(recorded, openIndices))
                return;

            if (recorded == null)
            {
                recorded = new List<int>();
                s_OpenByEntityId[key] = recorded;
            }

            recorded.Clear();
            recorded.AddRange(openIndices);

            OpenChanged?.Invoke(composite);
        }

        // The recorded open set in opening order (last is the most recent).
        // Returns false when the composite has never been touched this session, which is distinct from a recorded empty set (true, empty list).
        internal static bool TryGetOpen(PhysicsAreaComposite composite, out IReadOnlyList<int> openIndices)
        {
            openIndices = null;
            if (composite == null || !s_OpenByEntityId.TryGetValue(composite.GetEntityId(), out var recorded))
                return false;

            openIndices = recorded;
            return true;
        }

        private static bool SameOrder(List<int> recorded, IReadOnlyList<int> openIndices)
        {
            if (recorded.Count != openIndices.Count)
                return false;

            for (var i = 0; i < recorded.Count; i++)
            {
                if (recorded[i] != openIndices[i])
                    return false;
            }

            return true;
        }
    }
}
