#if UNITY_EDITOR
using System;

using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Unity.U2D.Physics
{
    // Editor bridge between the components and the editor tooling that works on their behalf, compiled only in the editor so players carry none of it.
    // Raised by a component right after it creates or recreates its physics objects: creation resets the selected-drawing state, so the hook re-enables it for a selected component.
    // Raised again whenever a component is selected or deselected, so tooling can do work the component cannot reach from the runtime assembly.
    // Queried by the component isSelected properties, so an incremental update can enable selected drawing on objects it creates outside a full rebuild.
    internal static partial class PhysicsSelectableBridge
    {
        // Raise the bridge for the component that just created its physics objects.
        internal static void Created(IPhysicsSelectable physicsSelectable) => created?.Invoke(physicsSelectable);

        // Raise the bridge for the component that was just selected or deselected.
        internal static void SelectionChanged(IPhysicsSelectable physicsSelectable, bool selected) => selectionChanged?.Invoke(physicsSelectable, selected);

        // Whether the Transform is currently in the editor selection; false until editor code loads.
        internal static bool IsSelected(Transform transform) => isSelected != null && isSelected(transform);

        #region Internal

        // All installed by editor tooling; null until editor code loads.
        // NoAutoStaticsCleanup: these belong to the loaded editor code, not to a play session, and the tooling that installs them clears them itself when code unloads.
        // Auto-cleaning them would drop the bridge on every play-mode transition, leaving the components with nobody listening for the rest of the editor's life.
        [NoAutoStaticsCleanup] internal static Action<IPhysicsSelectable> created;
        [NoAutoStaticsCleanup] internal static Action<IPhysicsSelectable, bool> selectionChanged;
        [NoAutoStaticsCleanup] internal static Func<Transform, bool> isSelected;

        #endregion
    }
}
#endif
