using System;
using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // How the inline panel beneath an assigned geometry or definition asset slot is presented.
    internal enum AssetPanelDisplay
    {
        // No panel; the slot stands alone and Select on it reaches the asset.
        Off,

        // The panel is shown read-only.
        View,

        // The panel is shown fully editable, editing the assigned asset inline, with a notice that a shared asset is being edited.
        Edit
    }

    // Persists the inspector foldout expand/collapse state for this package's component editors in a single EditorPrefs entry (keyed by foldout id).
    // Using one entry instead of UI Toolkit's viewDataKey means the whole layout can be reset from the Physics Core preferences page.
    // The viewDataKey state has no public reset API.
    internal static partial class PhysicsInspectorPrefs
    {
        [Serializable]
        private struct Entry
        {
            public string id;
            public bool expanded;
        }

        [Serializable]
        private class Store
        {
            public List<Entry> entries = new();
        }

        private static Dictionary<string, bool> State
        {
            get
            {
                if (s_State != null)
                    return s_State;

                s_State = new Dictionary<string, bool>();
                var json = EditorPrefs.GetString(PrefsKey, string.Empty);
                if (!string.IsNullOrEmpty(json))
                {
                    var store = JsonUtility.FromJson<Store>(json);
                    if (store?.entries != null)
                    {
                        foreach (var entry in store.entries)
                            s_State[entry.id] = entry.expanded;
                    }
                }

                return s_State;
            }
        }

        public static bool GetExpanded(string id, bool defaultExpanded)
            => State.GetValueOrDefault(id, defaultExpanded);

        public static void SetExpanded(string id, bool expanded)
        {
            State[id] = expanded;

            var store = new Store();
            foreach (var kvp in State)
                store.entries.Add(new Entry
                {
                    id = kvp.Key,
                    expanded = kvp.Value
                });
            EditorPrefs.SetString(PrefsKey, JsonUtility.ToJson(store));
        }

        // Reset all stored foldout states to their defaults by removing the EditorPrefs entry.
        // Already open inspectors keep their current layout until rebuilt (reselect the object to refresh).
        internal static void ResetFoldouts()
        {
            EditorPrefs.DeleteKey(PrefsKey);
            s_State = null;
        }

        // Clear the display preferences, so both return to the default read-only panel.
        internal static void ResetPreviewPanels()
        {
            EditorPrefs.DeleteKey(GeometryDisplayKey);
            EditorPrefs.DeleteKey(DefinitionDisplayKey);
        }

        // How the panel beneath an assigned Geometry Asset slot is presented: hidden, read-only, or editing the asset inline.
        internal static AssetPanelDisplay geometryDisplay
        {
            get => (AssetPanelDisplay)EditorPrefs.GetInt(GeometryDisplayKey, (int)AssetPanelDisplay.View);
            set
            {
                EditorPrefs.SetInt(GeometryDisplayKey, (int)value);
                RebuildOpenInspectors();
            }
        }

        // How the panel beneath an assigned Definition Asset slot (including the area's override slots) is presented.
        internal static AssetPanelDisplay definitionDisplay
        {
            get => (AssetPanelDisplay)EditorPrefs.GetInt(DefinitionDisplayKey, (int)AssetPanelDisplay.View);
            set
            {
                EditorPrefs.SetInt(DefinitionDisplayKey, (int)value);
                RebuildOpenInspectors();
            }
        }

        // Rebuild every open inspector so a preview preference takes effect without a reselect.
        // A full rebuild rather than a targeted one: the preview panels are built in five places across the area, pose and constraint editors, and this covers them all.
        private static void RebuildOpenInspectors() => ActiveEditorTracker.sharedTracker.ForceRebuild();

        #region Internal

        private const string PrefsKey = "Unity.U2D.Physics.Editor.FoldoutState";
        private const string GeometryDisplayKey = "Unity.U2D.Physics.Editor.GeometryDisplay";
        private const string DefinitionDisplayKey = "Unity.U2D.Physics.Editor.DefinitionDisplay";

        [AutoStaticsCleanup] private static Dictionary<string, bool> s_State;

        #endregion
    }
}
