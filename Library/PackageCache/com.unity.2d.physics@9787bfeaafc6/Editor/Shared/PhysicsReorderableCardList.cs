using System;
using System.Collections.Generic;
using System.Linq;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Shared shell for the reorderable card lists that edit an array property within a serialized object.
    // Both the contour-group list and the composite-layer list are a ListView of expandable cards, reordered by a drag grip.
    // This base owns the list, the empty-state panel, the open-card set, drag-reorder remap, and the add/duplicate/delete mutations.
    // It also owns the card shell (border, header bar, chevron, #N index, expand-on-click, and the right-click Duplicate/Delete menu).
    // Any number of cards may be open at once, including none; each header click toggles its own card independently.
    // A subclass supplies only what differs: the array field name, the labels, the header extras, the header refresh, the body, and the new-item seed.
    // All edits go through SerializedProperty array operations, so undo and the live rebuild work the same for assets and components.
    // The owning object's OnValidate fires on ApplyModifiedProperties in both cases.
    internal abstract partial class PhysicsReorderableCardList
    {
        // Read-only keeps the list navigable (expand, scroll) while removing every mutation: reorder, add, duplicate, delete.
        // The subclass reads readOnly to disable its own mutating controls (winding toggles, body editors).
        protected PhysicsReorderableCardList(SerializedProperty property, bool readOnly = false)
        {
            m_SerializedObject = property.serializedObject;
            m_PropertyPath = property.propertyPath;
            this.readOnly = readOnly;
            root = Build();
        }

        // Whether this list was built read-only (see the constructor).
        protected bool readOnly { get; }

        // The card header bar background, per theme, with an expanded (highlighted) variant.
        private static readonly Color HeaderBarBackgroundDark = new(0.22f, 0.22f, 0.22f);
        private static readonly Color HeaderBarBackgroundLight = new(0.86f, 0.86f, 0.86f);
        private static readonly Color HeaderBarExpandedBackgroundDark = new(0.17f, 0.30f, 0.42f);
        private static readonly Color HeaderBarExpandedBackgroundLight = new(0.80f, 0.88f, 0.96f);

        // The expanded card's border, a muted take on the editor's selection blue so the card being edited stands out from the rest.
        private static readonly Color ExpandedCardBorderDark = new(0.28f, 0.55f, 0.83f);
        private static readonly Color ExpandedCardBorderLight = new(0.26f, 0.51f, 0.86f);

        // The uniform gap between header elements, matching Unity's component title bar spacing.
        protected const float HeaderGap = 4f;

        // The drag-grip gutter width measured from a laid-out card, shared by every list; zero or negative means not yet measured.
        // The fallback approximates the default theme's gutter for a list that has never had a card to measure.
        [AutoStaticsCleanup] private static float s_MeasuredGutterIndent = -1f;
        private const float FallbackGutterIndent = 24f;

        // Per-card mutable state held on the card's userData, so a recycled card's handlers act on the item it is currently bound to.
        // A subclass extends this with its own header controls (winding toggle, enable checkbox, warning icon) via CreateCardData.
        protected class CardData
        {
            public int currentIndex = -1;
            public VisualElement card;
            public VisualElement headerBar;
            public Label chevron;
            public Label indexLabel;
            public VisualElement content;
        }

        public VisualElement root { get; }

        protected SerializedObject serializedObject => m_SerializedObject;

        // The open cards' item indices, in the order they were opened (last is the most recent); empty when every card is collapsed.
        protected IReadOnlyList<int> openIndices => m_OpenIndices;

        // Whether the card at the item index is currently open.
        protected bool IsOpen(int index) => m_OpenIndices.Contains(index);

        #region Hooks a subclass fills in

        // The array field name within the base property (e.g. ContourGroupGeometry.ContoursFieldName).
        protected abstract string itemsFieldName { get; }

        // Text for the default single "Add ..." button.
        protected abstract string addButtonText { get; }

        // The guidance line shown in the empty-state panel when the list has no items.
        protected abstract string emptyStateText { get; }

        // Seed a freshly inserted array element with a sensible default.
        protected abstract void SeedNewItem(SerializedProperty element);

        // Refresh the persistent header controls (winding, enable checkbox, warning icon) for the item the card currently shows.
        protected abstract void RefreshHeader(CardData data);

        // Build the expanded body into data.content for the item at data.currentIndex; the subclass binds it.
        protected abstract void BuildBody(CardData data);

        // Create the subclass card-data, carrying any extra header control references.
        protected virtual CardData CreateCardData() => new();

        // Add header controls right after the chevron, e.g. the composite kind icon and enable checkbox.
        protected virtual void AddHeaderPrefixExtras(VisualElement headerBar, CardData data) { }

        // Add header controls to the left group (between the prefix extras and the flexible spacer), e.g. the composite layer name.
        protected virtual void AddLeftHeaderExtras(VisualElement headerBar, CardData data) { }

        // Add header controls to the right group (between the spacer and the right-edge #N index), e.g. the winding toggle and warning icon.
        protected virtual void AddRightHeaderExtras(VisualElement headerBar, CardData data) { }

        // A secondary structure hash beyond the item count (e.g. total vertices), so an external in-place edit is detected and rebuilt.
        protected virtual int ItemsStructureHash(SerializedProperty itemsProp) => 0;

        // Whether the item at index may be duplicated; the card menu's Duplicate item is disabled when false.
        // Default true; composite overrides it to forbid duplicating a Pose layer, whose pose belongs to exactly one layer, so a duplicate would always be invalid.
        protected virtual bool CanCloneItem(int index) => true;

        // The "add" row beneath the list, also built a second time inside the empty-state panel.
        // The default is a single full-width button using addButtonText/SeedNewItem.
        // Composite overrides this with several kind-specific buttons instead, each seeding its own layer kind.
        protected virtual VisualElement BuildAddControls()
        {
            var addBtn = new Button(OnAdd)
            {
                text = addButtonText,

                // Not focusable, like every button in these lists: a click would otherwise leave the theme's focus ring behind.
                focusable = false,
                style =
                {
                    flexGrow = 1,
                    marginTop = 6
                }
            };
            return addBtn;
        }

        // The content shown instead of the list while it has no items: the subclass's guidance line above the same add controls.
        // No border of its own; the hosting panel already draws one, so this is just centered text and buttons inside it.
        // Only built for an editable list; a read-only empty list simply shows nothing, since its guidance would invite an edit that cannot happen here.
        private VisualElement BuildEmptyState()
        {
            var panel = new VisualElement
            {
                style =
                {
                    paddingTop = 6,
                    paddingBottom = 4,
                    display = DisplayStyle.None
                }
            };

            var guidance = new Label(emptyStateText)
            {
                style =
                {
                    unityTextAlign = TextAnchor.MiddleCenter,
                    whiteSpace = WhiteSpace.Normal,
                    marginBottom = 2
                }
            };
            panel.Add(guidance);
            panel.Add(BuildAddControls());

            return panel;
        }

        // Called whenever the set of open cards changes for any reason (click, add, clone, delete, or reorder), so a subclass can persist it.
        // A RestoreOpen call never comes through here: restoring an already-persisted state must not write it back or mark an untouched record as touched.
        protected virtual void OnOpenChanged() { }

        // Called when the user's own interaction opened or closed a card: a header click, or an add/clone making the new item the sole open card (opening it, collapsing the rest).
        // Restores, reorders and deletes never come through here, so a subclass can treat these as deliberate acts (the scene selection sync does).
        protected virtual void OnCardOpenedByUser(int index) { }

        protected virtual void OnCardClosedByUser(int index) { }

        #endregion

        #region Shared property access

        // The base property (re-resolved through the SerializedObject so it stays valid across structural edits and undo).
        // Can return null for one frame after a delete/reorder, before Unity detaches the old bound elements.
        // A queued TrackSerializedObjectValue callback on a not-yet-detached element can still fire in that window.
        // Callers must tolerate a null baseProperty.
        protected SerializedProperty baseProperty => m_SerializedObject.FindProperty(m_PropertyPath);

        // The array property within the base; null when baseProperty is (see its comment).
        // Every caller treats a null items as "nothing to do yet".
        protected SerializedProperty items => baseProperty?.FindPropertyRelative(itemsFieldName);

        #endregion

        #region Build

        private VisualElement Build()
        {
            var container = new VisualElement
            {
                style =
                {
                    marginTop = 4
                }
            };

            // Animated reorder injects the drag grip and restricts drag to it, so the header controls still receive their own clicks.
            // DynamicHeight re-measures a card when its body expands or collapses; itemsSource is a sequential int list, one index per item.
            m_List = new ListView
            {
                reorderable = !readOnly,
                reorderMode = ListViewReorderMode.Animated,
                virtualizationMethod = CollectionVirtualizationMethod.DynamicHeight,
                selectionType = SelectionType.None,
                showBorder = false,
                showAlternatingRowBackgrounds = AlternatingRowBackground.None,
                makeItem = MakeCardItem,
                bindItem = BindCard,
                itemsSource = new List<int>(),
                // Suppress the built-in "List is empty" placeholder; an empty card list needs no filler text.
                makeNoneElement = () => new VisualElement(),
                style =
                {
                    flexGrow = 1
                }
            };
            m_List.itemIndexChanged += OnReordered;
            PhysicsComponentEditor.ApplyCardListStyle(m_List);
            container.Add(m_List);

            if (!readOnly)
            {
                // The add controls sit under the populated list; the empty-state panel replaces list and controls when there is nothing to show.
                m_AddControls = BuildAddControls();
                container.Add(m_AddControls);

                m_EmptyState = BuildEmptyState();
                container.Add(m_EmptyState);

                // Both align to the cards' left edge, past the drag-grip gutter, rather than the container's.
                ApplyGutterIndent();
            }

            // External changes (Reset, undo/redo, script) bypass this drawer, so the list can show stale structure until a reselect rebinds it.
            // Rebuild when STRUCTURE (count or the subclass hash) no longer matches; pure value edits ride the bound fields and the per-card tracker.
            container.TrackSerializedObjectValue(m_SerializedObject, _ => SyncToExternalChange());

            RebuildList();
            return container;
        }

        #endregion

        #region Structure tracking

        // Rebuild only on an external structural change (count or the subclass hash); this drawer's own edits re-record and skip it.
        private void SyncToExternalChange()
        {
            var itemsProp = items;
            if (itemsProp == null)
                return;

            if (itemsProp.arraySize == m_DisplayedCount && ItemsStructureHash(itemsProp) == m_DisplayedExtra)
                return;

            // An external change is usually a vertex edit inside one item, so open cards stay open rather than dropping out of whatever is being edited in the scene.
            // Indices past the new end are dropped, since the change may have removed items.
            if (m_OpenIndices.RemoveAll(index => index >= itemsProp.arraySize) > 0)
                OnOpenChanged();

            RebuildList();
        }

        // Record the structure currently shown so the next external change is detected against it.
        // A subclass passes this as the onChanged callback to its body editor, so an internal add/delete does not trigger a redundant rebuild.
        protected void RecordStructure()
        {
            var itemsProp = items;
            m_DisplayedCount = itemsProp?.arraySize ?? 0;
            m_DisplayedExtra = itemsProp == null ? 0 : ItemsStructureHash(itemsProp);
        }

        // Fires after a genuine structural mutation made through THIS list (add/clone/delete/reorder, or a body edit that calls NotifyStructureChanged).
        // Not fired by RecordStructure's other uses (initial build, external-change resync).
        // A subclass overrides this to relay the change to a further-outer list that embeds this one (e.g. a contour group inside a composite layer).
        protected virtual void OnStructureChanged() { }

        // Convenience for a body editor's onChanged callback: records this list's own structure, then relays the change outward.
        protected void NotifyStructureChanged()
        {
            RecordStructure();
            OnStructureChanged();
        }

        private void RebuildList()
        {
            if (m_List == null)
                return;

            var itemsProp = items;
            if (itemsProp == null)
                return;

            // An empty list shows the empty-state panel in place of the list and its add controls (read-only lists have neither and show nothing).
            var empty = itemsProp.arraySize == 0;
            m_List.style.display = empty ? DisplayStyle.None : DisplayStyle.Flex;
            if (m_AddControls != null)
                m_AddControls.style.display = empty ? DisplayStyle.None : DisplayStyle.Flex;
            if (m_EmptyState != null)
                m_EmptyState.style.display = empty ? DisplayStyle.Flex : DisplayStyle.None;

            m_List.itemsSource = Enumerable.Range(0, itemsProp.arraySize).ToList();
            m_List.RefreshItems();

            RecordStructure();
        }

        #endregion

        #region Card (ListView makeItem / bindItem)

        // Builds the card shell once; the ListView recycles it and BindCard rebinds it to the current item.
        // The header persists (chevron, #N index, the subclass extras, the right-click menu); the body is built lazily on expand.
        // The drag grip is injected to the left by the ListView's Animated reorder mode.
        private VisualElement MakeCardItem()
        {
            var isDark = EditorGUIUtility.isProSkin;
            var data = CreateCardData();

            var card = new VisualElement
            {
                style =
                {
                    marginBottom = 1,
                    overflow = Overflow.Hidden
                },
                userData = data
            };
            PhysicsComponentEditor.ApplyCardBorder(card);
            data.card = card;

            var headerBar = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center,
                    paddingTop = 3,
                    paddingBottom = 3,
                    paddingLeft = 6,
                    paddingRight = 6,
                    backgroundColor = new StyleColor(isDark ? HeaderBarBackgroundDark : HeaderBarBackgroundLight)
                }
            };
            data.headerBar = headerBar;

            // Header spacing follows Unity's component title bar: every element sizes to its content and carries the same 4px gap to the next.
            data.chevron = new Label("▶")
            {
                style =
                {
                    fontSize = 10,
                    marginRight = HeaderGap
                }
            };
            headerBar.Add(data.chevron);

            AddHeaderPrefixExtras(headerBar, data);

            AddLeftHeaderExtras(headerBar, data);

            // A flexible spacer pushes the right-side controls (the subclass extras) to the right edge.
            headerBar.Add(new VisualElement
            {
                style =
                {
                    flexGrow = 1
                }
            });

            AddRightHeaderExtras(headerBar, data);

            // The compact "#N" index sits at the header's right edge, so the left side reads exactly like Unity's component title bar.
            // It matches the vertex index style, reflects processing order, and renumbers on reorder.
            data.indexLabel = new Label
            {
                style =
                {
                    fontSize = 11,
                    color = new StyleColor(ContourGeometryInspector.IndexLabelColor)
                }
            };
            headerBar.Add(data.indexLabel);

            // Duplicate and Delete live in the header's right-click menu, matching how the rest of the editor removes list items.
            // The actions read the card's live index at click time, so a recycled card acts on the item it currently shows.
            if (!readOnly)
            {
                headerBar.AddManipulator(new ContextualMenuManipulator(evt =>
                {
                    if (data.currentIndex < 0)
                        return;

                    evt.menu.AppendAction(L10n.Tr("Duplicate"), _ => OnClone(data.currentIndex),
                        CanCloneItem(data.currentIndex) ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
                    evt.menu.AppendAction(L10n.Tr("Delete"), _ => OnDelete(data.currentIndex));
                }));
            }

            card.Add(headerBar);

            // The body is built on expand and cleared on collapse, so collapsed cards hold no body (and its trackers tear down).
            data.content = new VisualElement
            {
                style =
                {
                    display = DisplayStyle.None
                }
            };
            card.Add(data.content);

            // Toggle expand/collapse on a header click (the subclass extras and buttons stop propagation, so they do not also toggle).
            // Each card toggles independently; the other open cards are untouched.
            headerBar.RegisterCallback<ClickEvent>(_ =>
            {
                if (data.currentIndex < 0)
                    return;
                ToggleOpen(data.currentIndex);
            });

            // Keep the header status live on an external value change for the item this card shows.
            // Registered once per pooled card (not per bind), reading the live index, so callbacks do not accumulate as the card is recycled.
            card.TrackSerializedObjectValue(m_SerializedObject, _ => RefreshHeaderIfBound(data));

            // A laid-out card is the ground truth for the drag-grip gutter width the add controls align to (see MeasureGutterIndent).
            card.RegisterCallback<GeometryChangedEvent>(_ => MeasureGutterIndent(card));

            return card;
        }

        // Measure the cards' left inset (the reorder grip gutter the ListView wraps each item in) from a laid-out card.
        // The value is cached across every list, since the gutter is a fixed piece of ListView styling, and lists that start
        // empty (no card to measure) use the cached value or a close fallback until a card exists somewhere.
        private void MeasureGutterIndent(VisualElement card)
        {
            if (m_List == null)
                return;

            var indent = card.worldBound.xMin - m_List.worldBound.xMin;
            if (indent <= 0f || float.IsNaN(indent) || Mathf.Approximately(indent, s_MeasuredGutterIndent))
                return;

            s_MeasuredGutterIndent = indent;
            ApplyGutterIndent();
        }

        // Align the add controls to the cards' left edge rather than the container's.
        // The empty-state panel is deliberately NOT indented: an empty list shows no drag grips, so there is no gutter to align with and the box spans symmetrically.
        private void ApplyGutterIndent()
        {
            var indent = s_MeasuredGutterIndent > 0f ? s_MeasuredGutterIndent : FallbackGutterIndent;
            if (m_AddControls != null)
                m_AddControls.style.marginLeft = indent;
        }

        private void BindCard(VisualElement card, int index)
        {
            var data = (CardData)card.userData;
            data.currentIndex = index;

            // Display indices are 1-based everywhere (layers, contours, vertices); the stored array order stays 0-based.
            data.indexLabel.text = $"#{index + 1}";
            RefreshHeaderIfBound(data);
            ApplyExpansion(data);
        }

        private void RefreshHeaderIfBound(CardData data)
        {
            var itemsProp = items;
            if (data.currentIndex < 0 || itemsProp == null || data.currentIndex >= itemsProp.arraySize)
                return;

            RefreshHeader(data);
        }

        // Toggle the card at index on a header click; every card opens and closes independently of the rest.
        // RefreshItems re-binds every currently visible card, so ApplyExpansion runs for the toggled card (and is a cheap no-op for the rest).
        private void ToggleOpen(int index)
        {
            var wasOpen = m_OpenIndices.Remove(index);
            if (!wasOpen)
                m_OpenIndices.Add(index);

            OnOpenChanged();
            if (wasOpen)
                OnCardClosedByUser(index);
            else
                OnCardOpenedByUser(index);

            m_List.RefreshItems();
        }

        // Open the card at index (a just-added or cloned item), counting as a user open like a header click.
        private void OpenAdded(int index)
        {
            if (m_OpenIndices.Contains(index))
                return;

            m_OpenIndices.Add(index);
            OnOpenChanged();
            OnCardOpenedByUser(index);
        }

        // Collapse every open card, counting each as a user close (the scene selection sync follows), so a just-added or cloned item becomes the sole open card.
        // Runs before a clone's insertion shifts indices, while the open indices still match the scene selection's.
        private void CollapseAllForAdd()
        {
            if (m_OpenIndices.Count == 0)
                return;

            var closed = m_OpenIndices.ToArray();
            m_OpenIndices.Clear();
            OnOpenChanged();

            foreach (var index in closed)
                OnCardClosedByUser(index);
        }

        // Replace the open set from persisted or externally-changed state, clamped to the current items.
        // Deliberately silent: no OnOpenChanged (the state is already persisted) and no user hooks (nobody clicked anything).
        protected void RestoreOpen(IEnumerable<int> indices)
        {
            var count = items?.arraySize ?? 0;
            m_OpenIndices.Clear();

            foreach (var index in indices)
            {
                if (index >= 0 && index < count && !m_OpenIndices.Contains(index))
                    m_OpenIndices.Add(index);
            }

            m_List?.RefreshItems();
        }

        // Show or hide the body for the card's current item; building the editor only while expanded keeps collapsed cards light.
        // An expanded card also gets the highlight treatment (selection-blue border and header tint), so the card being edited stands out.
        private void ApplyExpansion(CardData data)
        {
            var index = data.currentIndex;
            var expanded = index >= 0 && m_OpenIndices.Contains(index);
            data.chevron.text = expanded ? "▼" : "▶";
            data.content.style.display = expanded ? DisplayStyle.Flex : DisplayStyle.None;

            var isDark = EditorGUIUtility.isProSkin;
            var borderColor = new StyleColor(expanded
                ? isDark ? ExpandedCardBorderDark : ExpandedCardBorderLight
                : PhysicsComponentEditor.PanelBorderColor);
            data.card.style.borderTopColor = data.card.style.borderBottomColor =
                data.card.style.borderLeftColor = data.card.style.borderRightColor = borderColor;
            data.headerBar.style.backgroundColor = new StyleColor(expanded
                ? isDark ? HeaderBarExpandedBackgroundDark : HeaderBarExpandedBackgroundLight
                : isDark ? HeaderBarBackgroundDark : HeaderBarBackgroundLight);

            data.content.Clear();
            if (expanded)
                BuildBody(data);
        }

        #endregion

        #region Reorder

        // Drag-reorder: move the array element, then reset itemsSource to sequential and remap the open indices.
        private void OnReordered(int oldIndex, int newIndex)
        {
            items.MoveArrayElement(oldIndex, newIndex);
            m_SerializedObject.ApplyModifiedProperties();

            var remapped = false;
            for (var i = 0; i < m_OpenIndices.Count; i++)
            {
                var moved = RemapIndexForMove(m_OpenIndices[i], oldIndex, newIndex);
                remapped |= moved != m_OpenIndices[i];
                m_OpenIndices[i] = moved;
            }

            if (remapped)
                OnOpenChanged();

            m_List.itemsSource = Enumerable.Range(0, items.arraySize).ToList();
            m_List.RefreshItems();
            NotifyStructureChanged();
        }

        // Remap a single tracked index for a move from oldIndex to newIndex, the same shift MoveArrayElement applies to the array.
        // Returns -1 unchanged (no open card stays no open card).
        private static int RemapIndexForMove(int index, int oldIndex, int newIndex)
        {
            if (index < 0 || oldIndex == newIndex)
                return index;

            if (index == oldIndex)
                return newIndex;
            if (oldIndex < newIndex && index > oldIndex && index <= newIndex)
                return index - 1;
            if (oldIndex > newIndex && index >= newIndex && index < oldIndex)
                return index + 1;
            return index;
        }

        #endregion

        // Mutation actions all go through SerializedProperty + ApplyModifiedProperties (one undo step, fires OnValidate).
        #region Mutation actions

        private void OnAdd() => AddItem();

        // Appends a new item and seeds it, defaulting to SeedNewItem, or a subclass-supplied seed for a specific variant (e.g. a composite kind).
        protected void AddItem(Action<SerializedProperty> seed = null)
        {
            var itemsProp = items;
            var i = itemsProp.arraySize;
            itemsProp.InsertArrayElementAtIndex(i);
            (seed ?? SeedNewItem)(itemsProp.GetArrayElementAtIndex(i));
            m_SerializedObject.ApplyModifiedProperties();
            // The new item becomes the sole open card, so attention (and the scene selection) lands on what was just created.
            CollapseAllForAdd();
            OpenAdded(i);
            RebuildList();
            OnStructureChanged();
        }

        private void OnClone(int sourceIndex)
        {
            // The clone becomes the sole open card; collapse before the insertion shifts indices (see CollapseAllForAdd).
            CollapseAllForAdd();

            // InsertArrayElementAtIndex duplicates the element at sourceIndex, so the copy lands at sourceIndex + 1.
            items.InsertArrayElementAtIndex(sourceIndex);
            m_SerializedObject.ApplyModifiedProperties();

            OpenAdded(sourceIndex + 1);
            RebuildList();
            OnStructureChanged();
        }

        private void OnDelete(int index)
        {
            // Group any subclass edit made in reaction to the delete (e.g. turning a now-unused pose out of Composite Mode) with the delete itself, so one undo reverts both.
            var undoGroup = Undo.GetCurrentGroup();

            // Let a subclass react while the item's data is still present (see OnBeforeItemDelete).
            OnBeforeItemDelete(index);

            // The deleted card can't stay open; anything above it shifts down by one to track the same item.
            var changed = m_OpenIndices.Remove(index);

            for (var i = 0; i < m_OpenIndices.Count; i++)
            {
                if (m_OpenIndices[i] <= index)
                    continue;

                m_OpenIndices[i]--;
                changed = true;
            }

            if (changed)
                OnOpenChanged();

            items.DeleteArrayElementAtIndex(index);
            m_SerializedObject.ApplyModifiedProperties();
            RebuildList();
            OnStructureChanged();

            Undo.CollapseUndoOperations(undoGroup);
        }

        // Called just before the item at index is deleted, while its data is still present.
        // A subclass overrides this to react to what is being removed; any undo it records is grouped into the delete's single undo step.
        protected virtual void OnBeforeItemDelete(int index) { }

        #endregion

        #region Internal

        private readonly SerializedObject m_SerializedObject;
        private readonly string m_PropertyPath;

        // The open cards' item indices, in opening order (last is the most recent); empty when everything is collapsed.
        // A structural rebuild, reorder or delete remaps every member the same way it would a tracked index.
        private readonly List<int> m_OpenIndices = new();

        private ListView m_List;

        // The add controls under the populated list and the empty-state panel that replaces both; null in a read-only list.
        private VisualElement m_AddControls;
        private VisualElement m_EmptyState;

        // The structure currently shown (item count + a subclass-defined secondary hash), refreshed on rebuild so an external change is detected.
        private int m_DisplayedCount = -1;
        private int m_DisplayedExtra = -1;

        #endregion
    }
}
