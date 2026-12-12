using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // The path area authors an open polyline realized as connected chain-segment shapes.
    // The Geometry section shows the Geometry Asset slot and the numbered vertex list (via PathGeometryDrawer, whose header carries the CW/CCW winding badge).
    // The exact-type [CustomEditor] wins over the base's editorForChildClasses registration.
    [CustomEditor(typeof(PhysicsAreaPath))]
    [CanEditMultipleObjects]
    internal sealed class PhysicsAreaPathEditor : PhysicsAreaEditor
    {
        protected override VisualElement BuildGeometrySection(VisualElement root)
        {
            var assetProp = serializedObject.FindProperty(PhysicsArea.GeometryAssetFieldName);
            var localProp = serializedObject.FindProperty(PhysicsArea.GeometryFieldName);
            if (assetProp == null || localProp == null)
                return null;

            var foldout = CreateSection("Geometry", L10n.Tr(((PhysicsArea)target).areaSectionTitle), defaultExpanded: true);
            root.Add(foldout);
            var content = AddLockable(foldout);

            // Geometry Asset slot, then the local vertex list (shown via PathGeometryDrawer) when no asset is assigned.
            var assetField = AddAssetSlot(content, assetProp, L10n.Tr("Geometry Asset"), PhysicsArea.GeometryFieldName, isGeometryAsset: true);

            var localPanel = new VisualElement();
            content.Add(localPanel);
            RebuildLocal(localPanel, assetProp, localProp);
            assetField.TrackPropertyValue(assetProp, _ => RebuildLocal(localPanel, assetProp, localProp));

            return content;
        }

        // Shows the local vertex list when no asset is assigned, or the asset's own vertex list per the Geometry Display preference (hidden, read-only, or edited inline).
        // With an asset assigned and the panel shown, the winding badge keeps its own row above the asset's list: the winding is component state (which side collides), not asset content, so the asset's own list header cannot carry it.
        private void RebuildLocal(VisualElement container, SerializedProperty assetProp, SerializedProperty localProp)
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
                var field = new PropertyField(localProp, string.Empty);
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

            // The component's own badge row, identical to the one the local vertex list carries in its header.
            var clockwiseProp = serializedObject.FindProperty(PhysicsAreaPath.ClockwiseFieldName);
            if (clockwiseProp != null)
            {
                var windingRow = new VisualElement
                {
                    style =
                    {
                        flexDirection = FlexDirection.Row,
                        justifyContent = Justify.FlexEnd,
                        marginTop = 2,
                        marginBottom = 2
                    }
                };
                windingRow.Add(PathGeometryDrawer.MakeClockwiseButton(clockwiseProp));
                container.Add(windingRow);
            }

            var assetObject = new SerializedObject(asset);
            var list = PathGeometryDrawer.CreateFields(assetObject.FindProperty(PhysicsAssetBase.ValueFieldName), readOnly: display == AssetPanelDisplay.View, owner: target as PhysicsAreaPath);
            list.Bind(assetObject);
            container.Add(list);
            ApplyInlinePanelStyle(container, show: true, paddingLeft: 8);
        }
    }
}
