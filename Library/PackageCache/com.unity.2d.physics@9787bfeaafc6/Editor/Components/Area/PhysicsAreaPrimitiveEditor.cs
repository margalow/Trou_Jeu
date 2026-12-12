using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // PhysicsAreaPrimitive selects its geometry by ShapeType. This overrides only the Geometry
    // section to add the Shape Type dropdown and show the active type's asset slot + local geometry;
    // everything else (Pose, Definition, Info, warning footer) is inherited unchanged. The
    // exact-type [CustomEditor] wins over the base's editorForChildClasses registration.
    [CustomEditor(typeof(PhysicsAreaPrimitive))]
    [CanEditMultipleObjects]
    internal sealed class PhysicsAreaBasicEditor : PhysicsAreaEditor
    {
        protected override VisualElement BuildGeometrySection(VisualElement root)
        {
            var geometryFoldout = CreateSection("Geometry", L10n.Tr("Geometry"), defaultExpanded: true);
            root.Add(geometryFoldout);
            var geometryContent = AddLockable(geometryFoldout);

            // Shape Type selects which local geometry and geometry asset are active.
            var shapeTypeProp = serializedObject.FindProperty(nameof(PhysicsAreaPrimitive.m_ShapeType));
            var shapeTypeField = new PropertyField(shapeTypeProp, L10n.Tr("Shape Type"))
            {
                tooltip = L10n.Tr("Which primitive shape this area generates.")
            };
            geometryContent.Add(shapeTypeField);

            // Build one Geometry Asset slot + local geometry per type, ONCE.
            // Switching type only toggles which container is visible (the TestShape reference pattern).
            var sections = new (PhysicsShape.ShapeType type, VisualElement container)[] { (PhysicsShape.ShapeType.Circle, BuildTypeSection(nameof(PhysicsAreaPrimitive.m_CircleAsset), nameof(PhysicsAreaPrimitive.m_CircleGeometry))), (PhysicsShape.ShapeType.Capsule, BuildTypeSection(nameof(PhysicsAreaPrimitive.m_CapsuleAsset), nameof(PhysicsAreaPrimitive.m_CapsuleGeometry))), (PhysicsShape.ShapeType.Polygon, BuildTypeSection(nameof(PhysicsAreaPrimitive.m_PolygonAsset), nameof(PhysicsAreaPrimitive.m_PolygonGeometry))), (PhysicsShape.ShapeType.Segment, BuildTypeSection(nameof(PhysicsAreaPrimitive.m_SegmentAsset), nameof(PhysicsAreaPrimitive.m_SegmentGeometry))), (PhysicsShape.ShapeType.ChainSegment, BuildTypeSection(nameof(PhysicsAreaPrimitive.m_ChainSegmentAsset), nameof(PhysicsAreaPrimitive.m_ChainSegmentGeometry))) };
            foreach (var (_, container) in sections)
                geometryContent.Add(container);

            UpdateVisibility();
            shapeTypeField.TrackPropertyValue(shapeTypeProp, _ => UpdateVisibility());

            return geometryContent;

            void UpdateVisibility()
            {
                var active = (PhysicsShape.ShapeType)shapeTypeProp.enumValueIndex;
                foreach (var (type, container) in sections)
                    container.style.display = type == active ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        // One type's section, built once: Geometry Asset slot, then the geometry panel.
        // Scale Radius now lives once in the shared Transformation foldout; its per-shape-type visibility is handled in OnInspectorBuilt.
        // No asset: the editable local geometry is flattened.
        // Asset assigned: the asset's local geometry, shown per the Geometry Display preference.
        // The per-asset TrackPropertyValue rebuild here is safe because it tracks the asset reference, not ShapeType (mirrors the primitive area editor).
        private VisualElement BuildTypeSection(string assetName, string localName)
        {
            var container = new VisualElement();
            var assetProp = serializedObject.FindProperty(assetName);
            var assetField = AddAssetSlot(container, assetProp, L10n.Tr("Geometry Asset"), localName, isGeometryAsset: true);

            var child = new VisualElement();
            container.Add(child);
            RebuildGeometryPanel(child, assetProp, localName);
            assetField.TrackPropertyValue(assetProp, _ => RebuildGeometryPanel(child, assetProp, localName));
            return container;
        }

        // The shared Transformation foldout always shows Scale Radius (this component's usesScaleRadius is fixed true).
        // Refine that here: hide it while the active shape type has no radius (Segment / ChainSegment), and track shape-type changes.
        protected override void OnInspectorBuilt()
        {
            if (m_TransformationScaleRadiusField == null)
                return;

            var shapeTypeProp = serializedObject.FindProperty(nameof(PhysicsAreaPrimitive.m_ShapeType));
            if (shapeTypeProp == null)
                return;

            void UpdateScaleRadiusVisibility()
            {
                var type = (PhysicsShape.ShapeType)shapeTypeProp.enumValueIndex;
                var hasRadius = type is PhysicsShape.ShapeType.Circle or PhysicsShape.ShapeType.Capsule or PhysicsShape.ShapeType.Polygon;
                m_TransformationScaleRadiusField.style.display = hasRadius ? DisplayStyle.Flex : DisplayStyle.None;
            }

            UpdateScaleRadiusVisibility();
            m_TransformationScaleRadiusField.TrackPropertyValue(shapeTypeProp, _ => UpdateScaleRadiusVisibility());
        }
    }
}
