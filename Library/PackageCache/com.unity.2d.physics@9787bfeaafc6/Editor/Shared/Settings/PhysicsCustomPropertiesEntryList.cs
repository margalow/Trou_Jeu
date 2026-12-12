using System;
using System.Collections.Generic;

using UnityEditor;
using UnityEditor.Search;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

using ObjectField = UnityEditor.UIElements.ObjectField;

namespace Unity.U2D.Physics.Editor
{
    // The list of PhysicsCustomProperties assets the project keeps on hand, one of which is live.
    // Lives only on the Package settings page: the asset's own inspector is already looking at a single asset and has no use for it.
    internal sealed class PhysicsCustomPropertiesEntryList : VisualElement
    {
        // onLiveChanged runs whenever the live asset changes, so the host can repoint the pane below at it.
        public PhysicsCustomPropertiesEntryList(Action onLiveChanged)
        {
            m_OnLiveChanged = onLiveChanged;
            PhysicsCustomPropertiesPane.ApplyTableStyle(this);
            AddToClassList(PhysicsCustomPropertiesPane.TableClassName);
            AddToClassList(PhysicsCustomPropertiesPane.PaneClassName);

            // An undo restores an asset's name without telling the list, so the rows are rebuilt to re-read it.
            // Deferred, since the undo is still being applied when the notification arrives.
            m_OnUndoRedo = () => schedule.Execute(Rebuild);

            // Deleting a listed asset in the Project window leaves the entry behind with nothing in it, so the list drops those entries as soon as the project changes.
            m_OnProjectChanged = () =>
            {
                if (PhysicsPackageEditorSettings2D.instance.PruneMissingItems())
                {
                    Rebuild();
                    m_OnLiveChanged?.Invoke();
                }
            };

            RegisterCallback<AttachToPanelEvent>(_ =>
            {
                Undo.undoRedoPerformed += m_OnUndoRedo;
                EditorApplication.projectChanged += m_OnProjectChanged;
            });

            RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                Undo.undoRedoPerformed -= m_OnUndoRedo;
                EditorApplication.projectChanged -= m_OnProjectChanged;
            });

