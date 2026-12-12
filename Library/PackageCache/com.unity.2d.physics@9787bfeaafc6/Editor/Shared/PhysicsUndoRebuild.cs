using System;
using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Undo restores a deleted component's serialized data but does not recreate the live physics handles (worlds, bodies, shapes) it owned.
    // Dependents are therefore left dead and need a rebuild.
    // This rebuilds every physics component after an undo/redo, in dependency order.
    // The order is read from each component's [DefaultExecutionOrder] (PhysicsExecutionOrder), the single source of truth.
    // Edit mode only (no Undo in player builds).
    // Registered via the attribute lifecycle system (the CoreCLR-safe path), not [InitializeOnLoad].
    internal static partial class PhysicsUndoRebuild
    {
        [OnCodeLoaded]
        private static void OnCodeLoaded() => Undo.undoRedoPerformed += OnUndoRedoPerformed;

        [OnCodeUnloading]
        private static void OnCodeUnloading() => Undo.undoRedoPerformed -= OnUndoRedoPerformed;

        private static void OnUndoRedoPerformed()
        {
            // Defer to the next editor tick (and coalesce multiple undo/redo events into one rebuild).
            if (s_RebuildScheduled)
                return;

            s_RebuildScheduled = true;
            EditorApplication.delayCall += RebuildAll;
        }

        private static void RebuildAll()
        {
            s_RebuildScheduled = false;

            var behaviours = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude);

            var rebuildables = new List<MonoBehaviour>();
            foreach (var behaviour in behaviours)
            {
                if (behaviour is IPhysicsRebuildable)
                    rebuildables.Add(behaviour);
            }

            if (rebuildables.Count == 0)
                return;

            // Dependency order is the execution order: worlds before bodies before shapes and joints.
            rebuildables.Sort((a, b) => GetExecutionOrder(a.GetType()).CompareTo(GetExecutionOrder(b.GetType())));

            // Isolate each rebuild: a throwing component (including a user's own implementer) must not abort the rest of the pass.
            foreach (var behaviour in rebuildables)
            {
                try
                {
                    ((IPhysicsRebuildable)behaviour).RebuildAfterUndo();
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception, behaviour);
                }
            }

            // The rebuilt handles only redraw on the next view repaint, which otherwise waits for a mouse move.
            // Request a repaint now so the change shows immediately in both the Scene and Game views.
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        // The component type's [DefaultExecutionOrder] value (cached); 0 when the attribute is absent.
        private static int GetExecutionOrder(Type type)
        {
            if (!s_ExecutionOrder.TryGetValue(type, out var order))
            {
                var attribute = (DefaultExecutionOrder)Attribute.GetCustomAttribute(type, typeof(DefaultExecutionOrder));
                order = attribute?.order ?? 0;
                s_ExecutionOrder[type] = order;
            }

            return order;
        }

        #region Internal

        // Per-type [DefaultExecutionOrder] value, cached (the type set is small and stable).
        [AutoStaticsCleanup] private static readonly Dictionary<Type, int> s_ExecutionOrder = new();

        // Coalesces multiple undo/redo events into a single deferred rebuild.
        [AutoStaticsCleanup] private static bool s_RebuildScheduled;

        #endregion
    }
}
