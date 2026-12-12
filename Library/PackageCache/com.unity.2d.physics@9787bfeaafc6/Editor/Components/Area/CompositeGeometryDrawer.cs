using System;
using System.Collections.Generic;

using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Property drawer for PhysicsAreaComposite.CompositeGeometry, used for the PhysicsCompositeGeometry asset value and the local m_Geometry.
    // Both share one purpose-built layer list rather than the raw "Element 0 / Element 1" array default.
    // The list is the shared PhysicsReorderableCardList of expandable cards; the drag grip reorders layers, which is the composite order.
    // Each card has a header (index, enable checkbox, kind icon and name, a winding toggle, a warning icon) and a body built lazily on expand.
    // Duplicate and Delete live in the header's right-click menu, supplied by the base list.
    // A Geometry layer authors an inline shape (circle, capsule, or polygon) or references a matching shared geometry asset.
    // A Pose layer references a PhysicsPose directly and pulls in every area on it as one unit.
    [CustomPropertyDrawer(typeof(PhysicsAreaComposite.CompositeGeometry))]
    internal sealed class CompositeGeometryDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property) => new CompositeView(property).root;

        // Shared builder so the composite area's asset panel can embed the same layer list, optionally read-only.
        // Read-only keeps the cards navigable (expand, scroll) while removing every mutation; see PhysicsReorderableCardList.
        // The owner is the composite these layers belong to, needed when they come from a shared asset rather than the component itself.
        internal static VisualElement CreateFields(SerializedProperty property, bool readOnly = false, PhysicsAreaComposite owner = null) => new CompositeView(property, readOnly, owner).root;

        // A fresh instance is built for each CreatePropertyGUI call, so two inspected composites never share expansion state or element references.
        private sealed class CompositeView : PhysicsReorderableCardList
        {
            // The card adds an enable checkbox, a kind icon and name, a winding toggle, and a warning icon to its header, beyond the shared chevron / index / menu.
            private sealed class LayerCardData : CardData
            {
                public Toggle enabledToggle;
                public Image kindIcon;
                public Label nameLabel;
                public Button winding;
                public Image warningIcon;
            }

            // The opacity a card dims to when its layer does not participate in the composite.
            private const float DisabledCardOpacity = 0.55f;

            // The composite these layers belong to, whether they are stored on it or in a shared asset it references.
            // Null only when the layers belong to an asset shown on its own, with no composite in the picture at all.
            private readonly PhysicsAreaComposite m_Composite;

            // The owning composite's Output setting, or null when this drawer is editing a shared asset (no single composite to read it from).
            // Compound passes each layer's own native shape straight through with no composite step.
            // The per-layer winding toggle and Composite foldout are meaningless in that mode, so both hide when this reads Compound.
            private readonly SerializedProperty m_OutputProp;

            // Whether the layer list being edited is stored in a shared asset (its own inspector, or the asset panel embedded in a composite's).
            // An asset cannot hold a reference to a scene component, so an asset-stored list refuses everything that would put a pose into a layer.
            // A live check, not a constructor-set field: the base constructor builds the list (including the add buttons) before this type's constructor body runs.
            private bool assetStored => serializedObject.targetObject is not PhysicsAreaComposite;

            // The enable checkbox's tooltip.
            private static string enabledTooltip => L10n.Tr("Whether this layer participates in the composite. A disabled layer can still be opened and edited; it is just skipped when composing.");

            private bool isCompoundOutput => m_OutputProp != null && (PhysicsAreaComposite.CompositeSettings.OutputType)m_OutputProp.enumValueIndex == PhysicsAreaComposite.CompositeSettings.OutputType.Compound;

            public CompositeView(SerializedProperty property, bool readOnly = false, PhysicsAreaComposite owner = null) : base(property, readOnly)
            {
                // The layers shown here belong either to the inspected composite or to a shared asset it references, so the owning composite is supplied by the caller in the asset case.
                // Everything that ties a card to the scene (which layer is open, which one is being edited, the highlight) is about the composite, not about where the layers are stored.
                m_Composite = owner != null ? owner : serializedObject.targetObject as PhysicsAreaComposite;

                // The composer Output setting lives on the component: read off the inspected object when the layers are the component's own,
                // and through a serialized view of the owning composite when the layers shown belong to a referenced asset.
                // An asset opened in its OWN inspector has no owning composite (several components can share it with different modes), so no output is known and nothing output-dependent hides.
                if (serializedObject.targetObject is PhysicsAreaComposite)
                    m_OutputProp = serializedObject.FindProperty(nameof(PhysicsAreaComposite.m_Settings))
                        .FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeSettings.m_Output));
                else if (owner != null)
                    m_OutputProp = new SerializedObject(owner).FindProperty(nameof(PhysicsAreaComposite.m_Settings))
                        .FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeSettings.m_Output));

                if (m_Composite == null)
                    return;

                // Reopen whatever was open for this composite instance (a reselect, another inspector, or the scene selection sync).
                // PhysicsCompositeActiveLayer is in-memory, keyed by the object, so navigating away and back does not collapse everything.
                // A never-touched composite defaults to its first Geometry layer open, so it reads ready to edit rather than fully collapsed.
                // The default is applied without recording anything, so the composite stays in its never-touched state until a real open or close.
                if (PhysicsCompositeActiveLayer.TryGetOpen(m_Composite, out var open))
                    RestoreOpen(open);
                else if (TryGetFirstGeometryLayer(out var firstGeometryLayer))
                    RestoreOpen(new[] { firstGeometryLayer });

                // Follow an open set recorded from outside this view: another inspector on the same composite, or the geometry tool restating it from a scene selection.
                // Our own writes come back through here too and restore the set already showing, which settles without looping.
                void OnOpenChangedExternally(PhysicsAreaComposite changed)
                {
                    if (changed != m_Composite)
                        return;

                    if (PhysicsCompositeActiveLayer.TryGetOpen(m_Composite, out var recorded))
                        RestoreOpen(recorded);
                }

                root.RegisterCallback<AttachToPanelEvent>(_ => PhysicsCompositeActiveLayer.OpenChanged += OnOpenChangedExternally);
                root.RegisterCallback<DetachFromPanelEvent>(_ => PhysicsCompositeActiveLayer.OpenChanged -= OnOpenChangedExternally);
            }

            // The fresh-state default: the first Geometry layer (see the constructor).
            // A Pose layer is skipped, since it carries no geometry payload of its own to edit.
            private bool TryGetFirstGeometryLayer(out int index)
            {
                index = -1;
                var itemsProp = items;
                if (itemsProp == null)
                    return false;

                for (var i = 0; i < itemsProp.arraySize; i++)
                {
                    var kindProp = itemsProp.GetArrayElementAtIndex(i).FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_LayerKind));
                    if ((PhysicsAreaComposite.LayerKind)kindProp.enumValueIndex == PhysicsAreaComposite.LayerKind.Pose)
                        continue;

                    index = i;
                    return true;
                }

                return false;
            }

            #region Overrides

            protected override string itemsFieldName => PhysicsAreaComposite.CompositeGeometry.LayersFieldName;
            protected override string addButtonText => L10n.Tr("Add Layer");

            // An asset-stored list cannot offer a pose, so its guidance names geometry only.
            protected override string emptyStateText => assetStored
                ? L10n.Tr("Add a new geometry to create a shape.")
                : L10n.Tr("Add a new geometry or a pose to create a shape.");

            // A Pose layer cannot be duplicated: its pose belongs to exactly one composite layer (the single-owner rule), so a duplicate would always be invalid.
            // A Geometry layer duplicates freely.
            protected override bool CanCloneItem(int index)
            {
                var itemsProp = items;
                if (itemsProp == null || index < 0 || index >= itemsProp.arraySize)
                    return true;

                var kindProp = itemsProp.GetArrayElementAtIndex(index).FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_LayerKind));
                return (PhysicsAreaComposite.LayerKind)kindProp.enumValueIndex != PhysicsAreaComposite.LayerKind.Pose;
            }

            // A layer-body sub-foldout (Transform/Composite), persisted via PhysicsInspectorPrefs like a top-level section.
            // One id per foldout name, shared across every layer card: collapsing "Transform" on one layer collapses it on all.
            // Same "one id per section" precedent PhysicsComponentEditor.CreateSection uses for its top-level foldouts.
            private static Foldout CreateLayerFoldout(string id, string text, string tooltip)
            {
                var fullId = $"{nameof(CompositeGeometryDrawer)}.{id}";
                var foldout = new Foldout
                {
                    text = text,
                    value = PhysicsInspectorPrefs.GetExpanded(fullId, true)
                };
                PhysicsComponentEditor.SetFoldoutTooltip(foldout, tooltip);
                foldout.RegisterValueChangedCallback(evt =>
                {
                    if (evt.target == foldout)
                        PhysicsInspectorPrefs.SetExpanded(fullId, foldout.value);
                });
                return foldout;
            }

            // One full-width standard button per layer kind, so the desired kind is a single click, not add-then-cycle.
            // An asset-stored list has no Add Pose at all: the reference a Pose layer needs cannot live in an asset, so the button would never enable.
            protected override VisualElement BuildAddControls()
            {
                var row = new VisualElement
                {
                    style =
                    {
                        flexDirection = FlexDirection.Row,
                        marginTop = 6
                    }
                };
                row.Add(MakeAddKindButton(L10n.Tr("Add Geometry"), PhysicsAreaComposite.LayerKind.Geometry));

                if (!assetStored)
                    row.Add(MakeAddKindButton(L10n.Tr("Add Pose"), PhysicsAreaComposite.LayerKind.Pose));

                return row;
            }

            private Button MakeAddKindButton(string text, PhysicsAreaComposite.LayerKind kind)
            {
                var btn = new Button(() => AddItem(layer => SeedLayer(layer, kind)))
                {
                    text = text,

                    // Not focusable, like every button in these lists: a click would otherwise leave the theme's focus ring behind.
                    focusable = false
                };

                // Equal-width buttons sharing the row, whatever their label lengths.
                btn.style.flexGrow = 1;
                btn.style.flexBasis = 0;
                return btn;
            }

            protected override CardData CreateCardData() => new LayerCardData();

            // Publish the open set to the shared open-card registry, so the inspector-side layer hint, any other inspector on the same composite, and the geometry tool's entry seeding follow it.
            protected override void OnOpenChanged()
            {
                if (m_Composite == null)
                    return;

                PhysicsCompositeActiveLayer.SetOpen(m_Composite, openIndices);
            }

            // A deliberate open or close also edits the scene selection while the geometry tool is editing this composite; the tool ignores these otherwise.
            protected override void OnCardOpenedByUser(int index)
            {
                if (m_Composite != null)
                    PhysicsAreaGeometryTool.NotifyCardOpened(m_Composite, index);
            }

            protected override void OnCardClosedByUser(int index)
            {
                if (m_Composite != null)
                    PhysicsAreaGeometryTool.NotifyCardClosed(m_Composite, index);
            }

            // Between the chevron and the #N index: the kind icon, then the enable checkbox, mirroring Unity's component title bar (icon, checkbox, name).
            protected override void AddHeaderPrefixExtras(VisualElement headerBar, CardData data)
            {
                var layerData = (LayerCardData)data;

                // The kind is shown as the matching ASSET icon (never a component icon inside a component view): the shape's geometry asset, or the pose asset.
                layerData.kindIcon = new Image
                {
                    scaleMode = ScaleMode.ScaleToFit,
                    style =
                    {
                        width = 14,
                        height = 14,
                        marginRight = HeaderGap,
                        flexShrink = 0
                    }
                };
                headerBar.Add(layerData.kindIcon);

                // The enable checkbox flips whether this layer participates in the composite; independent of the warning icon (a disabled-but-otherwise-valid layer is dimmed, never flagged).
                // Its click is stopped so ticking it does not also expand/collapse the card.
                // The theme's own margins are zeroed so the checkbox carries the same uniform gap as everything else in the header.
                // Not focusable, like the winding button: a click would otherwise leave the theme's focus ring behind on the header.
                layerData.enabledToggle = new Toggle
                {
                    focusable = false
                };
                layerData.enabledToggle.style.marginTop = layerData.enabledToggle.style.marginBottom = 0;
                layerData.enabledToggle.style.marginLeft = 0;
                layerData.enabledToggle.style.marginRight = HeaderGap;
                layerData.enabledToggle.tooltip = enabledTooltip;
                layerData.enabledToggle.RegisterCallback<ClickEvent>(evt => evt.StopPropagation());
                layerData.enabledToggle.RegisterValueChangedCallback(_ => OnToggleEnabled(layerData));
                headerBar.Add(layerData.enabledToggle);
            }

            // After the checkbox: the layer name, completing the component-title-bar reading (icon, checkbox, name).
            // The icon and name are plain display: a click on them just expands/collapses the card, same as a click anywhere else in the header bar.
            protected override void AddLeftHeaderExtras(VisualElement headerBar, CardData data)
            {
                var layerData = (LayerCardData)data;

                // A Geometry layer names its shape type; a Pose layer names the referenced GameObject.
                layerData.nameLabel = new Label
                {
                    tooltip = L10n.Tr("The layer kind: Geometry (a shape, inline or from an asset) or Pose (every area on a referenced pose).")
                };
                headerBar.Add(layerData.nameLabel);
            }

            // Both kinds show the winding toggle in this slot; the warning icon follows it, shown only when the layer adds nothing.
            protected override void AddRightHeaderExtras(VisualElement headerBar, CardData data)
            {
                var layerData = (LayerCardData)data;

                // The click toggles a Geometry layer's ReverseWinding flag; hidden for a Pose layer.
                layerData.winding = ContourGeometryInspector.MakeWindingButton(() => OnFlipLayerWinding(layerData));
                layerData.winding.style.marginRight = 6;
                headerBar.Add(layerData.winding);

                // Shown only when the layer cannot contribute geometry, so a silently-dropped layer is visible even when collapsed; the tooltip carries the reason.
                layerData.warningIcon = new Image
                {
                    image = EditorGUIUtility.IconContent("console.warnicon.sml").image,
                    scaleMode = ScaleMode.ScaleToFit,
                    style =
                    {
                        width = 14,
                        height = 14,
                        marginRight = 6,
                        flexShrink = 0,
                        display = DisplayStyle.None
                    }
                };
                headerBar.Add(layerData.warningIcon);
            }

            // Header status, independent of the body so it stays correct when the card is collapsed.
            protected override void RefreshHeader(CardData data)
            {
                var layerData = (LayerCardData)data;
                var layerProp = items.GetArrayElementAtIndex(data.currentIndex);
                var kind = (PhysicsAreaComposite.LayerKind)layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_LayerKind)).enumValueIndex;

                var assignedPose = layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Pose)).objectReferenceValue as PhysicsPose;

                // The icon is the kind's asset icon and the name is the shape type (Geometry) or the referenced GameObject (Pose).
                // A stale pose name after a GameObject rename self-corrects on the next header refresh.
                layerData.kindIcon.image = KindIcon(kind, layerProp);
                layerData.nameLabel.text = kind == PhysicsAreaComposite.LayerKind.Geometry
                    ? ShapeDisplayName(layerProp)
                    : assignedPose != null ? assignedPose.name : L10n.Tr("Pose (None)");

                // A Geometry layer shows the winding toggle, reflecting the ReverseWinding composer flag.
                // A Pose layer has no local winding to flip, so the toggle hides for that kind.
                // Compound output never runs the composer, so ReverseWinding has no effect there either.
                var showWinding = kind == PhysicsAreaComposite.LayerKind.Geometry && !isCompoundOutput;
                layerData.winding.style.display = showWinding ? DisplayStyle.Flex : DisplayStyle.None;
                if (showWinding)
                {
                    var clockwise = layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Composite)).FindPropertyRelative(nameof(PhysicsArea.LayerSettings.m_ReverseWinding)).boolValue;
                    ContourGeometryInspector.SetWindingText(layerData.winding, clockwise);
                }

                var layerValid = layerProp.boxedValue is not PhysicsAreaComposite.CompositeLayer compositeLayer || compositeLayer.isValid;

                // Single-owner rule: the first owner in scan order is the valid one; any other layer or composite referencing the same pose is a duplicate that contributes nothing, even though the pose is in Composite Mode (so isValid alone would read it as valid).
                // With Pose-layer duplication disabled and the assign guard in place, this only catches a duplicated GameObject/composite or a hand-edited file.
                var duplicate = false;
                // A Pose layer only ever exists in a composite's own layers (Make Asset bakes them into geometry), so ownership is compared against the inspected object rather than the supplied owner.
                if (kind == PhysicsAreaComposite.LayerKind.Pose && assignedPose != null
                    && CompositePoseOwnership.TryFindOwner(assignedPose, out var owner, out var ownerIndex))
                {
                    var thisComposite = serializedObject.targetObject as PhysicsAreaComposite;
                    duplicate = owner != thisComposite || ownerIndex != data.currentIndex;
                }

                layerData.warningIcon.style.display = layerValid && !duplicate ? DisplayStyle.None : DisplayStyle.Flex;

                // No click-to-fix any more: assigning a pose is itself what puts it into Composite Mode, so the old "assigned but not in Composite Mode" state cannot occur.
                layerData.warningIcon.tooltip = duplicate
                    ? string.Format(L10n.Tr("This {0} is already used by another {1} or layer. A {0} can be referenced by only one composite layer, so this one contributes nothing."), nameof(PhysicsPose), nameof(PhysicsAreaComposite))
                    : kind switch
                    {
                        PhysicsAreaComposite.LayerKind.Geometry => L10n.Tr("This layer's geometry is not valid, so it adds nothing to the composite."),
                        _ => string.Format(L10n.Tr("No {0} is assigned, so this layer adds nothing."), nameof(PhysicsPose))
                    };

                // The checkbox mirrors participation, and a non-participating layer dims wholesale so its state reads at a glance even when collapsed.
                var participates = !layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Disabled)).boolValue;
                layerData.enabledToggle.SetValueWithoutNotify(participates);
                layerData.card.style.opacity = participates ? 1f : DisabledCardOpacity;
            }

            #endregion

            // Deleting a Pose layer releases its pose, letting it build its own body again.
            // The inverse of the claim when a pose is first assigned (see OnPoseAssigned); grouped into the delete's single undo step by the base.
            // Under the single-owner rule this layer is the pose's only owner, so no scan for other referencers is needed.
            protected override void OnBeforeItemDelete(int index)
            {
                if (serializedObject.targetObject is not PhysicsAreaComposite thisComposite)
                    return;

                // This drawer edits the component's local geometry (an asset-backed composite shows no local layer list), so read the layer being deleted from there.
                var geo = thisComposite.geometry;
                if (geo == null || index < 0 || index >= geo.layerCount)
                    return;

                var layer = geo[index];
                if (layer.layerKind != PhysicsAreaComposite.LayerKind.Pose || layer.pose == null)
                    return;

                Undo.RecordObject(thisComposite, L10n.Tr("Delete Layer"));
                Undo.RecordObject(layer.pose, L10n.Tr("Delete Layer"));
                thisComposite.ReleasePose(index);

                serializedObject.Update();
            }

            // Flip whether the layer participates in the composite; editing and the scene tool are unaffected either way.
            private void OnToggleEnabled(LayerCardData data)
            {
                if (data.currentIndex < 0)
                    return;
                var disabledProp = items.GetArrayElementAtIndex(data.currentIndex).FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Disabled));
                disabledProp.boolValue = !disabledProp.boolValue;
                serializedObject.ApplyModifiedProperties();
                RefreshHeader(data);
            }

            // The icon for a layer's header: the selected shape's geometry asset icon, or the referenced pose's own component icon.
            // PhysicsEditorIcons.Load picks the theme variant, and AssetDatabase caches the underlying load, so refreshing per header update is cheap.
            private static Texture2D KindIcon(PhysicsAreaComposite.LayerKind kind, SerializedProperty layerProp)
            {
                if (kind == PhysicsAreaComposite.LayerKind.Pose)
                    return PhysicsEditorIcons.Load(PhysicsIcons.ComponentIconPath + "PhysicsPose.asset");

                var shapeName = NameAt(layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Geometry)).FindPropertyRelative(ShapeTypeField));
                return PhysicsEditorIcons.Load(PhysicsIcons.AssetIconPath + AssetTypeForShape(shapeName).Name + ".asset");
            }

            // The display name for a Geometry layer's header: the selected shape type.
            private static string ShapeDisplayName(SerializedProperty layerProp)
            {
                var shapeName = NameAt(layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Geometry)).FindPropertyRelative(ShapeTypeField));
                if (shapeName == nameof(PhysicsShape.ShapeType.Capsule))
                    return L10n.Tr("Capsule");
                if (shapeName == nameof(PhysicsShape.ShapeType.Polygon))
                    return L10n.Tr("Polygon");

                return L10n.Tr("Circle");
            }

            // Only a Geometry layer flips winding from the header; a Pose layer has no local winding.
            // A Geometry layer has no real vertices, so it toggles the ReverseWinding composer flag instead of touching any vertex data.
            private void OnFlipLayerWinding(LayerCardData data)
            {
                if (data.currentIndex < 0)
                    return;

                var layerProp = items.GetArrayElementAtIndex(data.currentIndex);
                var kind = (PhysicsAreaComposite.LayerKind)layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_LayerKind)).enumValueIndex;
                if (kind != PhysicsAreaComposite.LayerKind.Geometry)
                    return;

                var reverse = layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Composite)).FindPropertyRelative(nameof(PhysicsArea.LayerSettings.m_ReverseWinding));
                reverse.boolValue = !reverse.boolValue;

                serializedObject.ApplyModifiedProperties();
                RefreshHeader(data);
            }

            #region Overrides

            // Build the expanded body for the layer this card shows: the kind-specific geometry/contour fields, plus transform and composite arguments.
            // Everything goes in one body element added to data.content, so clearing content on collapse tears down its trackers and the polygon mirror.
            protected override void BuildBody(CardData cardData)
            {
                var data = (LayerCardData)cardData;
                var layerProp = items.GetArrayElementAtIndex(data.currentIndex);
                var kindProp = layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_LayerKind));
                var geometryProp = layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Geometry));
                var assetProp = layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_GeometryAsset));
                var poseProp = layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Pose));
                var transformationProp = layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Transformation));
                var transformProp = transformationProp.FindPropertyRelative(nameof(PhysicsCompoundTransform.m_Transform));
                var scaleProp = transformationProp.FindPropertyRelative(nameof(PhysicsCompoundTransform.m_Scale));
                var scaleRadiusProp = transformationProp.FindPropertyRelative(nameof(PhysicsCompoundTransform.m_ScaleRadius));
                var compositeProp = layerProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Composite));

                // One body element, added to the persistent content, so collapsing (content.Clear) removes its trackers rather than accumulating them.
                var content = new VisualElement();

                // A wider left inset keeps foldout disclosure triangles clear of the border, matching the shared inline panel.
                content.style.paddingLeft = 16;
                content.style.paddingRight = 10;
                content.style.paddingTop = content.style.paddingBottom = 8;
                data.content.Add(content);

                // Geometry section: a shape selector and an asset slot above a bordered panel.
                // The panel holds the editable inline fields (no asset) or the asset's geometry per the Geometry Display preference (hidden, read-only, or edited inline).
                // The asset panel shows the asset's authored (pre-transform) value; post-transform geometry is not meaningful for a single composite layer.
                var geometrySection = new VisualElement();

                var geometryDropdown = new DropdownField(L10n.Tr("Geometry"), new List<string>
                {
                    L10n.Tr("Circle"),
                    L10n.Tr("Capsule"),
                    L10n.Tr("Polygon")
                }, 0)
                {
                    tooltip = L10n.Tr("The inline geometry: a Circle, a Capsule, or a convex Polygon.")
                };
                geometryDropdown.AddToClassList(DropdownField.alignedFieldUssClassName);
                geometrySection.Add(geometryDropdown);

                // The asset slot, filtered to the selected shape's asset type (set in UpdateDisplays).
                // Built via the same shared AddAssetSlot the primitive area components use (Make Local/Make Asset with correct layout),
                // supplying a custom makeAssetOverride since the layer's local storage (a ShapeProxy) doesn't match the asset's typed value.
                var assetRow = new VisualElement();
                geometrySection.Add(assetRow);
                var assetField = PhysicsComponentEditor.AddAssetSlot(assetRow, assetProp, L10n.Tr("Geometry Asset"),
                    makeAssetOverride: () => MakeGeometryLayerAsset(geometryProp, assetProp));

                var shapeTypeProp = geometryProp.FindPropertyRelative(ShapeTypeField);
                var countProp = geometryProp.FindPropertyRelative(CountField);
                var radiusProp = geometryProp.FindPropertyRelative(RadiusField);
                var verticesArrayProp = geometryProp.FindPropertyRelative(ShapeVerticesField);
                var vertex0Prop = verticesArrayProp.FindPropertyRelative(Vertex0Field);
                var vertex1Prop = verticesArrayProp.FindPropertyRelative(Vertex1Field);

                // The bordered panel, styled by the shared ApplyInlinePanelStyle so it matches the help boxes and the PhysicsArea geometry panel.
                var geometryPanel = new VisualElement();

                // Editable inline fields (no asset).
                // Built once and only toggled, so the polygon mirror machinery is never rebuilt.
                var editableInner = new VisualElement();

                var circleFields = new VisualElement();
                circleFields.Add(new PropertyField(vertex0Prop, L10n.Tr("Center")));
                circleFields.Add(new PropertyField(radiusProp, L10n.Tr("Radius")));
                editableInner.Add(circleFields);

                var capsuleFields = new VisualElement();
                capsuleFields.Add(new PropertyField(vertex0Prop, L10n.Tr("Center 1")));
                capsuleFields.Add(new PropertyField(vertex1Prop, L10n.Tr("Center 2")));
                capsuleFields.Add(new PropertyField(radiusProp, L10n.Tr("Radius")));
                editableInner.Add(capsuleFields);

                // Polygon: edited through the real PolygonGeometry drawer, hosted in an InspectorElement.
                // InspectorElement is a binding boundary, so the host inspector's bind pass cannot reset these fields against the inspected object.
                // The mirror holds a typed PolygonGeometry copied to and from the layer's stored ShapeProxy; the proxy stays the serialized form.
                var polygonMirror = ScriptableObject.CreateInstance<GeometryMirror>();

                // DontSave keeps this scratch object out of the scene and build.
                // HideAndDontSave must NOT be used: it adds NotEditable.
                // The binding system reads NotEditable as property.editable == false and grays out every bound field.
                polygonMirror.hideFlags = HideFlags.DontSave;
                polygonMirror.polygon = geometryProp.boxedValue is PhysicsShape.ShapeProxy seedProxy
                                        && seedProxy.shapeType == PhysicsShape.ShapeType.Polygon && seedProxy.isValid
                    ? seedProxy.polygonGeometry
                    : PolygonGeometry.defaultGeometry;
                var polygonMirrorObject = new SerializedObject(polygonMirror);
                var polygonFields = new InspectorElement(polygonMirror);
                editableInner.Add(polygonFields);

                geometryPanel.Add(editableInner);

                // The assigned asset's authored geometry, read-only or editable per the Geometry Display preference; rebuilt when the asset reference changes.
                var assetInner = new VisualElement();
                geometryPanel.Add(assetInner);

                geometrySection.Add(geometryPanel);
                content.Add(geometrySection);

                // Pose section: a single PhysicsPose reference.
                // Every area on the pose contributes as one unit; editing happens on the pose's own areas directly, not from here.
                // Not bound via bindingPath: assigning a pose here also needs to switch it into Composite Mode (see OnPoseAssigned).
                // That pairing has to land in one undo group, which the automatic binding path cannot give us.
                var poseSection = new VisualElement();
                var poseField = new ObjectField(L10n.Tr("Pose"))
                {
                    objectType = typeof(PhysicsPose),
                    tooltip = L10n.Tr("The pose whose areas this layer composes, taken as one unit. Assigning a pose here switches it into Composite Mode.")
                };
                poseField.AddToClassList(ObjectField.alignedFieldUssClassName);
                poseField.SetValueWithoutNotify(poseProp.objectReferenceValue as PhysicsPose);
                poseSection.Add(poseField);

                // Shown when a drop is refused because the pose is already referenced by another composite or layer (the single-owner rule).
                // Surfaced in the inspector, never the console: this explains a user control, so it belongs beside the control.
                var poseConflictHelp = new HelpBox(string.Empty, HelpBoxMessageType.Warning);
                poseConflictHelp.style.display = DisplayStyle.None;
                poseConflictHelp.style.marginTop = 4;
                poseSection.Add(poseConflictHelp);

                // Claiming a newly-assigned pose: immediate, not a confirm dialog.
                // The whole claim runs on the composite (see PhysicsAreaComposite.ClaimPose), which is the only thing that can put a pose into Composite Mode.
                // Both objects are registered for undo first, so the assignment and the claim collapse into one step.
                void OnPoseAssigned(ChangeEvent<UnityEngine.Object> evt)
                {
                    var thisComposite = serializedObject.targetObject as PhysicsAreaComposite;

                    // Single-owner rule: a pose is referenced by exactly one composite and one layer.
                    // Refuse a pose already owned by another composite or layer: revert the drop and explain in the inspector, rather than creating a second owner the scene tool could not place unambiguously.
                    if (evt.newValue is PhysicsPose candidate
                        && CompositePoseOwnership.IsOwnedByOther(candidate, thisComposite, data.currentIndex))
                    {
                        poseField.SetValueWithoutNotify(evt.previousValue as PhysicsPose);
                        poseConflictHelp.text = string.Format(L10n.Tr("'{0}' is already referenced by another {1}. A {2} can be referenced by only one composite layer."), candidate.name, nameof(PhysicsAreaComposite), nameof(PhysicsPose));
                        poseConflictHelp.style.display = DisplayStyle.Flex;
                        return;
                    }

                    // A composite cannot include itself or another composite, so a pose with a composite on it is refused the same way.
                    if (evt.newValue is PhysicsPose compositePose && PhysicsAreaComposite.HasComposite(compositePose))
                    {
                        poseField.SetValueWithoutNotify(evt.previousValue as PhysicsPose);
                        poseConflictHelp.text = string.Format(L10n.Tr("'{0}' has a {1} on it. A {1} can't include itself or another {1}."), compositePose.name, nameof(PhysicsAreaComposite));
                        poseConflictHelp.style.display = DisplayStyle.Flex;
                        return;
                    }

                    poseConflictHelp.style.display = DisplayStyle.None;

                    if (thisComposite == null || data.currentIndex < 0)
                        return;

                    var undoGroup = Undo.GetCurrentGroup();
                    Undo.SetCurrentGroupName(L10n.Tr("Assign Pose"));

                    // The claim writes both the layer and the pose, so both are recorded before it runs.
                    Undo.RecordObject(thisComposite, L10n.Tr("Assign Pose"));
                    if (evt.previousValue is PhysicsPose previous)
                        Undo.RecordObject(previous, L10n.Tr("Assign Pose"));
                    if (evt.newValue is PhysicsPose assigned)
                        Undo.RecordObject(assigned, L10n.Tr("Assign Pose"));

                    // Clearing the field releases without claiming anything; both cases release the previous pose first.
                    if (evt.newValue is PhysicsPose pose)
                        thisComposite.ClaimPose(data.currentIndex, pose);
                    else
                        thisComposite.ReleasePose(data.currentIndex);

                    Undo.CollapseUndoOperations(undoGroup);

                    // The composite wrote the layer directly rather than through the SerializedObject, so pull the change back in before anything reads it.
                    serializedObject.Update();
                }

                poseField.RegisterValueChangedCallback(OnPoseAssigned);
                content.TrackPropertyValue(poseProp, _ =>
                {
                    poseField.SetValueWithoutNotify(poseProp.objectReferenceValue as PhysicsPose);
                    poseConflictHelp.style.display = DisplayStyle.None;
                });

                PhysicsComponentEditor.ApplyInlinePanelStyle(poseSection, show: true, paddingLeft: 8);
                content.Add(poseSection);

                // Placement and per-layer composite arguments apply to both forms.
                // These drawer-less structs are flattened into a foldout rather than drawn as a struct PropertyField.
                // A struct PropertyField gives its children their own alignment group, so the values drift left of the rest.
                // Flattened leaf fields share the layer's value column instead.
                var transformFoldout = CreateLayerFoldout("Transform", L10n.Tr("Transformation"), L10n.Tr("The placement of this layer's geometry within the composite."));
                PhysicsComponentEditor.AddStructFields(transformFoldout, transformProp);

                // PhysicsTransform has no scale of its own, so this is a plain field alongside the flattened struct leaves above, not one of them.
                // The [Min(0)] on m_Scale itself supplies the clamp, so no bespoke value handling is needed here.
                var scaleField = new PropertyField(scaleProp, L10n.Tr("Scale"))
                {
                    tooltip = L10n.Tr("The uniform local scale applied to this layer's geometry.")
                };
                transformFoldout.Add(scaleField);

                // Whether the Scale above also grows the shape's radius (circle/capsule radius, polygon corner rounding), or leaves the rounding at its authored size.
                var scaleRadiusField = new PropertyField(scaleRadiusProp, L10n.Tr("Scale Radius"))
                {
                    tooltip = L10n.Tr("Whether Scale also scales the geometry's radius (a circle or capsule radius, a rounded polygon's corners). Has no effect on a shape with no radius.")
                };
                transformFoldout.Add(scaleRadiusField);

                content.Add(transformFoldout);

                // Order and Reverse Winding are omitted from the body: order is the list position (applied at build), and winding is the header toggle.
                var compositeFoldout = CreateLayerFoldout("Composite", L10n.Tr("Composite"), L10n.Tr("The operation and curve stride for this layer."));
                PhysicsComponentEditor.AddStructFields(compositeFoldout, compositeProp, nameof(PhysicsArea.LayerSettings.m_Order), nameof(PhysicsArea.LayerSettings.m_ReverseWinding));
                content.Add(compositeFoldout);

                // Keep the section visibility and the shape dropdown in sync with the bound values; the header status follows via RefreshHeader.
                void UpdateDisplays()
                {
                    var kind = (PhysicsAreaComposite.LayerKind)kindProp.enumValueIndex;
                    geometrySection.style.display = kind == PhysicsAreaComposite.LayerKind.Geometry ? DisplayStyle.Flex : DisplayStyle.None;
                    poseSection.style.display = kind == PhysicsAreaComposite.LayerKind.Pose ? DisplayStyle.Flex : DisplayStyle.None;

                    // A Pose layer's areas have no scale of their own to apply, so these hide the same way geometrySection/poseSection/compositeFoldout do.
                    scaleField.style.display = kind == PhysicsAreaComposite.LayerKind.Geometry ? DisplayStyle.Flex : DisplayStyle.None;
                    scaleRadiusField.style.display = kind == PhysicsAreaComposite.LayerKind.Geometry ? DisplayStyle.Flex : DisplayStyle.None;

                    var geometryName = NameAt(shapeTypeProp);
                    var isCapsule = geometryName == nameof(PhysicsShape.ShapeType.Capsule);
                    var isPolygon = geometryName == nameof(PhysicsShape.ShapeType.Polygon);
                    var isCircle = !isCapsule && !isPolygon;

                    // The asset slot is filtered to the selected shape, so Polygon offers only polygon assets (the local-or-asset pattern used elsewhere).
                    // AddAssetSlot builds the picker as a PropertyField, which creates its own inner ObjectField; that inner field is what carries the type filter.
                    var assetObjectField = assetField.Q<ObjectField>();
                    if (assetObjectField != null)
                        assetObjectField.objectType = AssetTypeForShape(geometryName);

                    circleFields.style.display = isCircle ? DisplayStyle.Flex : DisplayStyle.None;
                    capsuleFields.style.display = isCapsule ? DisplayStyle.Flex : DisplayStyle.None;
                    polygonFields.style.display = isPolygon ? DisplayStyle.Flex : DisplayStyle.None;
                    geometryDropdown.SetValueWithoutNotify(isCapsule ? L10n.Tr("Capsule")
                        : isPolygon ? L10n.Tr("Polygon") : L10n.Tr("Circle"));

                    // Compound passes each layer's native shape straight through, so the composite operation/order has no effect there.
                    compositeFoldout.style.display = isCompoundOutput ? DisplayStyle.None : DisplayStyle.Flex;

                    // The header pill, winding, and invalid badge reflect the same state and live on the persistent card header.
                    RefreshHeader(data);
                }

                // Show the shape payload in the shared rounded panel, editable when local and per the Geometry Display preference when an asset is assigned.
                // No asset: the editable inline fields, already built once and only toggled here.
                // Asset assigned: the asset's authored value bound to the asset's own SerializedObject, read-only in View and editable under the shared-asset notice in Edit.
                // Multiple different assets selected: no panel, since a single-asset panel would mislead.
                void RebuildGeometryPanel()
                {
                    // A broken reference is hidden the same way as a mixed selection: no editable fields and no asset panel, since neither the asset nor the local data is in effect.
                    // The slot's warning icon already flags it.
                    if (assetProp.hasMultipleDifferentValues || PhysicsComponentEditor.IsBrokenAssetReference(assetProp))
                    {
                        editableInner.style.display = DisplayStyle.None;
                        assetInner.style.display = DisplayStyle.None;
                        assetInner.Clear();
                        PhysicsComponentEditor.ApplyInlinePanelStyle(geometryPanel, show: false);
                        return;
                    }

                    var asset = assetProp.objectReferenceValue;
                    var hasAsset = asset != null;

                    // A read-only layer list (the composite's own top-level asset shown in View) forces the nested panel read-only too, whatever the preference says.
                    var display = readOnly ? AssetPanelDisplay.View : PhysicsInspectorPrefs.geometryDisplay;
                    if (hasAsset && display == AssetPanelDisplay.Off)
                    {
                        editableInner.style.display = DisplayStyle.None;
                        assetInner.style.display = DisplayStyle.None;
                        assetInner.Clear();
                        PhysicsComponentEditor.ApplyInlinePanelStyle(geometryPanel, show: false);
                        return;
                    }

                    editableInner.style.display = hasAsset ? DisplayStyle.None : DisplayStyle.Flex;
                    assetInner.style.display = hasAsset ? DisplayStyle.Flex : DisplayStyle.None;

                    assetInner.Clear();
                    if (hasAsset)
                    {
                        if (display == AssetPanelDisplay.Edit)
                            assetInner.Add(PhysicsComponentEditor.CreateSharedAssetEditNote());

                        // The fields sit in their own element so disabling them in View mode leaves the notice unaffected.
                        var fields = new VisualElement();
                        fields.SetEnabled(display == AssetPanelDisplay.Edit);
                        assetInner.Add(fields);

                        // The asset is a separate binding boundary, so binding it here does not collide with the card's bind pass against the inspected object.
                        var assetObject = new SerializedObject(asset);
                        PhysicsComponentEditor.AddStructFields(fields, assetObject.FindProperty(PhysicsAssetBase.ValueFieldName));
                        assetInner.Bind(assetObject);
                    }

                    PhysicsComponentEditor.ApplyInlinePanelStyle(geometryPanel, show: true, paddingLeft: 8);
                }

                // Read the layer's stored polygon proxy as a PolygonGeometry, or the default box when it is not a polygon.
                PolygonGeometry ProxyPolygon()
                {
                    if (geometryProp.boxedValue is PhysicsShape.ShapeProxy proxy
                        && proxy.shapeType == PhysicsShape.ShapeType.Polygon && proxy.isValid)
                        return proxy.polygonGeometry;

                    return PolygonGeometry.defaultGeometry;
                }

                // Pull the proxy's polygon into the drawer mirror, but only when it actually differs, so a round-trip write does not loop.
                void RefreshPolygonMirror()
                {
                    var desired = ProxyPolygon();
                    if (PolygonEquals(polygonMirror.polygon, desired))
                        return;

                    polygonMirror.polygon = desired;
                    polygonMirrorObject.Update();
                }

                // Push the drawer mirror's polygon back into the proxy's stored fields, skipping when nothing changed (the loop guard).
                // Only the active polygon type writes back; normals and centroid are derived on read, so only vertices/count/radius are stored.
                void WritePolygonMirrorToProxy()
                {
                    if (NameAt(shapeTypeProp) != nameof(PhysicsShape.ShapeType.Polygon))
                        return;

                    polygonMirrorObject.Update();
                    var poly = polygonMirror.polygon;
                    if (PolygonEquals(poly, ProxyPolygon()))
                        return;

                    countProp.intValue = poly.count;
                    radiusProp.floatValue = poly.radius;
                    var verts = poly.vertices;
                    for (var i = 0; i < poly.count; i++)
                        verticesArrayProp.FindPropertyRelative($"m_Vertex{i}").vector2Value = verts[i];

                    serializedObject.ApplyModifiedProperties();
                }

                // The dropdown is the authoritative shape selector; it is not bound.
                // Switching shape clears the asset slot, since only the newly selected shape's asset stays relevant.
                // It also resets the chosen shape's own storage to that shape's default, the same for all three entries.
                geometryDropdown.RegisterValueChangedCallback(evt =>
                {
                    assetProp.objectReferenceValue = null;

                    var type = evt.newValue == L10n.Tr("Capsule") ? PhysicsShape.ShapeType.Capsule
                        : evt.newValue == L10n.Tr("Polygon") ? PhysicsShape.ShapeType.Polygon
                        : PhysicsShape.ShapeType.Circle;
                    WriteDefaultGeometry(geometryProp, type);

                    serializedObject.ApplyModifiedProperties();
                    RefreshPolygonMirror();
                    RebuildGeometryPanel();
                    UpdateDisplays();
                });

                content.TrackPropertyValue(kindProp, _ => UpdateDisplays());

                // In the asset case the output lives on the owning composite, a different serializedObject from the one content tracks.
                // An element may track only one serializedObject (see the polygon mirror below), so the output gets its own element there.
                if (m_OutputProp != null)
                {
                    if (m_OutputProp.serializedObject == serializedObject)
                    {
                        content.TrackPropertyValue(m_OutputProp, _ => UpdateDisplays());
                    }
                    else
                    {
                        var outputSync = new VisualElement
                        {
                            style =
                            {
                                display = DisplayStyle.None
                            }
                        };
                        content.Add(outputSync);
                        outputSync.TrackPropertyValue(m_OutputProp, _ => UpdateDisplays());
                    }
                }
                content.TrackPropertyValue(assetProp, _ =>
                {
                    RebuildGeometryPanel();
                    UpdateDisplays();
                });
                content.TrackPropertyValue(shapeTypeProp, _ => UpdateDisplays());

                // Catches the rest (radius, vertex count/positions) so the Invalid marker stays in sync as any field changes.
                content.TrackPropertyValue(layerProp, _ => UpdateDisplays());

                // Keep the polygon drawer mirror and the stored proxy in step in both directions.
                // An external change to the proxy (undo, script) refreshes the mirror; an edit in the mirror writes back to the proxy.
                // Both guard on value equality, so a single edit settles without looping.
                content.TrackPropertyValue(geometryProp, _ => RefreshPolygonMirror());

                // An element may track only one serializedObject, and content already tracks the inspected one, so the mirror gets its own element.
                var polygonSync = new VisualElement
                {
                    style =
                    {
                        display = DisplayStyle.None
                    }
                };
                content.Add(polygonSync);
                polygonSync.TrackSerializedObjectValue(polygonMirrorObject, _ => WritePolygonMirrorToProxy());

                // The mirror is editor-only scratch with no owner.
                // Dispose the tracking SerializedObject when the body detaches (collapse clears it, or the card is recycled).
                // Destroy the object after the InspectorElement has torn down its own editor.
                content.RegisterCallback<DetachFromPanelEvent>(_ =>
                {
                    polygonMirrorObject.Dispose();
                    var orphan = polygonMirror;
                    EditorApplication.delayCall += () =>
                    {
                        if (orphan != null) UnityEngine.Object.DestroyImmediate(orphan);
                    };
                });

                RefreshPolygonMirror();
                UpdateDisplays();

                // The newly built body attaches to an already-bound inspector, so bind it explicitly.
                // Without this the inspected-object fields (asset, circle/capsule, transform, composite, vertices) stay blank until a reselect.
                // The polygon InspectorElement is a self-contained binding boundary, so this pass does not reach into it.
                content.Bind(serializedObject);

                // Build the payload panel after the bind, so an asset preview binds to its asset SerializedObject last and survives it.
                RebuildGeometryPanel();

                // Read-only body: every plain control disables.
                if (readOnly)
                {
                    foreach (var child in content.Children())
                        child.SetEnabled(false);
                }
            }

            #region Make Asset (per layer)

            // Build a shared geometry asset from this layer's untransformed local shape (no placement transform, no scale) and switch to it.
            // The scene tool keeps editing through the swap: it detects the new asset reference and rebuilds its proxies from it.
            // Read directly from the ShapeProxy's own typed accessor, never through boxedValue: CircleGeometry/CapsuleGeometry/PolygonGeometry each
            // declare a parameterless constructor, which trips the boxedValue assert on a whole-struct read (see PhysicsComponentEditor.CopyValue).
            private void MakeGeometryLayerAsset(SerializedProperty geometryProp, SerializedProperty assetProp)
            {
                if (geometryProp.boxedValue is not PhysicsShape.ShapeProxy proxy || !proxy.isValid)
                    return;

                PhysicsGeometryBase asset = proxy.shapeType switch
                {
                    PhysicsShape.ShapeType.Circle => CreateCircleAsset(proxy.circleGeometry),
                    PhysicsShape.ShapeType.Capsule => CreateCapsuleAsset(proxy.capsuleGeometry),
                    PhysicsShape.ShapeType.Polygon => CreatePolygonAsset(proxy.polygonGeometry),
                    _ => null
                };
                if (asset == null)
                    return;

                if (!PhysicsAssetCreation.SaveNewAsset(asset, asset.GetType().Name))
                    return;

                assetProp.objectReferenceValue = asset;
                serializedObject.ApplyModifiedProperties();
            }

            private static PhysicsCircleGeometry CreateCircleAsset(CircleGeometry geometry)
            {
                var asset = ScriptableObject.CreateInstance<PhysicsCircleGeometry>();
                asset.value = geometry;
                return asset;
            }

            private static PhysicsCapsuleGeometry CreateCapsuleAsset(CapsuleGeometry geometry)
            {
                var asset = ScriptableObject.CreateInstance<PhysicsCapsuleGeometry>();
                asset.value = geometry;
                return asset;
            }

            private static PhysicsPolygonGeometry CreatePolygonAsset(PolygonGeometry geometry)
            {
                var asset = ScriptableObject.CreateInstance<PhysicsPolygonGeometry>();
                asset.value = geometry;
                return asset;
            }

            #endregion

            // The base's single-button fallback is unused now that BuildAddControls supplies one button per kind, but SeedNewItem is still an abstract member.
            protected override void SeedNewItem(SerializedProperty layer) => SeedLayer(layer, PhysicsAreaComposite.LayerKind.Geometry);

            #endregion

            #region Helpers

            // A new layer defaults to a circle (Geometry) or an empty pose reference (Pose), whichever kind is requested.
            // The geometry and composite defaults come from their own types, never hardwired here.
            // The transform is set to the identity, whose rotation is (1, 0); a zero-initialized PhysicsTransform has an invalid (0, 0) rotation.
            // Every field is seeded regardless of kind, so switching kind or shape later always finds a sensible default waiting.
            private static void SeedLayer(SerializedProperty layer, PhysicsAreaComposite.LayerKind kind)
            {
                layer.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_LayerKind)).enumValueIndex = (int)kind;
                layer.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_GeometryAsset)).objectReferenceValue = null;
                layer.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Pose)).objectReferenceValue = null;

                WriteDefaultGeometry(layer.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Geometry)), PhysicsShape.ShapeType.Circle);

                var transformationProp = layer.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Transformation));
                transformationProp.FindPropertyRelative(nameof(PhysicsCompoundTransform.m_Transform)).boxedValue = PhysicsTransform.identity;
                transformationProp.FindPropertyRelative(nameof(PhysicsCompoundTransform.m_Scale)).floatValue = 1f;
                transformationProp.FindPropertyRelative(nameof(PhysicsCompoundTransform.m_ScaleRadius)).boolValue = true;
                layer.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Composite)).boxedValue = PhysicsArea.LayerSettings.defaultSettings;
                layer.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeLayer.m_Disabled)).boolValue = false;
            }

            // Reset an inline geometry proxy to the chosen primitive's default.
            // Build the geometry from its own defaultGeometry, convert it to a shape proxy, and copy the proxy's fields.
            // This is the single place a layer's inline geometry is initialized, so defaults are never duplicated as literals.
            // The fields are written individually (not via boxedValue) so every active vertex of the fixed array is copied.
            private static void WriteDefaultGeometry(SerializedProperty geometryProp, PhysicsShape.ShapeType type)
            {
                var proxy = type switch
                {
                    PhysicsShape.ShapeType.Capsule => CapsuleGeometry.defaultGeometry.CreateShapeProxy(),
                    PhysicsShape.ShapeType.Polygon => PolygonGeometry.defaultGeometry.CreateShapeProxy(),
                    _ => CircleGeometry.defaultGeometry.CreateShapeProxy()
                };

                var shapeTypeProp = geometryProp.FindPropertyRelative(ShapeTypeField);
                shapeTypeProp.enumValueIndex = EnumIndex(shapeTypeProp, proxy.shapeType.ToString());
                geometryProp.FindPropertyRelative(CountField).intValue = proxy.count;
                geometryProp.FindPropertyRelative(RadiusField).floatValue = proxy.radius;

                var vertices = geometryProp.FindPropertyRelative(ShapeVerticesField);
                for (var i = 0; i < proxy.count; i++)
                    vertices.FindPropertyRelative($"m_Vertex{i}").vector2Value = proxy.vertices[i];
            }

            private static int EnumIndex(SerializedProperty enumProp, string name)
            {
                var names = enumProp.enumNames;
                for (var i = 0; i < names.Length; i++)
                {
                    if (names[i] == name)
                        return i;
                }

                return 0;
            }

            // Compare two polygons by the fields the proxy actually stores (count, radius, vertices); normals and centroid are derived.
            private static bool PolygonEquals(PolygonGeometry a, PolygonGeometry b)
            {
                if (a.count != b.count || !Mathf.Approximately(a.radius, b.radius))
                    return false;

                for (var i = 0; i < a.count; i++)
                {
                    if (a.vertices[i] != b.vertices[i])
                        return false;
                }

                return true;
            }

            // Serialized field names that nameof cannot reach (engine-private fields on PhysicsShape.ShapeProxy / ShapeArray).
            private const string ShapeTypeField = "m_ShapeType";
            private const string CountField = "m_Count";
            private const string RadiusField = "m_Radius";
            private const string ShapeVerticesField = "m_Vertices";
            private const string Vertex0Field = "m_Vertex0";
            private const string Vertex1Field = "m_Vertex1";

            private static string NameAt(SerializedProperty enumProp)
            {
                var names = enumProp.enumNames;
                var i = enumProp.enumValueIndex;
                return i >= 0 && i < names.Length ? names[i] : string.Empty;
            }

            // The concrete geometry asset type for a shape kind, so the asset slot's picker offers only assets of the selected kind.
            private static Type AssetTypeForShape(string shapeName)
            {
                if (shapeName == nameof(PhysicsShape.ShapeType.Capsule))
                    return typeof(PhysicsCapsuleGeometry);
                if (shapeName == nameof(PhysicsShape.ShapeType.Polygon))
                    return typeof(PhysicsPolygonGeometry);

                return typeof(PhysicsCircleGeometry);
            }

            #endregion
        }
    }
}
