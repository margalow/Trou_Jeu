using System;

using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Property drawer for ContourGroupGeometry, used for the PhysicsContourGroupGeometry asset value and for the local m_Geometry on a PhysicsAreaContour.
    // Both share one purpose-built contour list rather than the raw "Element 0 / Element 1" array default.
    // The list is the shared PhysicsReorderableCardList of expandable cards; the drag grip reorders contours, which is the processing order.
    // Each contour's body is the shared ContourGeometryInspector, so a contour edits identically here, standalone, and in a composite layer.
    [CustomPropertyDrawer(typeof(ContourGroupGeometry))]
    internal sealed class ContourGroupGeometryDrawer : PropertyDrawer
    {
        // Shared builder so a caller outside this drawer (the composite's Contour Group shape, or an area's asset panel) can embed the same list UI.
        // Same pattern as ContourGeometryDrawer's routing through the ContourGeometryInspector builder.
        // The onChanged param fires after any structural edit: add/clone/delete/reorder a contour, or a vertex edit within one.
        // A further-outer list (a composite layer) uses it to re-record its own structure and skip a redundant rebuild.
        // Read-only keeps the cards navigable (expand, scroll) while removing every mutation; see PhysicsReorderableCardList.
        // The owner is the contour area these contours belong to, needed when they come from a shared asset rather than the component itself;
        // an owned list keys its open state on the component and takes part in the geometry tool's selection sync.
        public static VisualElement CreateFields(SerializedProperty property, Action onChanged = null, bool readOnly = false, PhysicsAreaContour owner = null) => new ContourGroupView(property, onChanged, readOnly, owner).root;

        // A local contour group drawn directly on a PhysicsAreaContour is owned by that component; every other placement (a composite layer's group, an asset's own inspector) has no owner.
        public override VisualElement CreatePropertyGUI(SerializedProperty property) => CreateFields(property, owner: property.serializedObject.targetObject as PhysicsAreaContour);

        // A fresh instance is built for each CreatePropertyGUI call, so two inspected contour groups never share expansion state or element references.
        private sealed class ContourGroupView : PhysicsReorderableCardList
        {
            // The card adds a winding toggle to its header, beyond the shared chevron / index / right-click menu.
            private sealed class ContourCardData : CardData
            {
                public Button winding;
            }

            public ContourGroupView(SerializedProperty property, Action onChanged = null, bool readOnly = false, PhysicsAreaContour owner = null) : base(property, readOnly)
            {
                m_OnChanged = onChanged;
                m_Owner = owner;

                // Reopen whatever was open for this list (a reselect, collapsing and reopening a composite layer card, another inspector, or the scene selection sync).
                // A never-touched list defaults to its first contour open, so a freshly loaded contour reads ready to edit rather than fully collapsed.
                // The default is applied without recording anything, so the list stays in its never-touched state until a real open or close.
                if (m_Owner != null ? PhysicsContourGroupActiveIndex.TryGetOpen(m_Owner, out var open) : PhysicsContourGroupActiveIndex.TryGetOpen(baseProperty, out open))
                    RestoreOpen(open);
                else if ((items?.arraySize ?? 0) > 0)
                    RestoreOpen(FirstContourDefault);

                // An owned list follows open-set changes recorded from outside this view: another inspector on the same area, or the geometry tool restating it from a scene selection.
                // Our own writes come back through here too and restore the set already showing, which settles without looping.
                if (m_Owner == null)
                    return;

                void OnOpenChangedExternally(PhysicsAreaContour changed)
                {
                    if (changed != m_Owner)
                        return;

                    if (PhysicsContourGroupActiveIndex.TryGetOpen(m_Owner, out var recorded))
                        RestoreOpen(recorded);
                }

                root.RegisterCallback<AttachToPanelEvent>(_ => PhysicsContourGroupActiveIndex.OpenChanged += OnOpenChangedExternally);
                root.RegisterCallback<DetachFromPanelEvent>(_ => PhysicsContourGroupActiveIndex.OpenChanged -= OnOpenChangedExternally);
            }

            // Relay this group's own structural changes to the caller (the composite layer's outer list), if one is listening.
            protected override void OnStructureChanged() => m_OnChanged?.Invoke();

            // Persist the open set so it survives a rebuild (a reselect, or a composite layer card collapse/reopen); an owned list records against its component.
            protected override void OnOpenChanged()
            {
                if (m_Owner != null)
                    PhysicsContourGroupActiveIndex.SetOpen(m_Owner, openIndices);
                else
                    PhysicsContourGroupActiveIndex.SetOpen(baseProperty, openIndices);
            }

            // A deliberate open or close also edits the scene selection while the geometry tool is editing the owning area; the tool ignores these otherwise.
            protected override void OnCardOpenedByUser(int index)
            {
                if (m_Owner != null)
                    PhysicsAreaGeometryTool.NotifyCardOpened(m_Owner, index);
            }

            protected override void OnCardClosedByUser(int index)
            {
                if (m_Owner != null)
                    PhysicsAreaGeometryTool.NotifyCardClosed(m_Owner, index);
            }

            protected override string itemsFieldName => ContourGroupGeometry.ContoursFieldName;
            protected override string addButtonText => L10n.Tr("Add Contour");
            protected override string emptyStateText => L10n.Tr("Add a contour to create shapes.");

            // Total vertices across every contour, so an external in-place vertex edit (undo / script) is detected and rebuilt.
            protected override int ItemsStructureHash(SerializedProperty itemsProp)
            {
                var total = 0;
                for (var i = 0; i < itemsProp.arraySize; i++)
                    total += itemsProp.GetArrayElementAtIndex(i).FindPropertyRelative(ContourGeometry.VerticesFieldName).arraySize;
                return total;
            }

            protected override CardData CreateCardData() => new ContourCardData();

            private readonly Action m_OnChanged;

            // The contour area whose contours this list shows, or null for a list with no owning component (see CreateFields).
            // It is also the component the per-contour vertex lists record the active vertex against, so the scene tool follows an inspector selection.
            private readonly PhysicsAreaContour m_Owner;

            // The fresh-state default: the first contour open (see the constructor).
            private static readonly int[] FirstContourDefault = { 0 };

            // The winding toggle sits on the left, right after the chevron, with the #N index at the base's right edge, matching the composite card layout.
            // It reads the card's current index at click time, so a recycled card flips the contour it currently shows.
            // A read-only list keeps the button as a passive winding indicator: disabled, with a tooltip that does not invite a click.
            protected override void AddHeaderPrefixExtras(VisualElement headerBar, CardData data)
            {
                var contourData = (ContourCardData)data;
                contourData.winding = ContourGeometryInspector.MakeWindingButton(() => OnFlipWinding(contourData));
                contourData.winding.style.marginRight = HeaderGap;
                if (readOnly)
                {
                    contourData.winding.tooltip = L10n.Tr("Winding (solid or hole)");
                    contourData.winding.SetEnabled(false);
                }

                headerBar.Add(contourData.winding);
            }

            protected override void RefreshHeader(CardData data)
            {
                var contourData = (ContourCardData)data;
                var verts = items.GetArrayElementAtIndex(data.currentIndex).FindPropertyRelative(ContourGeometry.VerticesFieldName);
                ContourGeometryInspector.SetWindingText(contourData.winding, ContourGeometryInspector.ComputeIsClockwise(verts));
            }

            // The body keeps its vertex count but omits the winding toggle, since the card header already shows that.
            // NotifyStructureChanged re-records this group's structure and relays it outward, so neither tracker treats our own edit as external.
            protected override void BuildBody(CardData data)
            {
                data.content.style.paddingLeft = data.content.style.paddingRight = 4;
                data.content.style.paddingTop = data.content.style.paddingBottom = 4;

                var contourProp = items.GetArrayElementAtIndex(data.currentIndex);
                data.content.Add(ContourGeometryInspector.CreateFields(contourProp, NotifyStructureChanged, showWinding: false, readOnly: readOnly, owner: m_Owner, contourIndex: data.currentIndex));
                // A freshly built body attaches to an already-bound inspector, so bind it explicitly or its fields stay blank.
                data.content.Bind(serializedObject);
            }

            // Reversing a contour changes vertex values, not the structure, so the body's bound fields update in place and no list rebuild is needed.
            private void OnFlipWinding(ContourCardData data)
            {
                if (data.currentIndex < 0)
                    return;
                var verts = items.GetArrayElementAtIndex(data.currentIndex).FindPropertyRelative(ContourGeometry.VerticesFieldName);
                ContourGeometryInspector.ReverseWinding(verts);
                serializedObject.ApplyModifiedProperties();
                RefreshHeader(data);
            }

            // A new contour is a unit box wound anti-clockwise (solid under the odd-winding rule), matching ContourGeometry.defaultGeometry.
            protected override void SeedNewItem(SerializedProperty element)
            {
                var verts = element.FindPropertyRelative(ContourGeometry.VerticesFieldName);
                verts.ClearArray();
                verts.arraySize = 4;
                verts.GetArrayElementAtIndex(0).vector2Value = new Vector2(-0.5f, -0.5f);
                verts.GetArrayElementAtIndex(1).vector2Value = new Vector2(0.5f, -0.5f);
                verts.GetArrayElementAtIndex(2).vector2Value = new Vector2(0.5f, 0.5f);
                verts.GetArrayElementAtIndex(3).vector2Value = new Vector2(-0.5f, 0.5f);
            }
        }
    }
}
