using System;
using System.Collections.Generic;

using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Project-scoped store of the custom-properties assets the project keeps on hand, one of which is live, plus the master switch applying them.
    // Stored under ProjectSettings/ so it travels with the project and is version-controlled.
    // It is not assigned on any component (the assign-and-use model, mirroring the engine's PhysicsCoreSettings2D).
    // This is the editor-only package settings; worlds are addressed by their own assets and are not stored here.
    [FilePath("ProjectSettings/Packages/com.unity.2d.physics/" + nameof(PhysicsPackageEditorSettings2D) + ".asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class PhysicsPackageEditorSettings2D : ScriptableSingleton<PhysicsPackageEditorSettings2D>
    {
        public IReadOnlyList<PhysicsCustomProperties> items => m_Items;

        // Whether custom properties are applied at all. Off by default, so a project opts in.
        public bool customPropertiesEnabled => m_CustomPropertiesEnabled;

        // The listed asset whose properties are surfaced, whether or not custom properties are currently switched on.
        public PhysicsCustomProperties liveAsset => m_LiveAsset;

        public PhysicsArea.CallbackSourceType defaultAreaCallbackSource => m_DefaultAreaCallbackSource;

        public PhysicsPose.CallbackSourceType defaultPoseCallbackSource => m_DefaultPoseCallbackSource;

        public PhysicsConstraint.CallbackSourceType defaultConstraintCallbackSource => m_DefaultConstraintCallbackSource;

        // The settings asset in effect, or null when custom properties are off, nothing is live, or the live asset has been deleted.
        // Components show no Custom Properties section when this is null.
        public PhysicsCustomProperties components =>
            m_CustomPropertiesEnabled && m_LiveAsset != null && m_Items.Contains(m_LiveAsset) ? m_LiveAsset : null;

        // Turns custom properties on or off for the project, leaving everything configured intact.
        public void SetCustomPropertiesEnabled(bool value)
        {
            if (m_CustomPropertiesEnabled == value)
                return;

            m_CustomPropertiesEnabled = value;
            Persist();
        }

        // Adds an asset to the list and returns its index, or the existing index when it is already listed.
        // Whatever is added becomes live: a user adding one is about to work on it, and it means switching custom properties on never appears to do nothing.
        public int AddItem(PhysicsCustomProperties asset)
        {
            if (asset == null)
                return -1;

            var existing = m_Items.IndexOf(asset);
            if (existing >= 0)
                return existing;

            m_Items.Add(asset);
            m_LiveAsset = asset;

            Persist();
            return m_Items.Count - 1;
        }

        // Removes the item only; the referenced asset is never deleted.
        // Removing the live item promotes the following one, or the previous one when it was last.
        public void RemoveItemAt(int index)
        {
            if (index < 0 || index >= m_Items.Count)
                return;

            var wasLive = m_Items[index] == m_LiveAsset;
            m_Items.RemoveAt(index);

            if (wasLive)
                m_LiveAsset = m_Items.Count == 0 ? null : m_Items[Mathf.Min(index, m_Items.Count - 1)];

            Persist();
        }

        // Drops every entry whose asset no longer exists, which is what deleting an asset from the project leaves behind.
        // Each one goes the same way removing it by hand does, so a deleted live entry promotes the following entry, or the previous one when it was last.
        // Returns true when the list changed, so a caller can rebuild its rows.
        public bool PruneMissingItems()
        {
            var pruned = false;

            for (var i = m_Items.Count - 1; i >= 0; i--)
            {
                if (m_Items[i] != null)
                    continue;

                RemoveItemAt(i);
                pruned = true;
            }

            return pruned;
        }

        // Moves an item within the list, which is the only thing the list order carries.
        // The live asset is tracked by reference, so reordering never changes which one is live.
        public void MoveItem(int from, int to)
        {
            if (from < 0 || from >= m_Items.Count || to < 0 || to >= m_Items.Count || from == to)
                return;

            var asset = m_Items[from];
            m_Items.RemoveAt(from);
            m_Items.Insert(to, asset);
            Persist();
        }

        // Makes a listed asset the live one whose properties every component surfaces.
        public void SetLiveAsset(PhysicsCustomProperties asset)
        {
            if (m_LiveAsset == asset || (asset != null && !m_Items.Contains(asset)))
                return;

            m_LiveAsset = asset;
            Persist();
        }

        // Sets the default callback source applied to newly-added areas.
        // Only seeds new components; existing components keep their serialized value.
        public void SetDefaultAreaCallbackSource(PhysicsArea.CallbackSourceType value)
        {
            if (m_DefaultAreaCallbackSource == value)
                return;

            m_DefaultAreaCallbackSource = value;
            Save(true);
        }

        // Sets the default callback source applied to newly-added poses.
        public void SetDefaultPoseCallbackSource(PhysicsPose.CallbackSourceType value)
        {
            if (m_DefaultPoseCallbackSource == value)
                return;

            m_DefaultPoseCallbackSource = value;
            Save(true);
        }

        // Sets the default callback source applied to newly-added constraints.
        public void SetDefaultConstraintCallbackSource(PhysicsConstraint.CallbackSourceType value)
        {
            if (m_DefaultConstraintCallbackSource == value)
                return;

            m_DefaultConstraintCallbackSource = value;
            Save(true);
        }

        // Persists to the ProjectSettings file and notifies open inspectors so they re-resolve the active asset.
        private void Persist()
        {
            Save(true);
            PhysicsCustomProperties.RaiseChanged();
        }

        #region Internal

        // The settings assets this project keeps on hand, in the order the user arranged them.
        // An entry can become null when its asset is deleted from the project.
        [SerializeField] private List<PhysicsCustomProperties> m_Items = new();

        // Whether custom properties are applied. Off by default, matching the callback-source defaults below.
        [SerializeField] private bool m_CustomPropertiesEnabled;

        // The listed asset whose properties every component surfaces.
        // Tracked by reference rather than by list index, so reordering the list cannot silently change which one is live.
        [SerializeField] private PhysicsCustomProperties m_LiveAsset;

        // The callback source a freshly-added area starts with, applied by the component-add bridge (see PhysicsComponentDefaults).
        // Defaults to Off, the same as Pose and Constraint, so a new area stays inert until contact or trigger callbacks are explicitly opted into.
        [SerializeField] private PhysicsArea.CallbackSourceType m_DefaultAreaCallbackSource = PhysicsArea.CallbackSourceType.Off;

        // The callback source a freshly-added pose starts with, applied by the same bridge.
        // Defaults to Off because body-update callbacks are an advanced, per-step feature most poses do not need.
        [SerializeField] private PhysicsPose.CallbackSourceType m_DefaultPoseCallbackSource = PhysicsPose.CallbackSourceType.Off;

        // The callback source a freshly-added constraint starts with, applied by the same bridge.
        // Defaults to Off because joint-threshold callbacks are an advanced feature most constraints do not need.
        [SerializeField] private PhysicsConstraint.CallbackSourceType m_DefaultConstraintCallbackSource = PhysicsConstraint.CallbackSourceType.Off;

        #endregion
    }

    // The "Package" page under Project Settings > Physics Core 2D.
    // Registered from the package editor assembly, so it appears only while the package is loaded.
    // Holds the component defaults, the master custom-properties switch, the list of properties assets (one live), and the live asset's editing pane.
    internal static class PhysicsPackageSettingsProvider
    {
        // The page path this provider registers under.
        internal const string SettingsPath = "Project/Physics Core 2D/Package";

        [SettingsProvider]
        public static SettingsProvider Create()
        {
            return new SettingsProvider(SettingsPath, SettingsScope.Project)
            {
                label = L10n.Tr("Package"),
                activateHandler = (_, rootElement) =>
                {
                    var settings = PhysicsPackageEditorSettings2D.instance;

                    var container = new VisualElement
                    {
                        style =
                        {
                            paddingTop = 8,
                            paddingLeft = 10,
                            paddingRight = 10
                        }
                    };

                    // Properties panel: the master switch in the title, then the entry list, then the live asset's editing pane.
                    // No inspector-element class here: its inset would shove the whole panel body right of the tables, and nothing in it label-aligns anyway.
                    var panel = MakePanel();

                    // The title is the switch: unchecking it greys the panel body below rather than hiding it, so the configuration is never lost, only inert.
                    // The checkbox leads and the label follows, so the title reads left-aligned with the tables below rather than as a labeled field.
                    var masterSwitch = new Toggle
                    {
                        value = settings.customPropertiesEnabled,
                        tooltip = L10n.Tr("Surface chosen definition properties at the top of component inspectors. Off, components show their stock inspector."),
                        style =
                        {
                            marginLeft = 0,
                            marginRight = 4
                        }
                    };
                    var titleRow = new VisualElement
                    {
                        style =
                        {
                            flexDirection = FlexDirection.Row,
                            alignItems = Align.Center,
                            marginBottom = 8
                        }
                    };
                    titleRow.Add(masterSwitch);
                    var titleLabel = new Label(L10n.Tr("Custom Properties"))
                    {
                        style =
                        {
                            unityFontStyleAndWeight = FontStyle.Bold
                        }
                    };

                    // Clicking the title toggles too, matching how a suffixed toggle label behaves.
                    titleLabel.RegisterCallback<ClickEvent>(_ => masterSwitch.value = !masterSwitch.value);
                    titleRow.Add(titleLabel);
                    panel.Add(titleRow);

                    var pane = new PhysicsCustomPropertiesPane
                    {
                        style =
                        {
                            marginTop = 10
                        }
                    };

                    void RefreshPane() => pane.SetAsset(settings.liveAsset);

                    var entryList = new PhysicsCustomPropertiesEntryList(RefreshPane);
                    panel.Add(entryList);
                    panel.Add(pane);
                    RefreshPane();

                    // Off greys the controls but leaves the empty-state messages readable, which is why the pane handles its own inert state rather than being disabled outright.
                    entryList.SetEnabled(settings.customPropertiesEnabled);
                    pane.SetInert(!settings.customPropertiesEnabled);
                    masterSwitch.RegisterValueChangedCallback(evt =>
                    {
                        settings.SetCustomPropertiesEnabled(evt.newValue);
                        entryList.SetEnabled(evt.newValue);
                        pane.SetInert(!evt.newValue);
                    });

                    // Component Defaults: values a newly-added component starts with, above the properties panel.
                    // One framed table per component, styled as a sibling of the tables above, so each set has its own header and stays legible as more defaults are added.
                    // These seed new components rather than surfacing per-asset settings.
                    var defaultsPanel = MakePanel();

                    // Separates this panel from the properties panel below it.
                    defaultsPanel.style.marginBottom = 10;

                    // Carry the inspector-element class so the aligned fields below find their label-alignment coordinator and sync to a shared column.
                    defaultsPanel.AddToClassList(InspectorElement.ussClassName);
                    defaultsPanel.Add(new Label(L10n.Tr("Component Defaults"))
                    {
                        style = { unityFontStyleAndWeight = FontStyle.Bold, marginBottom = 6 }
                    });

                    // Each field carries the aligned-field class; the inspector-classed defaultsPanel above coordinates them into a shared label column.
                    var alignedField = BaseField<Enum>.alignedFieldUssClassName;

                    // Physics Pose: the callback source.
                    defaultsPanel.Add(MakeDefaultsTable(L10n.Tr("Physics Pose"), first: true, out var poseDefaults));

                    var poseCallbackField = new EnumField(L10n.Tr("Callback Source"), settings.defaultPoseCallbackSource)
                    {
                        tooltip = L10n.Tr("The Callback Source a newly added pose starts with. Existing poses keep their own setting.")
                    };
                    poseCallbackField.AddToClassList(alignedField);
                    poseCallbackField.RegisterValueChangedCallback(evt => settings.SetDefaultPoseCallbackSource((PhysicsPose.CallbackSourceType)evt.newValue));
                    poseDefaults.Add(poseCallbackField);

                    // Physics Area: the callback source.
                    defaultsPanel.Add(MakeDefaultsTable(L10n.Tr("Physics Area"), first: false, out var areaDefaults));

                    var areaCallbackField = new EnumField(L10n.Tr("Callback Source"), settings.defaultAreaCallbackSource)
                    {
                        tooltip = L10n.Tr("The Callback Source a newly added area starts with. Existing areas keep their own setting.")
                    };
                    areaCallbackField.AddToClassList(alignedField);
                    areaCallbackField.RegisterValueChangedCallback(evt => settings.SetDefaultAreaCallbackSource((PhysicsArea.CallbackSourceType)evt.newValue));
                    areaDefaults.Add(areaCallbackField);

                    // Physics Constraint: the callback source.
                    defaultsPanel.Add(MakeDefaultsTable(L10n.Tr("Physics Constraint"), first: false, out var constraintDefaults));

                    var constraintCallbackField = new EnumField(L10n.Tr("Callback Source"), settings.defaultConstraintCallbackSource)
                    {
                        tooltip = L10n.Tr("The Callback Source a newly added constraint starts with. Existing constraints keep their own setting.")
                    };
                    constraintCallbackField.AddToClassList(alignedField);
                    constraintCallbackField.RegisterValueChangedCallback(evt => settings.SetDefaultConstraintCallbackSource((PhysicsConstraint.CallbackSourceType)evt.newValue));
                    constraintDefaults.Add(constraintCallbackField);

                    container.Add(defaultsPanel);
                    container.Add(panel);

                    // Static page title, matching the standard set by the sibling Settings page.
                    var title = new Label(L10n.Tr("PhysicsCore Package 2D"))
                    {
                        style =
                        {
                            fontSize = 18,
                            unityFontStyleAndWeight = FontStyle.Bold,
                            marginTop = 6,
                            marginBottom = 6,
                            marginLeft = 10
                        }
                    };
                    rootElement.Add(title);

                    // Scroll so a small Project Settings window still reaches every item and the active asset's editor.
                    var scroll = new ScrollView(ScrollViewMode.Vertical)
                    {
                        style =
                        {
                            flexGrow = 1
                        }
                    };
                    scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                    scroll.Add(container);
                    rootElement.Add(scroll);
                },
                keywords = new[] { "physics", "2d", "authoring", "common", "component" }
            };
        }

        // One component's defaults, as a framed table matching the tables in the properties panel.
        // The first sits flush under the panel title; later ones carry a top margin so the tables read as separate sets.
        private static VisualElement MakeDefaultsTable(string title, bool first, out VisualElement content)
        {
            var table = PhysicsCustomPropertiesPane.MakeTitledTable(title, out content);
            table.style.marginTop = first ? 0 : 8;
            return table;
        }

        // A rounded bordered panel matching the package's inspector panels.
        private static VisualElement MakePanel()
        {
            var panel = new VisualElement
            {
                style =
                {
                    paddingTop = 8,
                    paddingBottom = 8,
                    paddingLeft = 8,
                    paddingRight = 8,
                    borderTopWidth = 1,
                    borderBottomWidth = 1,
                    borderLeftWidth = 1,
                    borderRightWidth = 1,
                    borderTopLeftRadius = 4,
                    borderTopRightRadius = 4,
                    borderBottomLeftRadius = 4,
                    borderBottomRightRadius = 4
                }
            };
            var bc = PhysicsComponentEditor.PanelBorderColor;
            panel.style.borderTopColor = bc;
            panel.style.borderBottomColor = bc;
            panel.style.borderLeftColor = bc;
            panel.style.borderRightColor = bc;
            return panel;
        }

    }
}
