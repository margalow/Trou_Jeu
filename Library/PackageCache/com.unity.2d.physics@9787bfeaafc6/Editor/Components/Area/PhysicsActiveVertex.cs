using System;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Tracks the single vertex currently selected in an inspector vertex list (a contour's or a path's), so the scene tools can show which vertex an inspector tweak will change.
    // Editor-only, in-memory navigation state with no runtime meaning; at most one vertex is recorded at a time across every component.
    // Keyed by EntityId rather than holding a UnityEngine.Object reference, so a destroyed component leaves nothing to clean up.
    // Written by the contour and path vertex lists on row selection or field focus, and by the geometry tool when a scene vertex handle is grabbed.
    // Read by the geometry tool to draw the selected vertex larger, and by the lists to follow a scene-side grab.
    internal static partial class PhysicsActiveVertex
    {
        // Raised whenever the selection is recorded or cleared, so an inspector list can follow a scene-side grab.
        // NoAutoStaticsCleanup: subscribers attach and detach with their inspector, so auto-nulling on a play-mode transition would drop a live subscription that only re-attaches on reselect; the OnCodeUnloading hook below owns the cleanup.
        [NoAutoStaticsCleanup]
        internal static event Action<PhysicsArea> SelectedChanged;

        [OnCodeUnloading]
        private static void OnCodeUnloading() => SelectedChanged = null;

        // Record the selected vertex of one of the owner's contours; a path is contour zero.
        // An identical rewrite is dropped without raising the event, which is what lets a follower's own write settle without looping.
        internal static void SetSelected(PhysicsArea owner, int contourIndex, int vertexIndex)
        {
            if (owner == null || vertexIndex < 0)
                return;

            var key = owner.GetEntityId();
            if (s_HasSelected && s_OwnerId == key && s_ContourIndex == contourIndex && s_VertexIndex == vertexIndex)
                return;

            s_HasSelected = true;
            s_OwnerId = key;
            s_ContourIndex = contourIndex;
            s_VertexIndex = vertexIndex;

            SelectedChanged?.Invoke(owner);

            // An inspector-side write needs the scene views to redraw the enlarged vertex; a scene-side write repaints anyway.
            SceneView.RepaintAll();
        }

        // Clear the selection, but only when the record belongs to the given contour, so one list deselecting cannot drop a selection another list just made.
        internal static void ClearSelected(PhysicsArea owner, int contourIndex)
        {
            if (owner == null || !s_HasSelected || s_OwnerId != owner.GetEntityId() || s_ContourIndex != contourIndex)
                return;

            s_HasSelected = false;

            SelectedChanged?.Invoke(owner);

            SceneView.RepaintAll();
        }

        // The selected vertex of the given contour; false when the selection belongs elsewhere or nothing is selected.
        internal static bool TryGetSelected(PhysicsArea owner, int contourIndex, out int vertexIndex)
        {
            vertexIndex = -1;
            if (owner == null || !s_HasSelected || s_OwnerId != owner.GetEntityId() || s_ContourIndex != contourIndex)
                return false;

            vertexIndex = s_VertexIndex;
            return true;
        }

        #region Internal

        // The single record: whether anything is selected, and which vertex of which contour of which component.
        [AutoStaticsCleanup] private static bool s_HasSelected;
        [AutoStaticsCleanup] private static EntityId s_OwnerId;
        [AutoStaticsCleanup] private static int s_ContourIndex;
        [AutoStaticsCleanup] private static int s_VertexIndex;

        #endregion
    }
}
