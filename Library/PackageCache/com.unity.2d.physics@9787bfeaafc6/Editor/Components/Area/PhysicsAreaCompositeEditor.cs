using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // The composite area builds its shapes from an authored CompositeGeometry (local or from a shared asset).
    // This overrides only the Geometry section: the composer settings, then the asset slot and local layer list.
    // The layer list is shown via CompositeGeometryDrawer (a PropertyField on m_Geometry), not flattened.
    // Everything else (Pose, Definition, Events, Info, warning footer) is inherited unchanged.
    // The exact-type [CustomEditor] wins over the base's editorForChildClasses registration.
    [CustomEditor(typeof(PhysicsAreaComposite))]
    [CanEditMultipleObjects]
    internal sealed class PhysicsAreaCompositeEditor : PhysicsAreaEditor
    {
        #region Overrides

        protected override void OnEnable()
        {
            base.OnEnable();

            if (target is PhysicsAreaComposite composite)
                m_LayerHint = new CompositeLayerHintPreview(composite);
        }

        protected override void OnDisable()
        {
            m_LayerHint?.Dispose();
            m_LayerHint = null;

            base.OnDisable();
        }

        protected override VisualElement BuildGeometrySection(VisualElement root)
        {
            var foldout = CreateSection("Geometry", L10n.Tr(((PhysicsArea)target).areaSectionTitle), defaultExpanded: true);
            root.Add(foldout);
            var content = AddLockable(foldout);

            // Composer tuning (output type, Delaunay, maximum polygon vertices).
            // Both apply to the Polygons output path only, so both are hidden for Compound and Segments.
            // The composer reads them solely while tessellating the composed paths into convex pieces; the Segments path compacts those paths into chains without tessellating, so neither has any effect there.
            var settingsProp = serializedObject.FindProperty(nameof(PhysicsAreaComposite.m_Settings));
            var outputProp = settingsProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeSettings.m_Output));
            AddFlattenedChildren(content, settingsProp, nameof(PhysicsAreaComposite.CompositeSettings.m_MaxPolygonVertices), nameof(PhysicsAreaComposite.CompositeSettings.m_UseDelaunay));

            var useDelaunayField = new PropertyField(settingsProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeSettings.m_UseDelaunay)));
            useDelaunayField.Bind(serializedObject);
            content.Add(useDelaunayField);

            var maxVerticesField = new PropertyField(settingsProp.FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeSettings.m_MaxPolygonVertices)));
            maxVerticesField.Bind(serializedObject);
            content.Insert(1, maxVerticesField);

            void RefreshComposerFieldVisibility()
            {
                var polygons = (PhysicsAreaComposite.CompositeSettings.OutputType)outputProp.enumValueIndex == PhysicsAreaComposite.CompositeSettings.OutputType.Polygons;
                maxVerticesField.style.display = polygons ? DisplayStyle.Flex : DisplayStyle.None;
                useDelaunayField.style.display = polygons ? DisplayStyle.Flex : DisplayStyle.None;
            }

            RefreshComposerFieldVisibility();
            maxVerticesField.TrackPropertyValue(outputProp, _ => RefreshComposerFieldVisibility());

            // Geometry Asset slot, then the local composite when no asset is assigned (shown via CompositeGeometryDrawer).
            var assetProp = serializedObject.FindProperty(PhysicsArea.GeometryAssetFieldName);
            var localProp = serializedObject.FindProperty(PhysicsArea.GeometryFieldName);
            if (assetProp == null || localProp == null)
                return content;

            // A Pose layer references a scene component, which an asset cannot hold, so Make Asset refuses while one exists rather than quietly writing a reference Unity will null.
            // Tracking the local geometry re-evaluates the refusal as layers are added, removed, or change kind.
            var assetField = AddAssetSlot(content, assetProp, L10n.Tr("Geometry Asset"), PhysicsArea.GeometryFieldName,
                isGeometryAsset: true,
                makeAssetBlockedReason: MakeAssetBlockedReason,
                makeAssetRefreshOn: localProp);
            var child = new VisualElement();
            content.Add(child);
            RebuildCompositeLocal(child, assetProp);
            assetField.TrackPropertyValue(assetProp, _ => RebuildCompositeLocal(child, assetProp));

            return content;
        }

        // The reason Make Asset is refused, or null when it is allowed.
        // Checked across the whole selection, since Make Asset assigns the created asset to every selected composite.
        private string MakeAssetBlockedReason()
        {
            foreach (var obj in targets)
            {
                if (obj is not PhysicsAreaComposite composite || composite.geometry == null)
                    continue;

                for (var i = 0; i < composite.geometry.layerCount; i++)
                {
                    if (composite.geometry[i].layerKind == PhysicsAreaComposite.LayerKind.Pose)
                        return L10n.Tr("A Pose layer references a scene component, which an asset cannot hold. Remove the Pose layer(s) to make an asset of the rest.");
                }
            }

            return null;
        }

        // When no asset is assigned, shows the local composite via its property drawer (PropertyField on m_Geometry), in the standard inline panel.
        // When an asset is assigned, shows the asset's layer stack per the Geometry Display preference (hidden, read-only, or edited inline).
        // A layer's OWN asset panel inside the stack follows the same preference, one level in, except that a read-only stack (View) forces it read-only too.
        private void RebuildCompositeLocal(VisualElement container, SerializedProperty assetProp)
        {
            container.Clear();

            if (assetProp.hasMultipleDifferentValues || IsBrokenAssetReference(assetProp))
            {
                ApplyInlinePanelStyle(container, show: false);
                return;
            }

            var asset = assetProp.objectReferenceValue;
            if (asset == null)
            {
                var field = new PropertyField(serializedObject.FindProperty(PhysicsArea.GeometryFieldName), string.Empty);
                field.Bind(serializedObject);
                container.Add(field);
                ApplyInlinePanelStyle(container, show: true, paddingLeft: 8);
                return;
            }

            var display = PhysicsInspectorPrefs.geometryDisplay;
            if (display == AssetPanelDisplay.Off)
            {
                ApplyInlinePanelStyle(container, show: false);
                return;
            }

            if (display == AssetPanelDisplay.Edit)
                container.Add(CreateSharedAssetEditNote());

            // The layers live in the asset, so the composite is named explicitly: which layer is open, which is being edited, and the scene highlight all belong to it, not to the asset.
            var assetObject = new SerializedObject(asset);
            var list = CompositeGeometryDrawer.CreateFields(assetObject.FindProperty(PhysicsAssetBase.ValueFieldName), display == AssetPanelDisplay.View, target as PhysicsAreaComposite);
            list.Bind(assetObject);
            container.Add(list);
            ApplyInlinePanelStyle(container, show: true, paddingLeft: 8);
        }

        // Add the build-stat Info fields, then keep them fresh on recompose (edit mode) and each step (play mode).
        protected override void OnInspectorBuilt()
        {
            // The layer count leads the Info foldout, ahead of anything the shared base added.
            AddInfoField(m_InfoFoldout, nameof(m_LayerCount)).SendToBack();
            AddInfoField(m_InfoFoldout, nameof(m_RejectedShapeCount));

            void Refresh()
            {
                if (target is not PhysicsAreaComposite composite)
                    return;

                m_LayerCount = composite.layerCount;
                m_RejectedShapeCount = composite.rejectedShapeCount;
            }

            void OnShapeChanged(PhysicsArea _) => m_InfoFoldout.schedule.Execute(Refresh);

            m_InfoFoldout.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                if (target is PhysicsAreaComposite composite)
                {
                    composite.ShapeCreated += OnShapeChanged;
                    composite.ShapeDestroyed += OnShapeChanged;
                }

                Refresh();
            });
            m_InfoFoldout.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                if (target is PhysicsAreaComposite composite)
                {
                    composite.ShapeCreated -= OnShapeChanged;
                    composite.ShapeDestroyed -= OnShapeChanged;
                }
            });

            // Scale Radius applies only to Compound output, whose shapes keep their radius, so its visibility follows the output type.
            if (m_TransformationScaleRadiusField == null)
                return;

            var outputProp = serializedObject.FindProperty(nameof(PhysicsAreaComposite.m_Settings)).FindPropertyRelative(nameof(PhysicsAreaComposite.CompositeSettings.m_Output));

            void UpdateScaleRadiusVisibility()
            {
                var compound = (PhysicsAreaComposite.CompositeSettings.OutputType)outputProp.enumValueIndex == PhysicsAreaComposite.CompositeSettings.OutputType.Compound;
                m_TransformationScaleRadiusField.style.display = compound ? DisplayStyle.Flex : DisplayStyle.None;
            }

            UpdateScaleRadiusVisibility();
            m_TransformationScaleRadiusField.TrackPropertyValue(outputProp, _ => UpdateScaleRadiusVisibility());
        }

        protected override void OnPostSimulate(PhysicsWorld world, float deltaTime)
        {
            base.OnPostSimulate(world, deltaTime);

            if (target is not PhysicsAreaComposite composite)
                return;

            m_LayerCount = composite.layerCount;
            m_RejectedShapeCount = composite.rejectedShapeCount;
        }

        #endregion

        #region Internal

        // Editor-only mirrors of the last composite build's stats, bound under Info.
        // The m_ prefix is deliberate; an editor-mirror field must never share a name with an inspected component's serialized field.
        [SerializeField] private int m_LayerCount;
        [SerializeField] private int m_RejectedShapeCount;

        // Draws the expanded layer's geometry in the scene while this composite is selected and the geometry tool is not editing it.
        // Alive for the lifetime of the inspector (created in OnEnable, disposed in OnDisable).
        private CompositeLayerHintPreview m_LayerHint;

        #endregion
    }
}
