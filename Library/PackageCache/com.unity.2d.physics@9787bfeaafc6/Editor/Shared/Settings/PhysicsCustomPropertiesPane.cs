using System;
using System.Collections.Generic;

using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // The two-list editor for one PhysicsCustomProperties asset: the component types it configures, and the properties surfaced for the selected one.
    // Hosted both by the Package settings page and by the asset's own inspector, so it lays out side by side when there is width and stacks when there is not.
    // Every edit goes through SerializedProperty, so the whole pane is undoable.
    internal sealed class PhysicsCustomPropertiesPane : VisualElement
    {
        public PhysicsCustomPropertiesPane()
        {
            style.flexDirection = FlexDirection.Row;
            ApplyTableStyle(this);
            AddToClassList(TableClassName);

            m_ComponentColumn = new VisualElement
            {
                style =
                {
                    flexGrow = 1,
                    flexBasis = 0,
                    minWidth = 0
                }
            };
            m_ComponentColumn.AddToClassList(PaneClassName);
            Add(m_ComponentColumn);

            m_PropertyColumn = new VisualElement
            {
                style =
                {
                    flexGrow = 1,
                    flexBasis = 0,
                    minWidth = 0
                }
            };
            m_PropertyColumn.AddToClassList(PaneClassName);
            m_PropertyColumn.AddToClassList(DividerClassName);
            Add(m_PropertyColumn);

            // Which edge of the second column carries the divider is set by ApplyLayout, since it moves when the columns stack.
            m_PropertyColumn.style.borderLeftWidth = 1;

            // Flip between side-by-side and stacked on available width, which is what lets the asset's own inspector host this in a narrow column.
            RegisterCallback<GeometryChangedEvent>(_ => ApplyLayout());

            // An edit made elsewhere (the asset's other host, or an undo) refreshes the pane.
            // Deferred, since a change raised by our own edit would otherwise rebuild inside the change callback.
            m_OnSettingsChanged = () => schedule.Execute(Rebuild);
            RegisterCallback<AttachToPanelEvent>(_ => PhysicsCustomProperties.Changed += m_OnSettingsChanged);
            RegisterCallback<DetachFromPanelEvent>(_ => PhysicsCustomProperties.Changed -= m_OnSettingsChanged);

            // An undo restores the asset without raising the settings-changed event, so it needs its own hook to re-read what it holds.
            m_OnUndoRedo = () => schedule.Execute(Rebuild);
            RegisterCallback<AttachToPanelEvent>(_ => Undo.undoRedoPerformed += m_OnUndoRedo);
            RegisterCallback<DetachFromPanelEvent>(_ => Undo.undoRedoPerformed -= m_OnUndoRedo);
        }

        // Point the pane at an asset, or at nothing.
        // With no asset the columns carry no lists and the component column shows the message telling the user to create one.
        public void SetAsset(PhysicsCustomProperties asset)
        {
            if (m_Asset == asset)
            {
                Rebuild();
                return;
            }

            m_Asset = asset;
            m_SerializedObject = asset != null ? new SerializedObject(asset) : null;
            m_SelectedTypeName = null;
            Rebuild();
        }

        // Grey the pane's controls and empty-state messages, used while the master switch is off. See Inertable.
        public void SetInert(bool inert)
        {
            if (m_Inert == inert)
                return;

            m_Inert = inert;
            Rebuild();
        }

        // Rebuild both columns from the asset, preserving which component row was selected.
        private void Rebuild()
        {
            m_ComponentColumn.Clear();
            m_PropertyColumn.Clear();

            if (m_Asset != null)
                m_SerializedObject.Update();

            BuildComponentColumn();
            BuildPropertyColumn();
            ApplyLayout();
        }

        // Register an element (a bar, a list, an empty-state message, the inherited block) so it greys while the pane is inert.
        private T Inertable<T>(T element) where T : VisualElement
        {
            element.SetEnabled(!m_Inert);
            return element;
        }

        // Side by side when the pane is wide enough for two usable columns, stacked otherwise.
        private void ApplyLayout()
        {
            var width = resolvedStyle.width;
            if (float.IsNaN(width) || width <= 0f)
                return;

            var stacked = width < StackedWidthThreshold;
            style.flexDirection = stacked ? FlexDirection.Column : FlexDirection.Row;
            m_PropertyColumn.style.borderLeftWidth = stacked ? 0 : 1;
            m_PropertyColumn.style.borderTopWidth = stacked ? 1 : 0;

            // Side by side, the columns split the width in the same proportion as the entry rows above, so the divider between them lines up with the one between an entry's name and its asset.
            // Stacked, that same pair would share the pane's HEIGHT instead and squash each column's contents into half of it, so they size to their content instead.
            ApplyColumnFlex(m_ComponentColumn, stacked, ComponentShare);
            ApplyColumnFlex(m_PropertyColumn, stacked, PropertyShare);
        }

        // Set one column's flex for the current orientation, share being its portion of the width when side by side. See ApplyLayout.
        private static void ApplyColumnFlex(VisualElement column, bool stacked, float share)
        {
            column.style.flexGrow = stacked ? 0f : share;
            column.style.flexBasis = stacked ? StyleKeyword.Auto : new StyleLength(0f);
            column.style.flexShrink = 0;
        }

        #region Component column

        // The left column: a bar with the add button, then the configured component types, or an empty-state message.
        private void BuildComponentColumn()
        {
            m_ComponentColumn.Add(Inertable(MakeBar(L10n.Tr("Component"), ShowAddComponent, out var addButton)));
            addButton.name = AddComponentButtonName;

            // Enabled only while the dropdown has something to offer, so it never opens empty.
            var canAdd = CollectAddableComponents(out _, out _);
            addButton.SetEnabled(canAdd);
            if (m_Asset != null && !canAdd)
                addButton.tooltip = L10n.Tr("Every component is already added.");

            var rows = CollectComponentRows();
            if (rows.Count == 0)
            {
                // With no asset the message names the missing asset; with an asset present it names the missing component.
                m_ComponentColumn.Add(Inertable(MakeEmptyState(m_Asset == null
                    ? L10n.Tr("Create a new Custom Property to begin customizing components.")
                    : L10n.Tr("Add a Component to begin customizing properties."))));
                return;
            }

            var list = MakeList(rows.Count);
            list.itemsSource = rows;
            list.makeItem = () =>
            {
                var row = new VisualElement
                {
                    style =
                    {
                        flexDirection = FlexDirection.Row,
                        alignItems = Align.Center,
                        paddingLeft = 4
                    }
                };
                row.Add(new Image
                {
                    name = IconName,
                    scaleMode = ScaleMode.ScaleToFit,
                    style =
                    {
                        width = 16,
                        height = 16,
                        marginRight = 4,
                        flexShrink = 0
                    }
                });
                // In a narrow column the name gives up space and ends in an ellipsis, so the suffix beside it stays readable.
                // Without a zero minimum width the name never shrinks, so it is clipped at the column edge instead.
                // A cut-short label would show its own full text on hover and hide the row's tooltip, so that is turned off.
                row.Add(new Label
                {
                    name = LabelName,
                    displayTooltipWhenElided = false,
                    style =
                    {
                        minWidth = 0,
                        flexShrink = 1,
                        overflow = Overflow.Hidden,
                        textOverflow = TextOverflow.Ellipsis,
                        whiteSpace = WhiteSpace.NoWrap
                    }
                });

                // The suffix only marks a missing type, which the row must still say however narrow it gets.
                row.Add(new Label
                {
                    name = SuffixName,
                    style =
                    {
                        flexShrink = 0,
                        marginLeft = 6,
                        opacity = 0.6f,
                        whiteSpace = WhiteSpace.NoWrap
                    }
                });
                return row;
            };
            list.bindItem = (element, index) =>
            {
                var row = rows[index];
                element.Q<Image>(IconName).image = row.icon;
                element.Q<Label>(LabelName).text = row.label;

                var suffix = element.Q<Label>(SuffixName);
                suffix.text = row.suffix;
                suffix.style.display = string.IsNullOrEmpty(row.suffix) ? DisplayStyle.None : DisplayStyle.Flex;

                element.tooltip = row.tooltip;
            };

            // The selection drives the property column, so a change rebuilds it rather than the whole pane.
            list.selectionChanged += _ =>
            {
                m_SelectedTypeName = list.selectedIndex >= 0 && list.selectedIndex < rows.Count ? rows[list.selectedIndex].typeName : null;
                m_PropertyColumn.Clear();
                BuildPropertyColumn();
            };

            AddRowMenu(list, index => RemoveComponent(rows[index].typeName), includeDuplicate: false);
            AddDeleteKey(list, index => RemoveComponent(rows[index].typeName));

            // Restore the previous selection, or fall back to the first row so the property column is never needlessly empty.
            // Without notify: Rebuild builds the property column itself right after this, so the selection callback firing here would build it twice.
            var selected = rows.FindIndex(row => row.typeName == m_SelectedTypeName);
            if (selected < 0)
                selected = 0;
            list.SetSelectionWithoutNotify(new[] { selected });
            m_SelectedTypeName = rows[selected].typeName;

            m_ComponentColumn.Add(Inertable(list));
        }

        // The component rows to display, in the same order the add dropdown lists them: family groups first, then concrete types alphabetically.
        // The order is derived rather than authored, so the list carries no gripper and nothing about it is stored.
        private List<ComponentRow> CollectComponentRows()
        {
            var rows = new List<ComponentRow>();
            if (m_Asset == null)
                return rows;

            var order = new List<Type>(PhysicsDefinitionCatalog.FamilyTypes());
            order.AddRange(PhysicsDefinitionCatalog.EligibleComponentTypes());

            var configured = new HashSet<string>();
            foreach (var entry in m_Asset.m_Types)
                if (entry != null && !string.IsNullOrEmpty(entry.typeName))
                    configured.Add(entry.typeName);

            // Known types in catalog order first.
            foreach (var type in order)
                if (configured.Remove(type.FullName))
                    rows.Add(ComponentRow.ForType(type));

            // Then anything stored that the catalog does not know about, so a type from a removed script is still visible and removable.
            foreach (var typeName in configured)
                rows.Add(ComponentRow.ForMissing(typeName));

            return rows;
        }

        // Open the searchable component-type dropdown, offering only types not already configured.
        private void ShowAddComponent(VisualElement anchor)
        {
            if (!CollectAddableComponents(out var candidates, out var families))
                return;

            var dropdown = new PhysicsComponentTypeDropdown(candidates, families, AddComponent);
            dropdown.Show(anchor.worldBound);
        }

        // The component types and family groups the add dropdown can still offer: every eligible one the asset does not already configure.
        // The add button and the dropdown both read this, so the button is enabled exactly when the dropdown has an entry to show.
        // Returns false when there is nothing left to add, including when there is no asset.
        private bool CollectAddableComponents(out List<Type> candidates, out List<Type> families)
        {
            candidates = new List<Type>();
            families = new List<Type>();
            if (m_Asset == null)
                return false;

            var configured = new HashSet<string>();
            foreach (var entry in m_Asset.m_Types)
                if (entry != null && !string.IsNullOrEmpty(entry.typeName))
                    configured.Add(entry.typeName);

            foreach (var type in PhysicsDefinitionCatalog.EligibleComponentTypes())
                if (!configured.Contains(type.FullName))
                    candidates.Add(type);

            foreach (var type in PhysicsDefinitionCatalog.FamilyTypes())
                if (!configured.Contains(type.FullName))
                    families.Add(type);

            return candidates.Count > 0 || families.Count > 0;
        }

        // Add a component type entry and select it, so the property column is usable straight away.
        private void AddComponent(Type type)
        {
            var typesProp = m_SerializedObject.FindProperty(nameof(PhysicsCustomProperties.m_Types));
            typesProp.arraySize++;

            var entry = typesProp.GetArrayElementAtIndex(typesProp.arraySize - 1);
            entry.FindPropertyRelative(nameof(PhysicsCustomProperties.TypeEntry.typeName)).stringValue = type.FullName;
            entry.FindPropertyRelative(nameof(PhysicsCustomProperties.TypeEntry.properties)).ClearArray();
            Apply();

            m_SelectedTypeName = type.FullName;
            Rebuild();
        }

        // Remove a component type entry. No confirmation: the edit is undoable.
        private void RemoveComponent(string typeName)
        {
            var typesProp = m_SerializedObject.FindProperty(nameof(PhysicsCustomProperties.m_Types));
            var index = IndexOfType(typesProp, typeName);
            if (index < 0)
                return;

            // The displayed row position, remembered so the selection can fall to the next row (or the previous one when it was last).
            // The stored entry index is no use for this: the list displays catalog order, not storage order.
            var rowIndex = CollectComponentRows().FindIndex(row => row.typeName == typeName);

            typesProp.DeleteArrayElementAtIndex(index);
            Apply();

            var rows = CollectComponentRows();
            m_SelectedTypeName = rows.Count == 0 ? null : rows[Mathf.Clamp(rowIndex, 0, rows.Count - 1)].typeName;
            Rebuild();
        }

        #endregion

        #region Property column

        // The right column: a bar with the add button, the inherited block when there is one, then the draggable property rows.
        // The add button is enabled only while a component row is selected and the dropdown has a property left to offer it.
        private void BuildPropertyColumn()
        {
            m_PropertyColumn.Add(Inertable(MakeBar(L10n.Tr("Property"), ShowAddProperty, out var addButton)));
            addButton.name = AddPropertyButtonName;

            var selectedType = m_Asset != null ? ResolveSelectedType() : null;
            var entryIndex = m_Asset != null ? IndexOfType(m_SerializedObject.FindProperty(nameof(PhysicsCustomProperties.m_Types)), m_SelectedTypeName) : -1;

            // A row whose type no longer exists has no properties to offer, so it leaves the button disabled too.
            var canAdd = entryIndex >= 0 && selectedType != null && CollectAddableProperties(selectedType, entryIndex).Count > 0;
            addButton.SetEnabled(canAdd);
            if (entryIndex >= 0 && selectedType != null && !canAdd)
                addButton.tooltip = L10n.Tr("Every property is already added.");

            if (entryIndex < 0)
                return;

            // Inherited properties come from the family groups configured in the same asset, so they only apply to a concrete type.
            var inherited = selectedType != null && !PhysicsDefinitionCatalog.IsFamily(selectedType)
                ? m_Asset.GetInheritedProperties(selectedType)
                : new List<PhysicsCustomProperties.InheritedProperty>();

            // Tooltips are re-derived from the live fields each rebuild, so a row never shows stale help text.
            var tooltips = new Dictionary<string, string>();
            if (selectedType != null)
                foreach (var option in PhysicsDefinitionCatalog.GetSelectableProperties(selectedType))
                    tooltips[option.path] = option.tooltip;

            // The inherited block is appended after the authored rows, under its own header bar, so the list reads top to bottom as "what this type adds" then "what it gets from a group".
            void AppendInherited()
            {
                if (inherited.Count == 0)
                    return;

                m_PropertyColumn.Add(Inertable(MakeInheritedHeader()));

                // Scrolls past the same row ceiling the lists use, so a group surfacing a lot of properties cannot push the rest of the page away.
                var scroll = new ScrollView(ScrollViewMode.Vertical)
                {
                    style =
                    {
                        maxHeight = MaxListRows * RowHeight
                    }
                };
                scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;

                foreach (var property in inherited)
                    scroll.Add(MakeInheritedRow(property, tooltips));

                m_PropertyColumn.Add(Inertable(scroll));
            }

            var propsProp = m_SerializedObject
                .FindProperty(nameof(PhysicsCustomProperties.m_Types))
                .GetArrayElementAtIndex(entryIndex)
                .FindPropertyRelative(nameof(PhysicsCustomProperties.TypeEntry.properties));

            if (propsProp.arraySize == 0)
            {
                m_PropertyColumn.Add(Inertable(MakeEmptyState(L10n.Tr("Add a Property to begin customizing this component."))));
                AppendInherited();
                return;
            }

            // A plain string list mirrors the serialized array; a drag reorders the mirror and the change is written back below.
            // Mirrored rather than bound: binding a ListView installs the binding system's own row binding, which overrides a custom bindItem and leaves the rows blank.
            // This is the one list whose order is authored: it is the order the component's inspector section surfaces the properties in.
            var paths = new List<string>();
            for (var i = 0; i < propsProp.arraySize; i++)
                paths.Add(propsProp.GetArrayElementAtIndex(i).stringValue);

            var list = MakeList(paths.Count);
            list.reorderable = true;
            list.reorderMode = ListViewReorderMode.Animated;
            list.itemsSource = paths;
            // The label sits in a row rather than being the row itself, so it can be centred; see the drag-container rule in the table stylesheet.
            list.makeItem = () =>
            {
                var row = new VisualElement
                {
                    style =
                    {
                        flexDirection = FlexDirection.Row,
                        alignItems = Align.Center,
                        paddingLeft = 2
                    }
                };
                row.Add(new Label
                {
                    name = LabelName,
                    style =
                    {
                        overflow = Overflow.Hidden,
                        textOverflow = TextOverflow.Ellipsis,
                        whiteSpace = WhiteSpace.NoWrap
                    }
                });
                return row;
            };
            list.bindItem = (element, index) =>
            {
                var path = paths[index];
                var label = element.Q<Label>(LabelName);
                label.text = PhysicsDefinitionCatalog.NicifyPath(path);

                // Prefer the field's own tooltip, falling back to the raw path, which at least disambiguates two similarly named properties.
                label.tooltip = tooltips.TryGetValue(path, out var tip) && !string.IsNullOrEmpty(tip) ? tip : path;
            };

            // The ListView has already reordered the mirror, so the serialized array just takes its new order, undoably.
            list.itemIndexChanged += (_, _) =>
            {
                for (var i = 0; i < paths.Count; i++)
                    propsProp.GetArrayElementAtIndex(i).stringValue = paths[i];

                Apply();
            };

            AddRowMenu(list, index => RemoveProperty(entryIndex, index), includeDuplicate: false);
            AddDeleteKey(list, index => RemoveProperty(entryIndex, index));

            // After a delete, land the selection on the row that took the deleted one's place (or the new last row), so a run of deletes needs no re-clicking.
            if (m_PendingPropertySelection >= 0)
            {
                list.SetSelectionWithoutNotify(new[] { Mathf.Min(m_PendingPropertySelection, paths.Count - 1) });
                m_PendingPropertySelection = -1;
            }

            m_PropertyColumn.Add(Inertable(list));
            AppendInherited();
        }

        // Open the searchable property dropdown for the selected component type, offering only properties it does not already surface.
        private void ShowAddProperty(VisualElement anchor)
        {
            var selectedType = ResolveSelectedType();
            if (selectedType == null)
                return;

            var typesProp = m_SerializedObject.FindProperty(nameof(PhysicsCustomProperties.m_Types));
            var entryIndex = IndexOfType(typesProp, m_SelectedTypeName);
            if (entryIndex < 0)
                return;

            var options = CollectAddableProperties(selectedType, entryIndex);
            if (options.Count == 0)
                return;

            var propsProp = typesProp.GetArrayElementAtIndex(entryIndex).FindPropertyRelative(nameof(PhysicsCustomProperties.TypeEntry.properties));
            var isFamily = PhysicsDefinitionCatalog.IsFamily(selectedType);

            var dropdown = new PhysicsPropertyDropdown(options, path =>
            {
                propsProp.arraySize++;
                propsProp.GetArrayElementAtIndex(propsProp.arraySize - 1).stringValue = path;

                // Adding to a family group absorbs the same property from every concrete type in it, which then shows it as an inherited row instead of a duplicate.
                if (isFamily)
                    AbsorbFromConcretes(typesProp, selectedType, path);

                Apply();
                Rebuild();
            });
            dropdown.Show(anchor.worldBound);
        }

        // The properties the add dropdown can still offer the component type at `entryIndex`: every selectable one it does not already surface.
        // A concrete type also cannot re-add a property a family group already surfaces on it.
        // The add button and the dropdown both read this, so the button is enabled exactly when the dropdown has an entry to show.
        private List<PhysicsDefinitionCatalog.PropertyOption> CollectAddableProperties(Type selectedType, int entryIndex)
        {
            var propsProp = m_SerializedObject
                .FindProperty(nameof(PhysicsCustomProperties.m_Types))
                .GetArrayElementAtIndex(entryIndex)
                .FindPropertyRelative(nameof(PhysicsCustomProperties.TypeEntry.properties));

            var existing = new HashSet<string>();
            for (var i = 0; i < propsProp.arraySize; i++)
                existing.Add(propsProp.GetArrayElementAtIndex(i).stringValue);

            if (!PhysicsDefinitionCatalog.IsFamily(selectedType))
                foreach (var property in m_Asset.GetInheritedProperties(selectedType))
                    existing.Add(property.path);

            var addable = new List<PhysicsDefinitionCatalog.PropertyOption>();
            foreach (var option in PhysicsDefinitionCatalog.GetSelectableProperties(selectedType))
                if (!existing.Contains(option.path))
                    addable.Add(option);

            return addable;
        }

        // Remove one property from a component type entry. No confirmation: the edit is undoable.
        private void RemoveProperty(int entryIndex, int propertyIndex)
        {
            var propsProp = m_SerializedObject
                .FindProperty(nameof(PhysicsCustomProperties.m_Types))
                .GetArrayElementAtIndex(entryIndex)
                .FindPropertyRelative(nameof(PhysicsCustomProperties.TypeEntry.properties));

            if (propertyIndex < 0 || propertyIndex >= propsProp.arraySize)
                return;

            propsProp.DeleteArrayElementAtIndex(propertyIndex);
            Apply();

            m_PendingPropertySelection = propertyIndex;
            Rebuild();
        }

        // Drop a path from every concrete type entry under a family base, the silent absorb when it is added to the group.
        private static void AbsorbFromConcretes(SerializedProperty typesProp, Type baseType, string path)
        {
            var concretes = PhysicsDefinitionCatalog.EligibleComponentTypes();
            var absorbed = new HashSet<string>();
            foreach (var type in concretes)
                if (type != baseType && baseType.IsAssignableFrom(type))
                    absorbed.Add(type.FullName);

            for (var i = 0; i < typesProp.arraySize; i++)
            {
                var entry = typesProp.GetArrayElementAtIndex(i);
                if (!absorbed.Contains(entry.FindPropertyRelative(nameof(PhysicsCustomProperties.TypeEntry.typeName)).stringValue))
                    continue;

                var propsProp = entry.FindPropertyRelative(nameof(PhysicsCustomProperties.TypeEntry.properties));
                for (var j = propsProp.arraySize - 1; j >= 0; j--)
                    if (propsProp.GetArrayElementAtIndex(j).stringValue == path)
                        propsProp.DeleteArrayElementAtIndex(j);
            }
        }

        // The header bar separating the inherited block from the authored rows above it.
        // Styled as a bar rather than a plain label, so the split between the two groups of rows is as legible as the column's own header.
        private static VisualElement MakeInheritedHeader()
        {
            var bar = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    height = BarHeight,
                    borderTopWidth = 1,
                    borderBottomWidth = 1
                }
            };
            bar.AddToClassList(BarClassName);

            bar.Add(new Label(L10n.Tr("Inherited Property"))
            {
                tooltip = L10n.Tr("Properties this component type gets from a group configured above. Manage them in that group's own entry."),
                style =
                {
                    marginLeft = 6,
                    opacity = 0.8f
                }
            });

            return bar;
        }

        // One inherited property: shown but not editable from here, with an info icon naming the group that surfaces it.
        private static VisualElement MakeInheritedRow(PhysicsCustomProperties.InheritedProperty property, Dictionary<string, string> tooltips)
        {
            var row = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    height = RowHeight,
                    paddingLeft = 4
                }
            };

            // The icon leads the row, where the authored rows have their drag handle, so both kinds of row read down a single left edge.
            var icon = new Image
            {
                image = EditorGUIUtility.IconContent("console.infoicon").image,
                scaleMode = ScaleMode.ScaleToFit,
                tooltip = string.Format(L10n.Tr("Surfaced by {0}. Manage it in that group's own entry."), property.groupLabel),
                style =
                {
                    width = 16,
                    height = 16,
                    marginRight = 4,
                    flexShrink = 0
                }
            };
            row.Add(icon);

            // Only the label is dimmed, marking the row as not editable from here.
            // The icon stays at full strength, since it is the thing telling the user why.
            var label = new Label(PhysicsDefinitionCatalog.NicifyPath(property.path))
            {
                style =
                {
                    flexGrow = 1,
                    opacity = 0.6f,
                    overflow = Overflow.Hidden,
                    textOverflow = TextOverflow.Ellipsis,
                    whiteSpace = WhiteSpace.NoWrap
                }
            };
            label.tooltip = tooltips != null && tooltips.TryGetValue(property.path, out var tip) && !string.IsNullOrEmpty(tip) ? tip : property.path;
            row.Add(label);

            return row;
        }

        #endregion

        #region Shared parts

        // A list bar: the add button at the left end, then the title.
        // Every add button in this UI uses the same plus-with-chevron toolbar icon.
        private static VisualElement MakeBar(string title, Action<VisualElement> onAdd, out Button addButton)
        {
            var bar = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    height = BarHeight,
                    borderBottomWidth = 1
                }
            };
            bar.AddToClassList(BarClassName);

            var button = new Button
            {
                tooltip = string.Format(L10n.Tr("Add {0}"), title),
                style =
                {
                    width = 24,
                    height = BarHeight - BarButtonInset * 2,
                    marginTop = BarButtonInset,
                    marginBottom = BarButtonInset,
                    marginLeft = BarButtonInset,
                    marginRight = 0,
                    paddingTop = 0,
                    paddingBottom = 0,
                    paddingLeft = 0,
                    paddingRight = 0,
                    alignItems = Align.Center,
                    justifyContent = Justify.Center,
                    flexShrink = 0
                }
            };
            button.Add(new Image
            {
                image = EditorGUIUtility.IconContent(AddIconName).image,
                scaleMode = ScaleMode.ScaleToFit,
                style =
                {
                    width = 16,
                    height = 16,
                    flexShrink = 0
                }
            });
            // Not focusable: clicking it only opens the dropdown, so it has no state worth keeping focus for, and a focus ring left behind on the bar reads as a selection.
            button.focusable = false;
            button.clicked += () => onAdd(button);
            bar.Add(button);

            bar.Add(new Label(title)
            {
                style =
                {
                    marginLeft = 6,
                    opacity = 0.8f
                }
            });

            addButton = button;
            return bar;
        }

        // A list sized to its content between a floor that leaves room for an empty-state message and a ceiling past which it scrolls internally.
        // Growing without a ceiling would push the bar and its add button off screen once the hosting page starts scrolling.
        private static ListView MakeList(int itemCount)
        {
            var list = new ListView
            {
                showBoundCollectionSize = false,
                showBorder = false,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                selectionType = SelectionType.Single,
                fixedItemHeight = RowHeight,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight
            };

            SnapReorderHandles(list);
            list.style.height = Mathf.Clamp(itemCount * RowHeight, MinListHeight, MaxListRows * RowHeight);
            return list;
        }

        // A framed table with a titled bar and an empty content area below it, styled exactly like the component and property tables.
        // Used for content that is not a list but should read as a sibling of the tables on the same page.
        internal static VisualElement MakeTitledTable(string title, out VisualElement content)
        {
            var table = new VisualElement();
            ApplyTableStyle(table);
            table.AddToClassList(TableClassName);

            var bar = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    height = BarHeight,
                    borderBottomWidth = 1
                }
            };
            bar.AddToClassList(BarClassName);
            bar.Add(new Label(title)
            {
                style =
                {
                    marginLeft = 6,
                    opacity = 0.8f
                }
            });
            table.Add(bar);

            content = new VisualElement
            {
                style =
                {
                    paddingTop = 4,
                    paddingBottom = 4,
                    paddingLeft = 4,
                    paddingRight = 4
                }
            };
            content.AddToClassList(PaneClassName);
            table.Add(content);

            return table;
        }

        // Attach the shared stylesheet holding the tables' theme colors, so both widgets read the same variables in either theme.
        // Scoped to the element's own subtree; AssetDatabase caches the load, so applying it per build is cheap.
        internal static void ApplyTableStyle(VisualElement element)
        {
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(TableStyleSheetPath);
            if (sheet != null)
                element.styleSheets.Add(sheet);
        }

        // Keep a reorder handle's two bars an equal thickness on a fractionally scaled display.
        // The bars are one point tall, which at (say) 175% scaling is 1.75 physical pixels, so each rounds to one or two real pixels depending on where it lands: one bar draws twice as thick as the other.
        // Sizing them to a whole number of physical pixels instead makes both round identically, whatever the scale.
        // Re-applied on geometry changes, since the handles belong to recycled rows and are created as the list scrolls.
        internal static void SnapReorderHandles(ListView list)
        {
            var pixelsPerPoint = EditorGUIUtility.pixelsPerPoint;
            if (Mathf.Approximately(pixelsPerPoint, 1f))
                return;

            var twoPixels = 2f / pixelsPerPoint;
            list.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                foreach (var handle in list.Query<VisualElement>(null, ReorderHandleClassName).ToList())
                foreach (var bar in handle.Children())
                {
                    bar.style.height = twoPixels;
                    bar.style.minHeight = twoPixels;
                    bar.style.marginTop = twoPixels;
                    bar.style.marginBottom = 0;
                }
            });
        }

        // The centered message shown in place of a list that has nothing in it, naming the next thing the user should do.
        private static VisualElement MakeEmptyState(string message)
        {
            var holder = new VisualElement
            {
                style =
                {
                    minHeight = MinListHeight,
                    alignItems = Align.Center,
                    justifyContent = Justify.Center,
                    paddingLeft = 12,
                    paddingRight = 12
                }
            };
            // The stock label color at full strength, so the message reads on both themes and is never mistaken for a disabled control.
            holder.Add(new Label(message)
            {
                style =
                {
                    unityTextAlign = TextAnchor.MiddleCenter,
                    whiteSpace = WhiteSpace.Normal
                }
            });
            return holder;
        }

        // Delete the selected row on the platform delete key.
        // Both Delete and Backspace are accepted with no modifier, which covers Windows Del, macOS Fn+Delete and macOS Cmd+Backspace in one path.
        internal static void AddDeleteKey(ListView list, Action<int> onDelete)
        {
            list.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode != KeyCode.Delete && evt.keyCode != KeyCode.Backspace)
                    return;

                // A keystroke bubbling out of a text field inside a row is text editing, not a row delete.
                if (evt.target is VisualElement element && element.GetFirstAncestorOfType<TextField>() != null)
                    return;

                var index = list.selectedIndex;
                if (index < 0)
                    return;

                evt.StopPropagation();
                onDelete(index);
            });
        }

        // Attach the row context menu, which offers the same actions as the keyboard.
        // Duplicate is offered only where duplicating means something, which is the entry list; a component type and a property can each appear only once.
        internal static void AddRowMenu(ListView list, Action<int> onDelete, bool includeDuplicate, Action<int> onDuplicate = null)
        {
            list.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                var index = IndexUnderPointer(list, evt.mousePosition);
                if (index < 0)
                    return;

                list.selectedIndex = index;

                if (includeDuplicate && onDuplicate != null)
                    evt.menu.AppendAction(L10n.Tr("Duplicate"), _ => onDuplicate(index));

                evt.menu.AppendAction(L10n.Tr("Delete"), _ => onDelete(index));
            }));
        }

        // The row index under a pointer position, or -1 when the pointer is past the last row.
        // The scroll offset matters because the pointer position is relative to the list, not to its scrolled content.
        private static int IndexUnderPointer(ListView list, Vector2 position)
        {
            var count = list.itemsSource?.Count ?? 0;
            if (count == 0)
                return -1;

            var scroll = list.Q<ScrollView>();
            var offset = scroll != null ? scroll.scrollOffset.y : 0f;
            var index = Mathf.FloorToInt((list.WorldToLocal(position).y + offset) / RowHeight);
            return index >= 0 && index < count ? index : -1;
        }

        // Commit pending edits and let every open inspector know, so a component's Custom Properties section refreshes without a reselect.
        private void Apply()
        {
            m_SerializedObject.ApplyModifiedProperties();
            PhysicsCustomProperties.RaiseChanged();
        }

        // The index of a stored component type entry by full type name, or -1 when it is not configured.
        private static int IndexOfType(SerializedProperty typesProp, string typeName)
        {
            if (string.IsNullOrEmpty(typeName))
                return -1;

            for (var i = 0; i < typesProp.arraySize; i++)
                if (typesProp.GetArrayElementAtIndex(i).FindPropertyRelative(nameof(PhysicsCustomProperties.TypeEntry.typeName)).stringValue == typeName)
                    return i;

            return -1;
        }

        // The Type behind the selected component row, or null when the row names a type the project no longer has.
        private Type ResolveSelectedType()
        {
            if (string.IsNullOrEmpty(m_SelectedTypeName))
                return null;

            foreach (var type in PhysicsDefinitionCatalog.FamilyTypes())
                if (type.FullName == m_SelectedTypeName)
                    return type;

            foreach (var type in PhysicsDefinitionCatalog.EligibleComponentTypes())
                if (type.FullName == m_SelectedTypeName)
                    return type;

            return null;
        }

        #endregion

        #region Internal

        // One row of the component column: everything needed to draw it, resolved once per rebuild.
        private readonly struct ComponentRow
        {
            public readonly string typeName;
            public readonly Type type;
            public readonly string label;
            public readonly string suffix;
            public readonly string tooltip;
            public readonly Texture icon;

            private ComponentRow(string typeName, Type type, string label, string suffix, string tooltip, Texture icon)
            {
                this.typeName = typeName;
                this.type = type;
                this.label = label;
                this.suffix = suffix;
                this.tooltip = tooltip;
                this.icon = icon;
            }

            // A row for a live type: a family shows the shared group glyph and says in its tooltip that it fans out, a concrete type shows its own icon.
            // The fan-out note is a tooltip rather than visible text, since at a typical column width it would always be cut off.
            public static ComponentRow ForType(Type type)
            {
                var isFamily = PhysicsDefinitionCatalog.IsFamily(type);
                var label = isFamily ? PhysicsDefinitionCatalog.FamilyLabel(type) : ObjectNames.NicifyVariableName(type.Name);
                var icon = isFamily ? PhysicsDefinitionCatalog.FamilyIcon() : EditorGUIUtility.ObjectContent(null, type).image;
                return new ComponentRow(type.FullName, type, label, string.Empty, isFamily ? FamilyTooltip(type) : string.Empty, icon);
            }

            // A row for a stored type name the project no longer has, kept visible so the user can remove it.
            // The tooltip carries the full type name, since a long namespace is cut short in a narrow column.
            public static ComponentRow ForMissing(string typeName) =>
                new(typeName, null, typeName, L10n.Tr("(missing)"), string.Format(L10n.Tr("{0} no longer exists in the project."), typeName), null);

            // The note on a family row saying it fans out to every concrete type in the family.
            private static string FamilyTooltip(Type type)
            {
                var noun = ObjectNames.NicifyVariableName(type.Name);
                if (noun.EndsWith(BaseSuffix, StringComparison.Ordinal))
                    noun = noun.Substring(0, noun.Length - BaseSuffix.Length);

                return string.Format(L10n.Tr("Applies to every {0}."), noun);
            }
        }

        private readonly VisualElement m_ComponentColumn;
        private readonly VisualElement m_PropertyColumn;
        private readonly Action m_OnSettingsChanged;
        private readonly Undo.UndoRedoCallback m_OnUndoRedo;
        private PhysicsCustomProperties m_Asset;
        private SerializedObject m_SerializedObject;

        // Which component row is selected, held by type name so the selection survives a rebuild that reorders or reallocates the rows.
        private string m_SelectedTypeName;

        // The property row to select on the next rebuild, set by a delete so the selection falls to the neighbouring row. Negative when nothing is pending.
        private int m_PendingPropertySelection = -1;

        // While set, every registered control (bars, lists, inherited rows, empty-state messages) renders disabled. See SetInert.
        private bool m_Inert;

        // The built-in plus-with-chevron toolbar icon, used by every add button in this UI.
        private const string AddIconName = "Toolbar Plus More";

        private const string IconName = "icon";
        private const string LabelName = "label";
        private const string SuffixName = "suffix";
        private const string BaseSuffix = " Base";

        // The stock class on a ListView row's drag handle, whose child bars are the ones being snapped.
        private const string ReorderHandleClassName = "unity-list-view__reorderable-handle";

        // The classes carrying the theme colors, defined in the shared table stylesheet.
        internal const string TableClassName = "physics-custom-properties__table";
        internal const string PaneClassName = "physics-custom-properties__pane";
        internal const string BarClassName = "physics-custom-properties__bar";
        internal const string DividerClassName = "physics-custom-properties__divider";

        // The names of the two add buttons, so each can be found in the built pane.
        internal const string AddComponentButtonName = "physics-custom-properties__add-component";
        internal const string AddPropertyButtonName = "physics-custom-properties__add-property";

        private const string TableStyleSheetPath = "Packages/com.unity.2d.physics/Editor/Shared/StyleSheets/PhysicsCustomPropertiesTable.uss";

        // Below this width the two columns stack, which is what makes the pane usable in an inspector.
        private const float StackedWidthThreshold = 460f;

        // How the two columns divide the width when side by side.
        // Weighted left of centre so the divider lands under the gap between an entry's name and its asset above, and the two read as one line down the page.
        internal const float ComponentShare = 41f;
        internal const float PropertyShare = 59f;

        private const float BarHeight = 22f;

        // The gap left around the bar's add button, so it does not sit flush against the table border or the bar's edges.
        private const float BarButtonInset = 2f;

        // The stock reorder handle reserves 16px plus a 6px top padding for its bars, so a shorter row squeezes it and the 1px bars round unevenly.
        // This matches the entry list's rows, keeping the grippers identical across all three lists.
        private const float RowHeight = 24f;

        // The floor leaves room for a two-line empty-state message; the ceiling keeps the bar and its add button on screen however many rows there are.
        private const float MinListHeight = 110f;
        private const int MaxListRows = 12;

        #endregion
    }
}
