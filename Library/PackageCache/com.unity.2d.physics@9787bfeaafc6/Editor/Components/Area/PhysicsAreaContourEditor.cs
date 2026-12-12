using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // The outline area builds many shapes from a contour group.
    // This overrides only the Geometry section to add the shared Output block above the contour group's asset slot and local editing.
    // Everything else (Pose, Definition, Info, warning footer) is inherited unchanged, including the rejected-shape Info field from the shared contour base.
    // The exact-type [CustomEditor] wins over the base's editorForChildClasses registration.
    // PhysicsAreaSprite has its own editor (PhysicsAreaSpriteEditor).
    [CustomEditor(typeof(PhysicsAreaContour))]
    [CanEditMultipleObjects]
    internal sealed class PhysicsAreaContourEditor : PhysicsAreaContourBaseEditor
    {
        // Add the contour-count Info field beside the shared rejected-shape one, since the contour list itself shows no count label.
        // The count is authored data, so it also refreshes on any edit to this component (covering contour add/delete while no shapes exist),
        // and on shape rebuilds (covering edits made through a shared asset, which change a different serialized object).
        protected override void OnInspectorBuilt()
        {
            base.OnInspectorBuilt();

            // The contour count leads the Info foldout, ahead of anything the shared bases added.
            AddInfoField(m_InfoFoldout, nameof(m_ContourCount)).SendToBack();

            void Refresh()
            {
                if (target is PhysicsAreaContour area)
                    m_ContourCount = area.activeGeometry?.contourCount ?? 0;
            }

            void OnShapeChanged(PhysicsArea _) => m_InfoFoldout.schedule.Execute(Refresh);

            m_InfoFoldout.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                if (target is PhysicsAreaContour area)
                {
                    area.ShapeCreated += OnShapeChanged;
                    area.ShapeDestroyed += OnShapeChanged;
                }

                Refresh();
            });
            m_InfoFoldout.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                if (target is PhysicsAreaContour area)
                {
                    area.ShapeCreated -= OnShapeChanged;
                    area.ShapeDestroyed -= OnShapeChanged;
                }
            });
            m_InfoFoldout.TrackSerializedObjectValue(serializedObject, _ => Refresh());
        }

        protected override VisualElement BuildGeometrySection(VisualElement root)
        {
            var geometryFoldout = CreateSection("Geometry", L10n.Tr("Geometry"), defaultExpanded: true);
            root.Add(geometryFoldout);
            var content = AddLockable(geometryFoldout);

            // Notice first, so a merged-vertices explanation sits above the geometry it is about.
            AddTooCloseVerticesNotice(content);

            // Output selects how the contour group is realized (filled polygons or a closed chain), with the settings that tune its decomposition.
            AddOutputSettings(content);

            // Geometry Asset slot, then the local contour group when no asset is assigned.
            // The contour group is shown via ContourGroupGeometryDrawer (a PropertyField on m_Geometry), not flattened.
            // This gives the local contour group the same purpose-built list UI as the asset.
            var assetProp = serializedObject.FindProperty(PhysicsArea.GeometryAssetFieldName);
            var localProp = serializedObject.FindProperty(PhysicsArea.GeometryFieldName);
            if (assetProp == null || localProp == null)
                return content;

            var assetField = AddAssetSlot(content, assetProp, L10n.Tr("Geometry Asset"), PhysicsArea.GeometryFieldName, isGeometryAsset: true);
            var child = new VisualElement();
            content.Add(child);
            RebuildContourLocal(child, assetProp);
            assetField.TrackPropertyValue(assetProp, _ => RebuildContourLocal(child, assetProp));

            return content;
        }

        // When no asset is assigned, shows the local contour group via its property drawer (PropertyField on m_Geometry), in the standard inline panel.
        // When an asset is assigned, shows the asset's contour group per the Geometry Display preference (hidden, read-only, or edited inline).
        // Select on the slot always navigates to the asset.
        private void RebuildContourLocal(VisualElement container, SerializedProperty assetProp)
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
                ApplyInlinePanelStyle(container, show: true);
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

            // The contours live in the asset, so the area is named explicitly: which contours are open and the scene selection sync belong to it, not to the asset.
            var assetObject = new SerializedObject(asset);
            var list = ContourGroupGeometryDrawer.CreateFields(assetObject.FindProperty(PhysicsAssetBase.ValueFieldName), readOnly: display == AssetPanelDisplay.View, owner: target as PhysicsAreaContour);
            list.Bind(assetObject);
            container.Add(list);
            ApplyInlinePanelStyle(container, show: true);
        }

        #region Internal

        // Editor-only copy of the active geometry's contour count, bound under Info.
        [SerializeField] private int m_ContourCount;

        #endregion
    }
}
