using System;
using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Tracks which contour cards are open per contour list, in the order they were opened (last is the most recent).
    // Editor-only, in-memory inspector navigation state, with no runtime meaning.
    // A list shown for a PhysicsAreaContour keys on the owning component, so the local and asset views of one area share a single record,
    // and the geometry tool can read and write it by component; the presence of a record distinguishes never-touched from deliberately emptied,
    // exactly as PhysicsCompositeActiveLayer does for composite layers.
    // Every other contour list (a contour group embedded in a composite layer, or an asset opened in its own inspector) keys on
    // (EntityId, property path), since one object can hold more than one such property; those records carry no tool meaning.
    internal static partial class PhysicsContourGroupActiveIndex
    {
        [AutoStaticsCleanup] private static readonly Dictionary<(EntityId, string), List<int>> s_OpenByKey = new();

        // The property-path marker for records keyed on an owning PhysicsAreaContour, so a component record can never collide with a real property path.
        private const string OwnerPath = "<owner>";

        // Raised whenever an owner-keyed open set is recorded, so another view of the same contour area (a second inspector, or one following the scene selection) can restore itself.
        // NoAutoStaticsCleanup: subscribers attach and detach with their inspector; the OnCodeUnloading hook below owns the cleanup.
        [NoAutoStaticsCleanup]
        internal static event Action<PhysicsAreaContour> OpenChanged;

        [OnCodeUnloading]
        private static void OnCodeUnloading() => OpenChanged = null;

        // Replace the recorded open set for a contour area's own list. Any write marks the area as visited, so an empty set records a deliberate everything-closed.
        // An identical rewrite of an existing record is dropped without raising the event, which is what lets a follower's own write settle without looping.
        internal static void SetOpen(PhysicsAreaContour owner, IReadOnlyList<int> openIndices)
        {
            if (owner == null || openIndices == null)
                return;

            if (!Write((owner.GetEntityId(), OwnerPath), openIndices))
                return;

            OpenChanged?.Invoke(owner);
        }

        // The recorded open set for a contour area's own list, in opening order.
        // Returns false when the area has never been touched this session, which is distinct from a recorded empty set (true, empty list).
        internal static bool TryGetOpen(PhysicsAreaContour owner, out IReadOnlyList<int> openIndices)
        {
            openIndices = null;
            if (owner == null || !s_OpenByKey.TryGetValue((owner.GetEntityId(), OwnerPath), out var recorded))
                return false;

            openIndices = recorded;
            return true;
        }

        // Replace the recorded open set for a list with no owning contour area (a composite layer's embedded group, or an asset's own inspector).
        internal static void SetOpen(SerializedProperty property, IReadOnlyList<int> openIndices)
        {
            var target = property?.serializedObject?.targetObject;
            if (target == null || openIndices == null)
                return;

            Write((target.GetEntityId(), property.propertyPath), openIndices);
        }

        // The recorded open set for a property-keyed list, in opening order; false when nothing was ever recorded for it.
        internal static bool TryGetOpen(SerializedProperty property, out IReadOnlyList<int> openIndices)
        {
            openIndices = null;
            var target = property?.serializedObject?.targetObject;
            if (target == null || !s_OpenByKey.TryGetValue((target.GetEntityId(), property.propertyPath), out var recorded))
                return false;

            openIndices = recorded;
            return true;
        }

        // Store the set under the key; returns whether anything actually changed (a fresh record counts as a change).
        private static bool Write((EntityId, string) key, IReadOnlyList<int> openIndices)
        {
            if (s_OpenByKey.TryGetValue(key, out var recorded) && SameOrder(recorded, openIndices))
                return false;

            if (recorded == null)
            {
                recorded = new List<int>();
                s_OpenByKey[key] = recorded;
            }

            recorded.Clear();
            recorded.AddRange(openIndices);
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
