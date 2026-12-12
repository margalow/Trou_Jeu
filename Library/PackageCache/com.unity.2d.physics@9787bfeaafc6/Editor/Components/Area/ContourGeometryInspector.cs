using System;
using System.Collections.Generic;
using System.Linq;

using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Reusable editor body for a single ContourGeometry.
    // Shared by ContourGeometryDrawer, ContourGroupGeometryDrawer, and the composite contour layer, so all three edit a contour identically.
    // The shared elements: a CW/CCW winding toggle button that flips on click, a vertex list with per-vertex delete, and an Add vertex button.
    // No vertex reordering, matching the path: a contour's vertex order is its shape, so shuffling it is never a meaningful edit.
    // Performance: the vertex list is a fixed-height virtualized ListView, so it only builds rows for what is visible (matters at hundreds of vertices).
    internal static class ContourGeometryInspector
    {
        // The plain gray used for index labels.
        internal static readonly Color IndexLabelColor = new(0.5f, 0.5f, 0.5f);

        // Build the editor for the ContourGeometry at contourProp. onChanged fires after a structural edit here (add / delete / flip).
        // A structure-tracking host uses it to re-record and skip a redundant rebuild.
        // The host rebuilds on EXTERNAL structural change (undo / script), which recreates this editor; here we only refresh in place for our own edits.
        // Read-only keeps the list navigable (scrolling stays live) while the vertex fields are disabled and every mutation (add, delete, winding flip) is removed.
        // The owner is the area these vertices belong to (needed even when they come from a shared asset) and contourIndex is which of its contours this list shows;
        // together they let a row selection or field focus record the active vertex, so the scene tool can show which vertex an inspector tweak will change.
        // An ownerless list (an asset in its own inspector) records nothing.
        public static VisualElement CreateFields(SerializedProperty contourProp, Action onChanged = null, bool showWinding = true, bool readOnly = false, PhysicsArea owner = null, int contourIndex = 0)
        {
            var serializedObject = contourProp.serializedObject;
            var root = new VisualElement();

            SerializedProperty Vertices() => contourProp.FindPropertyRelative(ContourGeometry.VerticesFieldName);

            // The vertex list and winding button are declared up front (assigned below) so the local functions that close over them convert cleanly to delegates.
            ListView list = null;
            Button windingButton = null;

            // The CW/CCW winding toggle, right-aligned in its own header row unless the host already shows it in its own card header.
            // The button is always built so RefreshHeader can restyle it harmlessly even when it is not added here.
            // Read-only keeps it as a passive winding indicator: disabled, with a tooltip that does not invite a click.
            windingButton = MakeWindingButton(OnFlipWinding);
            windingButton.name = "winding-button";
            if (readOnly)
            {
                windingButton.tooltip = L10n.Tr("Winding (solid or hole)");
                windingButton.SetEnabled(false);
            }

            if (showWinding)
            {
                var headerRow = new VisualElement
                {
                    style =
                    {
                        flexDirection = FlexDirection.Row,
                        alignItems = Align.Center,
                        justifyContent = Justify.FlexEnd,
                        marginBottom = 2
                    }
                };
                headerRow.Add(windingButton);
                root.Add(headerRow);
            }

            void RefreshHeader() => SetWindingText(windingButton, ComputeIsClockwise(Vertices()));

            // In-place refresh after our own edits; mutating the existing itemsSource (not reassigning) keeps the scroll offset.
            void RefreshList(bool scrollToEnd)
            {
                var n = Vertices().arraySize;
                var source = (List<int>)list.itemsSource;
                while (source.Count > n)
                    source.RemoveAt(source.Count - 1);
                while (source.Count < n)
                    source.Add(source.Count);

                list.style.height = Math.Min(n, 8) * 22;
                list.RefreshItems();

                if (scrollToEnd && n > 0)
                    list.ScrollToItem(n - 1);

                RefreshHeader();
            }

            // MakeVertexItem builds the DOM once; BindVertexItem updates it per index.
            // The delete handler reads the row's int[1] (vertex index), updated each bind, so a recycled element still deletes the currently-bound vertex.
            VisualElement MakeVertexItem()
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.height = 22;
                row.style.paddingLeft = row.style.paddingRight = 2;

                var indexLabel = new Label();
                indexLabel.name = "index-label";

                // A minimum width keeps short indices aligned; longer ones (a five-digit vertex count) grow the label instead of overlapping the X field label.
                indexLabel.style.minWidth = 26;
                indexLabel.style.flexShrink = 0;
                indexLabel.style.marginRight = 2;
                indexLabel.style.fontSize = 11;
                indexLabel.style.color = new StyleColor(IndexLabelColor);

                var field = new Vector2Field
                {
                    label = ""
                };
                field.name = "vertex-field";
                field.style.flexGrow = 1f;
                field.style.marginLeft = 2;
                field.style.marginRight = 2;

                var deleteBtn = new Button
                {
                    // Not focusable, like every button in these lists: a click would otherwise leave the theme's focus ring behind.
                    focusable = false
                };
                deleteBtn.name = "delete-btn";
                deleteBtn.text = "×";
                deleteBtn.style.width = 18;
                deleteBtn.style.height = 18;
                deleteBtn.style.paddingTop = deleteBtn.style.paddingBottom =
                    deleteBtn.style.paddingLeft = deleteBtn.style.paddingRight = 0;
                deleteBtn.style.fontSize = 11;

                row.userData = new int[1];
                row.Add(indexLabel);
                row.Add(field);
                row.Add(deleteBtn);

                // Clicking into a vertex field selects its row, so the recorded active vertex tracks the one being tweaked, not just row clicks.
                var rowData = (int[])row.userData;
                row.RegisterCallback<FocusInEvent>(_ =>
                {
                    if (list.selectedIndex != rowData[0])
                        list.selectedIndex = rowData[0];
                });

                return row;
            }

            void BindVertexItem(VisualElement element, int index)
            {
                var vertexProp = Vertices().GetArrayElementAtIndex(index);

                // Display indices are 1-based; the stored array order stays 0-based.
                element.Q<Label>("index-label").text = $"#{index + 1}";
                var vertexField = element.Q<Vector2Field>("vertex-field");
                vertexField.BindProperty(vertexProp);
                vertexField.SetEnabled(!readOnly);

                var rowData = (int[])element.userData;
                rowData[0] = index;

                // Wire delete once; the handler reads rowData dynamically, so rebinding just updates the index.
                var deleteBtn = element.Q<Button>("delete-btn");
                deleteBtn.style.display = readOnly ? DisplayStyle.None : DisplayStyle.Flex;
                deleteBtn.tooltip = string.Format(L10n.Tr("Delete Vertex #{0}"), index + 1);
                if (deleteBtn.userData == null)
                {
                    deleteBtn.userData = true;
                    deleteBtn.clicked += () => OnDeleteVertex(rowData[0]);
                }
            }

            void OnAddVertex()
            {
                var verts = Vertices();
                var i = verts.arraySize;
                verts.InsertArrayElementAtIndex(i);
                verts.GetArrayElementAtIndex(i).vector2Value = Vector2.zero;
                serializedObject.ApplyModifiedProperties();
                RefreshList(scrollToEnd: true);

                // The appended vertex becomes the selected one, since it is what the user is about to place.
                list.selectedIndex = i;
                onChanged?.Invoke();
            }

            void OnDeleteVertex(int index)
            {
                Vertices().DeleteArrayElementAtIndex(index);
                serializedObject.ApplyModifiedProperties();
                RefreshList(scrollToEnd: false);

                // A delete shifts every later index, so the honest selection state is none.
                list.ClearSelection();
                if (owner != null)
                    PhysicsActiveVertex.ClearSelected(owner, contourIndex);

                onChanged?.Invoke();
            }

            void OnFlipWinding()
            {
                ReverseWinding(Vertices());
                serializedObject.ApplyModifiedProperties();
                RefreshList(scrollToEnd: false);
                onChanged?.Invoke();
            }

            // itemsSource is a sequential int list [0..N-1]; each index maps 1:1 to a vertices array element.
            // No reordering, matching the path: a contour's vertex order is its shape, so shuffling it is never a meaningful edit.
            var initialCount = Vertices().arraySize;
            list = new ListView(Enumerable.Range(0, initialCount).ToList(), 22f, MakeVertexItem, (e, i) => BindVertexItem(e, i));
            list.reorderable = false;
            list.virtualizationMethod = CollectionVirtualizationMethod.FixedHeight;
            list.showBorder = false;
            list.showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly;
            list.style.flexGrow = 0;
            list.style.height = Math.Min(initialCount, 8) * 22;
            list.style.maxHeight = 176;
            PhysicsComponentEditor.ApplyVertexListStyle(list);
            root.Add(list);

            // Row selection is the recorded active vertex: the scene tool draws it larger so an inspector tweak's target is visible.
            // A scene-side vertex grab records the same state; the list follows it below.
            list.selectedIndicesChanged += _ =>
            {
                if (owner == null)
                    return;

                if (list.selectedIndex >= 0)
                    PhysicsActiveVertex.SetSelected(owner, contourIndex, list.selectedIndex);
                else
                    PhysicsActiveVertex.ClearSelected(owner, contourIndex);
            };

            if (owner != null)
            {
                // Follow a selection recorded from outside this list: the scene tool grabbing a vertex handle, or another inspector.
                // Our own writes come back through here too and restore the row already selected, which settles without looping.
                void OnSelectedChangedExternally(PhysicsArea changed)
                {
                    if (changed != owner)
                        return;

                    if (PhysicsActiveVertex.TryGetSelected(owner, contourIndex, out var vertexIndex) && vertexIndex < Vertices().arraySize)
                    {
                        list.SetSelectionWithoutNotify(new[] { vertexIndex });
                        list.ScrollToItem(vertexIndex);
                    }
                    else
                        list.SetSelectionWithoutNotify(Array.Empty<int>());
                }

                root.RegisterCallback<AttachToPanelEvent>(_ => PhysicsActiveVertex.SelectedChanged += OnSelectedChangedExternally);
                root.RegisterCallback<DetachFromPanelEvent>(_ => PhysicsActiveVertex.SelectedChanged -= OnSelectedChangedExternally);

                // Show an already-recorded selection on build (a reselect, or a scene grab made while this list was not showing).
                if (PhysicsActiveVertex.TryGetSelected(owner, contourIndex, out var initialVertex) && initialVertex < initialCount)
                    list.SetSelectionWithoutNotify(new[] { initialVertex });
            }

            if (!readOnly)
            {
                var addVertexBtn = new Button(OnAddVertex)
                {
                    text = L10n.Tr("Add Vertex"),
                    focusable = false
                };
                addVertexBtn.style.alignSelf = Align.FlexEnd;
                addVertexBtn.style.marginTop = 4;
                root.Add(addVertexBtn);
            }

            AddTransformationFoldout(root, contourProp, readOnly);

            // Keep the winding button live on any external value change (e.g. an undone flip).
            // This only sets button text, never a rebind, so it is safe inside a change callback.
            // The list length on external structural change is the host's rebuild.
            root.TrackSerializedObjectValue(serializedObject, _ => RefreshHeader());

            RefreshHeader();
            return root;
        }

        // The contour's own placement within its group, in a fold-out below the vertices, matching where a composite layer keeps its Transformation.
        // There is no Scale here: a contour has no radius, and scaling a whole group is the area's own transformation and the GameObject Transform.
        // The fields sit in an inner element so a read-only host grays them while the fold-out itself stays clickable.
        private static void AddTransformationFoldout(VisualElement root, SerializedProperty contourProp, bool readOnly)
        {
            var transformationProp = contourProp.FindPropertyRelative(ContourGeometry.TransformationFieldName);
            if (transformationProp == null)
                return;

            // Contour data written before this field existed reads back with a zero rotation direction.
            // The runtime resets that to identity on first use, so reset the stored value here too rather than showing the raw zeros.
            // The direction is read through its own property rather than the whole struct: SerializedProperty.boxedValue builds the value through a default constructor, which a value type has none of.
            var directionProp = transformationProp.FindPropertyRelative($"{nameof(PhysicsTransform.rotation)}.{nameof(PhysicsRotate.direction)}");
            if (directionProp != null && ContourGeometry.IsNeverAuthored(directionProp.vector2Value))
            {
                directionProp.vector2Value = PhysicsRotate.identity.direction;
                transformationProp.FindPropertyRelative(nameof(PhysicsTransform.position)).vector2Value = Vector2.zero;
                contourProp.serializedObject.ApplyModifiedPropertiesWithoutUndo();
            }

            var id = $"{nameof(ContourGeometryInspector)}.Transform";
            var foldout = new Foldout
            {
                text = L10n.Tr("Transformation"),
                value = PhysicsInspectorPrefs.GetExpanded(id, false)
            };
            foldout.style.marginTop = 4;

            // The card body sits tight against its border, which clips a disclosure triangle drawn at the very left edge; this insets the fold-out enough to clear it.
            foldout.style.marginLeft = 12;
            PhysicsComponentEditor.SetFoldoutTooltip(foldout, L10n.Tr("Where this contour sits within its group. The vertices themselves are unchanged."));
            foldout.RegisterValueChangedCallback(evt =>
            {
                if (evt.target == foldout)
                    PhysicsInspectorPrefs.SetExpanded(id, foldout.value);
            });

            var fields = new VisualElement();
            PhysicsComponentEditor.AddStructFields(fields, transformationProp);
            fields.SetEnabled(!readOnly);
            foldout.Add(fields);

            root.Add(foldout);
        }

        // Sets the winding toggle's CW/CCW text; a standard button carries no color accent, so the text is the whole display.
        internal static void SetWindingText(Button button, bool clockwise) => button.text = clockwise ? L10n.Tr("CW") : L10n.Tr("CCW");

        // Builds the clickable winding toggle for a card header: a standard theme button whose text reads CW or CCW.
        // The host wires onClick to flip the bound contour and updates the text via SetWindingText.
        // The click is stopped so it does not also toggle the host card.
        internal static Button MakeWindingButton(Action onClick)
        {
            var button = new Button(onClick)
            {
                tooltip = L10n.Tr("Click to reverse winding (solid <-> hole)"),

                // Not focusable: a click both flips and leaves the theme's focus ring behind, which reads as a stuck selection on a header control.
                focusable = false
            };
            button.style.marginTop = button.style.marginBottom = 0;
            button.RegisterCallback<ClickEvent>(evt => evt.StopPropagation());
            return button;
        }

        // Reverses a contour's vertex order in place; no SerializedProperty reverse exists, so the values are read out and written back reversed.
        // The caller applies the change and refreshes.
        internal static void ReverseWinding(SerializedProperty verticesProp)
        {
            var n = verticesProp.arraySize;
            var buffer = new Vector2[n];
            for (var i = 0; i < n; i++)
                buffer[i] = verticesProp.GetArrayElementAtIndex(i).vector2Value;
            for (var i = 0; i < n; i++)
                verticesProp.GetArrayElementAtIndex(i).vector2Value = buffer[n - 1 - i];
        }

        // Signed-area (shoelace) winding test, GC-free.
        // Positive sum indicates clockwise in a Y-up system.
        internal static bool ComputeIsClockwise(SerializedProperty verticesProp)
        {
            var count = verticesProp.arraySize;
            if (count < 3)
                return false;

            double sum = 0.0;
            var previous = verticesProp.GetArrayElementAtIndex(count - 1).vector2Value;
            for (var i = 0; i < count; i++)
            {
                var current = verticesProp.GetArrayElementAtIndex(i).vector2Value;
                sum += (double)(current.x - previous.x) * (current.y + previous.y);
                previous = current;
            }

            return sum > 0.0;
        }
    }
}
