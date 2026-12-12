using System;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Enters an editing tool as soon as its component is selected, so the common case needs no trip to the Tools overlay.
    // Driven by the "Edit on Selection" preference on the Physics Core page (see PhysicsGeometryToolPreferences).
    // An area wins over a constraint on a GameObject carrying both, since editing geometry is the more common job.
    // The pose tool is deliberately excluded: nearly every pose carries an area, so entering it automatically would take over the selection of an ordinary object whose body the user had no intention of moving.
    // Whichever tool is not chosen stays one click away in the overlay.
    // Nothing happens when the selection has neither, so whatever tool the user is on is left alone.
    internal static partial class PhysicsAutoEdit
    {
        [InitializeOnLoadMethod]
        private static void Register()
        {
            Selection.selectionChanged += OnSelectionChanged;
            ObjectChangeEvents.changesPublished += OnChangesPublished;
        }

        // Activating a component tool inside the selection event races the ToolManager, which rebuilds its own view of the selection later in the frame and refuses (throws) until it catches up.
        // A rubber-band drag makes the race constant: every mouse move that changes the hovered set fires this event mid-drag.
        // So the activation is deferred to the next editor tick, and a burst of selection changes schedules just one attempt.
        private static void OnSelectionChanged()
        {
            if (!PhysicsGeometryToolPreferences.autoEdit)
                return;

            if (s_ActivationPending)
                return;

            s_ActivationPending = true;
            EditorApplication.delayCall += s_ActivateForSelection;
        }

        // A selected area can be ineligible only for now: a fresh contour group or composite is empty until its first contour or layer is authored in the inspector, and authoring fires no selection change.
        // So while such an area stays selected, any published change re-attempts the activation; the armed flag keeps the steady state (no candidates, or the tool already entered) free of per-change work.
        private static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            if (!s_RetryOnChange || s_ActivationPending || !PhysicsGeometryToolPreferences.autoEdit)
                return;

            s_ActivationPending = true;
            EditorApplication.delayCall += s_ActivateForSelection;
        }

        // Enter the appropriate editing tool for the selection as it stands now, not as it was when the change fired.
        // While a scene-view drag (a rubber band) still holds the mouse, the ToolManager has not caught up yet, so the attempt waits another tick rather than fighting it.
        private static void ActivateForSelection()
        {
            s_ActivationPending = false;

            if (!PhysicsGeometryToolPreferences.autoEdit)
                return;

            if (GUIUtility.hotControl != 0)
            {
                s_ActivationPending = true;
                EditorApplication.delayCall += s_ActivateForSelection;
                return;
            }

            // A selection spanning several simulation worlds never enters an editing tool: the proxy world serves one world at a time.
            if (PhysicsProxyWorld.SpansWorlds(Selection.gameObjects))
                return;

            // Each tool is edit-mode only unless its own kind of play-mode editing is allowed, so they are considered separately.
            if (PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Area) && HasEditableArea())
            {
                s_RetryOnChange = false;
                SetActiveTool<PhysicsAreaGeometryTool>();
                return;
            }

            // A selected area that is not editable yet may become so through the inspector (its first contour or layer); arm the change-driven retry for it.
            s_RetryOnChange = HasSelectedArea();

            if (PhysicsPlayModeEditPrefs.AllowsEdit(PhysicsPlayModeEditPrefs.PlayModeEditTargets.Constraint) && HasEditableConstraint())
                SetActiveTool<PhysicsConstraintAnchorTool>();
        }

        // Whether the selection carries any area component at all, editable or not.
        private static bool HasSelectedArea()
        {
            foreach (var go in Selection.gameObjects)
            {
                if (go.GetComponent<PhysicsArea>() != null)
                    return true;
            }

            return false;
        }

        private static bool HasEditableArea()
        {
            foreach (var go in Selection.gameObjects)
            {
                foreach (var area in go.GetComponents<PhysicsArea>())
                {
                    if (PhysicsAreaGeometryTool.CanEditAreaGeometry(area))
                        return true;
                }
            }

            return false;
        }

        private static bool HasEditableConstraint()
        {
            foreach (var go in Selection.gameObjects)
            {
                foreach (var constraint in go.GetComponents<PhysicsConstraint>())
                {
                    if (PhysicsConstraintAnchorTool.CanEditConstraintAnchors(constraint))
                        return true;
                }
            }

            return false;
        }

        // Skips the call when the tool is already active, so re-selecting within the same kind of object does not churn the tool.
        // The ToolManager can still refuse an activation this class has already validated (it judges the selection on its own schedule, and there is no public way to ask it first), so the refusal is expected and dropped; the next selection change schedules a fresh attempt.
        private static void SetActiveTool<T>() where T : EditorTool
        {
            if (ToolManager.activeToolType == typeof(T))
                return;

            try
            {
                ToolManager.SetActiveTool<T>();
            }
            catch (InvalidOperationException)
            {
            }
        }

        #region Internal

        // Whether a deferred activation is already scheduled, so a burst of selection changes (a rubber-band drag) queues a single attempt.
        [AutoStaticsCleanup]
        private static bool s_ActivationPending;

        // Whether a selected-but-not-yet-editable area is waiting for the inspector edit that makes it editable (see OnChangesPublished).
        [AutoStaticsCleanup]
        private static bool s_RetryOnChange;

        // NoAutoStaticsCleanup: an immutable cached delegate for the deferred activation (no per-schedule allocation), so it never needs resetting.
        [NoAutoStaticsCleanup]
        private static readonly EditorApplication.CallbackFunction s_ActivateForSelection = ActivateForSelection;

        #endregion
    }
}