            Rebuild();
        }

        // Rebuild the bar and the rows from the settings.
        public void Rebuild()
        {
            Clear();

            var settings = PhysicsPackageEditorSettings2D.instance;

            // Catches an asset deleted while this page was closed, where no project-changed notification reached the list.
            settings.PruneMissingItems();

            var bar = MakeBar();
            Add(bar);

            m_Rows = new List<PhysicsCustomProperties>(settings.items);
            if (m_Rows.Count == 0)
            {
                // With no rows below it, the bar's divider would sit against this element's own bottom border and read as a double line.
                bar.style.borderBottomWidth = 0;
                return;
            }

            var list = new ListView
            {
                showBoundCollectionSize = false,
                showBorder = false,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                selectionType = SelectionType.Single,
                reorderable = true,
                reorderMode = ListViewReorderMode.Animated,
                fixedItemHeight = RowHeight,
                virtualizationMethod = CollectionVirtualizationMethod.FixedHeight,
                itemsSource = m_Rows
            };

            // ListView turns delegatesFocus on for itself, which sends a click anywhere in a row to the list rather than to the control under the pointer.
            // These rows hold real controls, so the click has to reach them.
            list.delegatesFocus = false;

            // Exactly as tall as its rows, up to the scroll ceiling: this list has no empty state, so it never needs a floor beyond its content.
            PhysicsCustomPropertiesPane.SnapReorderHandles(list);
            list.style.height = Mathf.Min(m_Rows.Count * RowHeight, MaxListRows * RowHeight);

            list.makeItem = MakeRow;
            list.bindItem = BindRow;

            // The ListView reorders its own source list, so the settings just need the same move applied.
            list.itemIndexChanged += (from, to) =>
            {
                settings.MoveItem(from, to);
                m_OnLiveChanged?.Invoke();
            };

            // Selecting a row makes it the live one, so clicking anywhere on an entry does what clicking its radio does.
            // The radio is left clickable and keeps showing which entry is live; selecting is just the second way to get there.
            list.selectionChanged += _ =>
            {
                var index = list.selectedIndex;
                if (index < 0 || index >= m_Rows.Count || m_Rows[index] == null || m_Rows[index] == settings.liveAsset)
                    return;

                settings.SetLiveAsset(m_Rows[index]);

                // Re-bind the rows rather than rebuild the list, which would throw away the selection the user just made.
                list.RefreshItems();
                m_OnLiveChanged?.Invoke();
            };

            PhysicsCustomPropertiesPane.AddRowMenu(list, RemoveEntryAt, includeDuplicate: true, DuplicateAt);
            PhysicsCustomPropertiesPane.AddDeleteKey(list, RemoveEntryAt);

            Add(list);
            m_List = list;
        }

        #region Rows

        // One row: the live radio, a "Name" label with its editable field, and a disabled object field.
        // The name takes the smaller share of the row's width, since it titles a foldout in an inspector and a long one reads badly there.
        private VisualElement MakeRow()
        {
            var row = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center
                }
            };

            var radio = new RadioButton
            {
                name = RadioName,
                tooltip = L10n.Tr("Make this the live custom properties."),
                style =
                {
                    marginLeft = 2,
                    marginRight = 2,
                    flexShrink = 0
                }
            };

            // The row's asset is stashed on the control by the bind step, so the callback survives rows being recycled as the list scrolls.
            // Only a switch to true acts: clearing a radio happens when another row takes over and needs no work of its own.
            radio.RegisterValueChangedCallback(evt =>
            {
                if (!evt.newValue || radio.userData is not PhysicsCustomProperties asset)
                    return;

                PhysicsPackageEditorSettings2D.instance.SetLiveAsset(asset);
                Rebuild();
                m_OnLiveChanged?.Invoke();
            });
            row.Add(radio);

            row.Add(new Label(L10n.Tr("Name"))
            {
                style =
                {
                    marginLeft = 2,
                    marginRight = 6,
                    flexShrink = 0
                }
            });

            // The length cap keeps a name short enough to title a foldout in an inspector; the right margin is the gap to the asset field beside it.
            // Every control sits directly in the row, so each one's own minimum width is honored and a narrow row squeezes the asset field rather than overlapping it.
            var nameField = new TextField
            {
                name = NameName,
                isDelayed = true,
                maxLength = MaxNameLength,
                tooltip = L10n.Tr("An optional name for this asset. Left empty, the component's section is titled Custom Properties."),
                style =
                {
                    flexGrow = NameShare,
                    flexBasis = 0,
                    minWidth = 60,
                    marginLeft = 0,
                    marginRight = RowSplitGap
                }
            };

            // Driven by hand rather than bound to the asset's property.
            // A binding re-applies the value a frame or two after the row appears, which takes focus off a field we have just put into edit for a freshly created asset.
            // The write still goes through SerializedProperty, so renaming stays undoable.
            // The row's asset is stashed on the control by the bind step, so the callback survives rows being recycled as the list scrolls.
            nameField.RegisterValueChangedCallback(evt =>
            {
                if (nameField.userData is not PhysicsCustomProperties asset)
                    return;

                var serializedObject = new SerializedObject(asset);
                serializedObject.FindProperty(nameof(PhysicsCustomProperties.m_DisplayName)).stringValue = evt.newValue;
                serializedObject.ApplyModifiedProperties();
                PhysicsCustomProperties.RaiseChanged();
            });
            row.Add(nameField);

            // Disabled on purpose: the only way to point an entry at an existing asset is the Add Existing menu option, which can reject duplicates.
            // It stays as an object field rather than a label because double-clicking it still reveals the asset in the project.
            // A negative right margin cancels the row container's own right padding, so the field's edge meets the table border rather than stopping short of it.
            // It can shrink to nothing, so in a narrow row it gives up its space before the editable name does.
            var assetField = new ObjectField
            {
                name = AssetName,
                objectType = typeof(PhysicsCustomProperties),
                style =
                {
                    flexGrow = AssetShare,
                    flexBasis = 0,
                    minWidth = 0,
                    marginLeft = 0,
                    marginRight = 2
                }
            };
            assetField.SetEnabled(false);

            // The picker button is hidden, since a disabled field can never open it.
            // Double-clicking the field still reveals the asset, which is the only reason it is a field rather than a label.
            var picker = assetField.Q<VisualElement>(className: ObjectField.selectorUssClassName);
            if (picker != null)
                picker.style.display = DisplayStyle.None;

            row.Add(assetField);

            return row;
        }

        private void BindRow(VisualElement element, int index)
        {
            var asset = m_Rows[index];
            var settings = PhysicsPackageEditorSettings2D.instance;

            var radio = element.Q<RadioButton>(RadioName);
            radio.SetValueWithoutNotify(asset != null && asset == settings.liveAsset);
            radio.userData = asset;

            var nameField = element.Q<TextField>(NameName);
            var assetField = element.Q<ObjectField>(AssetName);
            assetField.SetValueWithoutNotify(asset);

            nameField.userData = asset;

            if (asset == null)
            {
                // The asset was deleted from the project; the row stays so the user can remove it.
                nameField.SetValueWithoutNotify(string.Empty);
                nameField.SetEnabled(false);
                element.tooltip = L10n.Tr("This asset has been deleted from the project. Remove the entry, or restore the asset.");
                return;
            }

            nameField.SetEnabled(true);
            element.tooltip = string.Empty;
            nameField.SetValueWithoutNotify(asset.Name ?? string.Empty);
        }

        // The bar above the rows: the add button, then the title.
        private VisualElement MakeBar()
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
            bar.AddToClassList(PhysicsCustomPropertiesPane.BarClassName);

            var button = new Button
            {
                tooltip = L10n.Tr("Add custom properties."),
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
            // Not focusable: clicking it only opens the menu, so it has no state worth keeping focus for, and a focus ring left behind on the bar reads as a selection.
            button.focusable = false;
            button.clicked += () => ShowAddMenu(button);
            bar.Add(button);

            bar.Add(new Label(L10n.Tr("Properties"))
            {
                style =
                {
                    marginLeft = 6,
                    opacity = 0.8f
                }
            });

            return bar;
        }

        #endregion

        #region Actions

        // The add menu: create a brand new asset, or list one that already exists in the project.
        private void ShowAddMenu(VisualElement anchor)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(L10n.Tr("Add New Custom Properties")), false, AddNew);
            menu.AddItem(new GUIContent(L10n.Tr("Add Existing Custom Properties")), false, AddExisting);
            menu.DropDown(anchor.worldBound);
        }

        // Create an asset through the standard save dialog and list it.
        // Cancelling the dialog leaves the list untouched.
        private void AddNew()
        {
            var created = ScriptableObject.CreateInstance<PhysicsCustomProperties>();
            if (!PhysicsAssetCreation.SaveNewAsset(created, nameof(PhysicsCustomProperties)))
                return;

            // The file name seeds the display name, so a new asset arrives already named rather than blank.
            created.m_DisplayName = UniqueDisplayName(created.name);
            EditorUtility.SetDirty(created);

            PhysicsPackageEditorSettings2D.instance.AddItem(created);
            Rebuild();
            m_OnLiveChanged?.Invoke();
        }

        // Pick an existing asset through the search picker.
        // The filter rejects anything already listed and anything outside the Assets folder, so duplicates and package-shipped assets never appear.
        private void AddExisting()
        {
            var settings = PhysicsPackageEditorSettings2D.instance;
            var listed = new HashSet<PhysicsCustomProperties>(settings.items);

            var context = SearchService.CreateContext(AssetSearchProvider, SearchQuery);
            SearchService.ShowPicker(
                context,
                (item, canceled) =>
                {
                    var picked = canceled ? null : item?.ToObject<PhysicsCustomProperties>();
                    if (picked == null)
                        return;

                    settings.AddItem(picked);
                    Rebuild();
                    m_OnLiveChanged?.Invoke();
                },
                filterHandler: item =>
                {
                    var candidate = item?.ToObject<PhysicsCustomProperties>();
                    if (candidate == null || listed.Contains(candidate))
                        return false;

                    var path = AssetDatabase.GetAssetPath(candidate);
                    return !string.IsNullOrEmpty(path) && path.StartsWith(AssetsFolderPrefix, StringComparison.Ordinal);
                },
                title: L10n.Tr("Custom Properties"));
        }

        // Create a copy of a listed asset through the standard save dialog and list that.
        private void DuplicateAt(int index)
        {
            if (index < 0 || index >= m_Rows.Count || m_Rows[index] == null)
                return;

            var source = m_Rows[index];
            var copy = UnityEngine.Object.Instantiate(source);
            copy.m_DisplayName = UniqueDisplayName(string.IsNullOrEmpty(source.Name) ? source.name : source.Name);

            if (!PhysicsAssetCreation.SaveNewAsset(copy, source.name))
                return;

            PhysicsPackageEditorSettings2D.instance.AddItem(copy);
            Rebuild();
            m_OnLiveChanged?.Invoke();
        }

        // A display name no listed entry is already using, numbered the way the editor numbers a duplicate anywhere else.
        // The file name on disk is unique already, but a display name can be edited by hand, so the two can still land on the same text.
        private string UniqueDisplayName(string preferred)
        {
            var existing = new List<string>();

            foreach (var row in m_Rows)
                if (row != null)
                    existing.Add(string.IsNullOrEmpty(row.Name) ? row.name : row.Name);

            return ObjectNames.GetUniqueName(existing.ToArray(), preferred);
        }

        // Remove a row after confirming, since the entry list has no undo of its own.
        // The asset itself is never deleted; only the entry goes.
        private void RemoveEntryAt(int index)
        {
            if (index < 0 || index >= m_Rows.Count)
                return;

            var asset = m_Rows[index];
            var label = asset == null ? L10n.Tr("this entry") : $"'{(string.IsNullOrEmpty(asset.Name) ? asset.name : asset.Name)}'";
            if (!EditorUtility.DisplayDialog(
                    L10n.Tr("Remove Custom Properties"),
                    string.Format(L10n.Tr("Remove {0} from the list?\n\nThe asset itself is not deleted, and can be added again with Add Existing."), label),
                    L10n.Tr("Remove"),
                    L10n.Tr("Cancel")))
                return;

            PhysicsPackageEditorSettings2D.instance.RemoveItemAt(index);
            Rebuild();
            m_OnLiveChanged?.Invoke();
        }

        #endregion

        #region Internal

        private readonly Action m_OnLiveChanged;
        private readonly Undo.UndoRedoCallback m_OnUndoRedo;
        private readonly Action m_OnProjectChanged;
        private List<PhysicsCustomProperties> m_Rows = new();
        private ListView m_List;

        private const string RadioName = "live";
        private const string NameName = "name";
        private const string AssetName = "asset";

        // The built-in plus-with-chevron toolbar icon, the same one the component and property bars use.
        private const string AddIconName = "Toolbar Plus More";

        // The search picker is scoped to project assets of this type; the filter narrows it further.
        private const string AssetSearchProvider = "asset";
        private const string SearchQuery = "t:" + nameof(PhysicsCustomProperties);
        private const string AssetsFolderPrefix = "Assets/";

        private const float BarHeight = 22f;

        // The gap left around the bar's add button, so it does not sit flush against the table border or the bar's edges.
        private const float BarButtonInset = 2f;

        // Taller than the plain-label rows in the pane below: these rows carry real controls (a radio, a text field, an object field) that need breathing room.
        private const float RowHeight = 24f;

        // The same scroll ceiling the component and property lists use, so the bar and its add button stay on screen however many rows there are.
        private const int MaxListRows = 12;

        // The gap left between the name field and the asset field.
        private const float RowSplitGap = 9f;

        // How the row's width, after the radio and the Name label, is divided between the name and the asset, weighted towards the asset since a name is meant to stay short.
        private const float NameShare = 40f;
        private const float AssetShare = 60f;

        // The cap on a name's length, which discourages a name too long to title a foldout in an inspector.
        private const int MaxNameLength = 50;

        #endregion
    }
}
