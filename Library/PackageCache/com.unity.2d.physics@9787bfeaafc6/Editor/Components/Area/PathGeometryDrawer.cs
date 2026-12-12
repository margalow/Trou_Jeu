using System;
using System.Collections.Generic;
using System.Linq;

using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Property drawer for a PathGeometry: a numbered vertex list (#0, #1, ...) with per-vertex delete and an Add Vertex button.
    // Add Vertex appends the point where the end ghost would sit, a colinear extension of the last edge, so the new vertex is always a valid distance from its neighbor (Unity's default list "+" duplicates the last element, which is coincident and rejected).
    // No reordering: a path's vertex order is its shape, so a drag-reorder is rarely intended and is left out.
    [CustomPropertyDrawer(typeof(PathGeometry))]
    internal sealed class PathGeometryDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property) => CreateFields(property, owner: property.serializedObject.targetObject as PhysicsAreaPath);

        // Shared builder so a caller outside property drawing (the path area's asset panel) can build the same list, optionally read-only.
        // Read-only keeps the list navigable (scrolling stays live) while the vertex fields are disabled and the add/delete controls are hidden.
        // The owner is the path area these vertices belong to (needed even when they come from a shared asset);
        // it lets a row selection or field focus record the active vertex, so the scene tool can show which vertex an inspector tweak will change.
        // An ownerless list (an asset in its own inspector) records nothing.
        internal static VisualElement CreateFields(SerializedProperty property, bool readOnly = false, PhysicsAreaPath owner = null)
        {
            var serializedObject = property.serializedObject;
            var root = new VisualElement();

            SerializedProperty Vertices() => property.FindPropertyRelative(PathGeometry.VerticesFieldName);

            // When drawn on the component (not the shared asset), the CW/CCW winding toggle sits right-aligned in its own header row, matching the contour card header.
            var clockwiseProp = serializedObject.FindProperty(PhysicsAreaPath.ClockwiseFieldName);
            if (clockwiseProp != null && !readOnly)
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
                headerRow.Add(MakeClockwiseButton(clockwiseProp));
                root.Add(headerRow);
            }

            // Assigned below; the handlers close over it.
            ListView list = null;

            // In-place refresh after our own edits; mutating the existing itemsSource (not reassigning) keeps the scroll offset.
            void RefreshList(bool scrollToEnd)
            {
                var n = Vertices().arraySize;
                var source = (List<int>)list.itemsSource;
                while (source.Count > n)
                    source.RemoveAt(source.Count - 1);
                while (source.Count < n)
                    source.Add(source.Count);

                list.style.height = Math.Min(n, 8) * RowHeight;
                list.RefreshItems();

                if (scrollToEnd && n > 0)
                    list.ScrollToItem(n - 1);
            }

            // MakeVertexItem builds the row once; BindVertexItem updates it per index.
            // The delete handler reads the row's int[1] (vertex index), updated each bind, so a recycled row still deletes the currently-bound vertex.
            VisualElement MakeVertexItem()
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.alignItems = Align.Center;
                row.style.height = RowHeight;
                row.style.paddingLeft = row.style.paddingRight = 2;

                var indexLabel = new Label();
                indexLabel.name = "index-label";

                // A minimum width keeps short indices aligned; longer ones (a five-digit vertex count) grow the label instead of overlapping the X field label.
                indexLabel.style.minWidth = 26;
                indexLabel.style.flexShrink = 0;
                indexLabel.style.marginRight = 2;
                indexLabel.style.fontSize = 11;
                indexLabel.style.color = new StyleColor(ContourGeometryInspector.IndexLabelColor);

                var field = new Vector2Field
                {
                    label = string.Empty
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
                // Display indices are 1-based; the stored array order stays 0-based.
                element.Q<Label>("index-label").text = $"#{index + 1}";
                var vertexField = element.Q<Vector2Field>("vertex-field");
                vertexField.BindProperty(Vertices().GetArrayElementAtIndex(index));
                vertexField.SetEnabled(!readOnly);

                var rowData = (int[])element.userData;
                rowData[0] = index;

                // Delete is hidden entirely in a read-only list, and disabled at the minimum otherwise, so a path always keeps at least one segment.
                var deleteBtn = element.Q<Button>("delete-btn");
                deleteBtn.style.display = readOnly ? DisplayStyle.None : DisplayStyle.Flex;
                deleteBtn.SetEnabled(!readOnly && Vertices().arraySize > MinVertices);
                deleteBtn.tooltip = string.Format(L10n.Tr("Delete Vertex #{0}"), index + 1);

                // Wire delete once; the handler reads rowData dynamically, so rebinding just updates the index.
                if (deleteBtn.userData == null)
                {
                    deleteBtn.userData = true;
                    deleteBtn.clicked += () => OnDeleteVertex(rowData[0]);
                }
            }

            // Append a vertex where the end ghost would sit: a colinear extension of the last edge, one segment-length out.
            // This keeps the new vertex a valid distance from its neighbor, unlike duplicating the last point.
            void OnAddEndVertex()
            {
                var verts = Vertices();
                var n = verts.arraySize;

                Vector2 next;
                if (n >= 2)
                {
                    var last = verts.GetArrayElementAtIndex(n - 1).vector2Value;
                    var prev = verts.GetArrayElementAtIndex(n - 2).vector2Value;
                    next = last + (last - prev);
                }
                else if (n == 1)
                {
                    next = verts.GetArrayElementAtIndex(0).vector2Value + Vector2.right;
                }
                else
                {
                    next = Vector2.zero;
                }

                verts.InsertArrayElementAtIndex(n);
                verts.GetArrayElementAtIndex(n).vector2Value = next;
                serializedObject.ApplyModifiedProperties();
                RefreshList(scrollToEnd: true);

                // The appended vertex becomes the selected one, since it is what the user is about to place.
                list.selectedIndex = n;
            }

            // Prepend a vertex where the start ghost would sit: a colinear extension of the first edge, one segment-length out.
            void OnAddStartVertex()
            {
                var verts = Vertices();
                var n = verts.arraySize;

                Vector2 next;
                if (n >= 2)
                {
                    var first = verts.GetArrayElementAtIndex(0).vector2Value;
                    var second = verts.GetArrayElementAtIndex(1).vector2Value;
                    next = first + (first - second);
                }
                else if (n == 1)
                {
                    next = verts.GetArrayElementAtIndex(0).vector2Value - Vector2.right;
                }
                else
                {
                    next = Vector2.zero;
                }

                verts.InsertArrayElementAtIndex(0);
                verts.GetArrayElementAtIndex(0).vector2Value = next;
                serializedObject.ApplyModifiedProperties();
                RefreshList(scrollToEnd: false);
                list.ScrollToItem(0);

                // The prepended vertex becomes the selected one, since it is what the user is about to place; every other index shifted anyway.
                list.selectedIndex = 0;
            }

            void OnDeleteVertex(int index)
            {
                if (Vertices().arraySize <= MinVertices)
                    return;

                Vertices().DeleteArrayElementAtIndex(index);
                serializedObject.ApplyModifiedProperties();
                RefreshList(scrollToEnd: false);

                // A delete shifts every later index, so the honest selection state is none.
                list.ClearSelection();
                if (owner != null)
                    PhysicsActiveVertex.ClearSelected(owner, 0);
            }

            // itemsSource is a sequential int list [0..N-1]; each index maps 1:1 to a vertices array element.
            var initialCount = Vertices().arraySize;
            list = new ListView(Enumerable.Range(0, initialCount).ToList(), RowHeight, MakeVertexItem, (e, i) => BindVertexItem(e, i));
            list.reorderable = false;
            list.virtualizationMethod = CollectionVirtualizationMethod.FixedHeight;
            list.showBorder = false;
            list.showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly;
            list.style.flexGrow = 0;
            list.style.height = Math.Min(initialCount, 8) * RowHeight;
            list.style.maxHeight = 176;
            PhysicsComponentEditor.ApplyVertexListStyle(list);
            root.Add(list);

            // Row selection is the recorded active vertex: the scene tool draws it larger so an inspector tweak's target is visible.
            // A scene-side vertex grab records the same state; the list follows it below. A path is contour zero of its component.
            list.selectedIndicesChanged += _ =>
            {
                if (owner == null)
                    return;

                if (list.selectedIndex >= 0)
                    PhysicsActiveVertex.SetSelected(owner, 0, list.selectedIndex);
                else
                    PhysicsActiveVertex.ClearSelected(owner, 0);
            };

            if (owner != null)
            {
                // Follow a selection recorded from outside this list: the scene tool grabbing a vertex handle, or another inspector.
                // Our own writes come back through here too and restore the row already selected, which settles without looping.
                void OnSelectedChangedExternally(PhysicsArea changed)
                {
                    if (changed != owner)
                        return;

                    if (PhysicsActiveVertex.TryGetSelected(owner, 0, out var vertexIndex) && vertexIndex < Vertices().arraySize)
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
                if (PhysicsActiveVertex.TryGetSelected(owner, 0, out var initialVertex) && initialVertex < initialCount)
                    list.SetSelectionWithoutNotify(new[] { initialVertex });
            }

            if (!readOnly)
            {
                var buttonRow = new VisualElement
                {
                    style =
                    {
                        flexDirection = FlexDirection.Row,
                        justifyContent = Justify.FlexEnd,
                        marginTop = 4
                    }
                };

                var addStartBtn = new Button(OnAddStartVertex)
                {
                    text = L10n.Tr("Add Start Vertex"),
                    focusable = false
                };
                addStartBtn.style.marginRight = 2;
                buttonRow.Add(addStartBtn);

                buttonRow.Add(new Button(OnAddEndVertex)
                {
                    text = L10n.Tr("Add End Vertex"),
                    focusable = false
                });

                root.Add(buttonRow);
            }

            // The vertex count also changes from outside this drawer: the scene tool inserting or deleting a vertex, an undo, or a script edit.
            // Re-sync the rows whenever the array no longer matches what is shown.
            // Value-only edits ride the bound fields, and this drawer's own edits have already refreshed, so both cost nothing but the compare.
            // The property can read as null for a frame after a structural edit, before Unity detaches the old bound elements.
            root.TrackSerializedObjectValue(serializedObject, _ =>
            {
                var vertices = Vertices();
                if (vertices != null && vertices.arraySize != ((List<int>)list.itemsSource).Count)
                    RefreshList(scrollToEnd: false);
            });

            return root;
        }

        // The path's CW/CCW winding toggle, the same standard button as the contour cards, toggling the component's serialized winding state on click.
        // Unlike a contour (where the toggle reverses the stored vertices), the path never touches the authored vertices; the state selects the side the one-sided collision faces.
        internal static Button MakeClockwiseButton(SerializedProperty clockwiseProp)
        {
            var button = ContourGeometryInspector.MakeWindingButton(() =>
            {
                clockwiseProp.boolValue = !clockwiseProp.boolValue;
                clockwiseProp.serializedObject.ApplyModifiedProperties();
            });
            button.tooltip = L10n.Tr("Click to reverse the winding, which flips the side the one-sided collision faces.");

            void Refresh() => ContourGeometryInspector.SetWindingText(button, clockwiseProp.boolValue);

            // Restyle on any external change too (undo, scripted edit).
            button.TrackPropertyValue(clockwiseProp, _ => Refresh());
            Refresh();

            return button;
        }

        #region Internal

        private const int MinVertices = 2;      // A path needs at least two vertices to form one segment, so delete stops there.
        private const float RowHeight = 22f;

        #endregion
    }
}
