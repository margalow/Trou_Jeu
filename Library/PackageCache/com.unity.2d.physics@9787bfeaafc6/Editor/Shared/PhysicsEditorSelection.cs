using System;
using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    internal static partial class PhysicsEditorSelection
    {
        // What selecting a GameObject enables selected drawing on.
        [Flags]
        internal enum HierarchySelection
        {
            // Selection drawing is off entirely; nothing is enabled regardless of the world draw options.
            Nothing = 0,

            // Components on the selected GameObject itself.
            Selected = 1 << 0,

            // Components on every child of the selected GameObject.
            Children = 1 << 1,

            Everything = Selected | Children
        }

        // Subscribe/unsubscribe the selection drawing symmetrically around code load/unload.
        // This replaces the old [InitializeOnLoad] static ctor with the CoreCLR-safe lifecycle hooks (domain reload goes away).
        // Pairing load with unload drops the stale subscription across reloads.
        [OnCodeLoaded]
        private static void OnCodeLoaded()
        {
            EditorApplication.update += UpdateTick;
            Selection.selectionChanged += OnSelectionChanged;
            ObjectChangeEvents.changesPublished += OnChangesPublished;

            Install();
        }

        // The physics objects are destroyed and rebuilt around both play-mode transitions, losing their selected-drawing state, so the current selection has to say so again.
        // Deferred to the next editor tick rather than run here: this fires mid-transition, before the objects are rebuilt, so a pass now would write to objects about to be replaced.
        [OnEnteringPlayMode, OnExitingPlayMode]
        private static void OnPlayModeChanged() => s_SelectionPassPending = true;

        // Install the bridge and read the cached preference.
        // Only ever run at code load: the state it writes is deliberately exempt from the play-mode statics cleanup, which would otherwise drop it every transition.
        private static void Install()
        {
            PhysicsSelectableBridge.created = OnSelectableCreated;
            PhysicsSelectableBridge.isSelected = s_SelectedTransforms.Contains;

            s_HierarchySelection = (HierarchySelection)EditorPrefs.GetInt(HierarchySelectionKey, (int)HierarchySelection.Everything);

            OnSelectionChanged();
        }

        // What selecting a GameObject enables selected drawing on; persisted per user and cached so selection passes never read prefs.
        // Setting it re-runs the selection pass, so a change shows immediately across every world.
        internal static HierarchySelection hierarchySelection
        {
            get => s_HierarchySelection;
            set
            {
                if (value == s_HierarchySelection)
                    return;

                s_HierarchySelection = value;
                EditorPrefs.SetInt(HierarchySelectionKey, (int)value);

                OnSelectionChanged();
            }
        }

        [OnCodeUnloading]
        private static void OnCodeUnloading()
        {
            EditorApplication.update -= UpdateTick;
            Selection.selectionChanged -= OnSelectionChanged;
            ObjectChangeEvents.changesPublished -= OnChangesPublished;
            PhysicsSelectableBridge.created = null;
            PhysicsSelectableBridge.isSelected = null;

            s_SelectedTransforms.Clear();
        }

        // Run the selection pass again, for tooling that installs itself after code load and needs the current selection reported to it.
        // Two code-load hooks have no guaranteed order between them, so tooling that misses the pass this class runs at load asks for another rather than relying on winning that race.
        internal static void Refresh() => OnSelectionChanged();

        // The previous selection is deselected before the set is rebuilt, so every component undoes its own work and nothing else is touched.
        // A component present in both the old and the new selection is deselected and selected again, which costs nothing and keeps this pass a simple two steps.
        private static void OnSelectionChanged()
        {
            NotifySelection(selected: false);

            // Rebuild the selected set per the hierarchy-selection preference.
            // Children expand into the same set so the created bridge and the isSelected query stay one hash lookup during rebuild storms.
            s_SelectedTransforms.Clear();

            var selection = s_HierarchySelection;
            if (selection != HierarchySelection.Nothing && Selection.count != 0)
            {
                foreach (var selectedTransform in Selection.transforms)
                {
                    if (selectedTransform == null)
                        continue;

                    if ((selection & HierarchySelection.Selected) != 0)
                        s_SelectedTransforms.Add(selectedTransform);

                    if ((selection & HierarchySelection.Children) != 0)
                    {
                        selectedTransform.GetComponentsInChildren(s_ChildTransforms);
                        foreach (var child in s_ChildTransforms)
                        {
                            if (child != selectedTransform)
                                s_SelectedTransforms.Add(child);
                        }
                    }
                }

                NotifySelection(selected: true);
            }

            // One paint clears the old selection's drawing and shows the new one; the second covers a rebuild the change itself triggers.
            s_RepaintTicks = 2;
        }

        // Tell every physics component on the current set of Transforms that it is now selected or deselected.
        // A Transform destroyed since the set was built is skipped: its components went with it, and whatever they had set died with the objects they owned.
        private static void NotifySelection(bool selected)
        {
            foreach (var transform in s_SelectedTransforms)
            {
                if (transform == null)
                    continue;

                transform.GetComponents(s_Selectables);
                foreach (var selectable in s_Selectables)
                {
                    if (selected)
                        selectable.Select();
                    else
                        selectable.Deselect();
                }
            }
        }

        // A component recreated its physics objects, which resets their selected-drawing state, so re-enable it when the component is on a selected Transform.
        private static void OnSelectableCreated(IPhysicsSelectable selectable)
        {
            if (s_SelectedTransforms.Count == 0)
                return;

            if (selectable is Component component && s_SelectedTransforms.Contains(component.transform))
                selectable.Select();
        }

        // The selected drawing only reaches the screen when a Scene or Game view actually paints, and an idle view never paints on its own.
        // Any property change on any object arms the repaint countdown here; deliberately broad rather than filtered to the selection, since a repaint request is cheap.
        // Two paints, not one: a rebuild triggered by the change can land between the first paint and the next tick, so only the second paint is guaranteed to show the final state.
        private static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            for (var i = 0; i < stream.length; i++)
            {
                var kind = stream.GetEventType(i);
                if (kind is ObjectChangeKind.ChangeGameObjectOrComponentProperties or ObjectChangeKind.ChangeAssetObjectProperties)
                {
                    s_RepaintTicks = 2;
                    return;
                }
            }
        }

        // The update tick services the repaint countdown and any selection pass a play-mode transition deferred; enabling is otherwise event-driven via the selection change and the created bridge.
        private static void UpdateTick()
        {
            if (s_SelectionPassPending)
            {
                s_SelectionPassPending = false;
                OnSelectionChanged();
            }

            if (s_RepaintTicks <= 0)
                return;

            s_RepaintTicks--;

            InternalEditorUtility.RepaintAllViews();
        }

        #region Internal

        [AutoStaticsCleanup] private static readonly List<IPhysicsSelectable> s_Selectables = new();

        // The Transforms the current selection covers under the hierarchy-selection preference, rebuilt on every selection change so the created bridge can test membership without touching Selection.
        // NoAutoStaticsCleanup: the selection outlives a play session, and this is cleared and rebuilt by the selection pass itself (see OnCodeUnloading for the code-unload clear).
        [NoAutoStaticsCleanup] private static readonly HashSet<Transform> s_SelectedTransforms = new();

        // Scratch storage for the child expansion, reused across selection changes.
        [AutoStaticsCleanup] private static readonly List<Transform> s_ChildTransforms = new();

        // The cached hierarchy-selection preference, loaded from EditorPrefs at code load and written through the property.
        // NoAutoStaticsCleanup: a preference is not play-session state, and auto-cleaning it would reset it to zero (Nothing), silently switching selection drawing off for the rest of the editor's life.
        [NoAutoStaticsCleanup] private static HierarchySelection s_HierarchySelection;

        // EditorPrefs key for the hierarchy-selection preference.
        private const string HierarchySelectionKey = "Unity.U2D.Physics.Editor.HierarchySelection";

        // Remaining repaint requests, armed to two by a selection or published property change and decremented by the update tick.
        // Never raised anywhere else, so the number of paints per change is strictly bounded.
        [AutoStaticsCleanup] private static int s_RepaintTicks;

        // Whether a play-mode transition deferred a selection pass to the next editor tick, by which point the physics objects have been rebuilt.
        // NoAutoStaticsCleanup: armed DURING the transition the cleanup runs on, so cleaning it would throw the request away.
        [NoAutoStaticsCleanup] private static bool s_SelectionPassPending;

        #endregion
    }
}
