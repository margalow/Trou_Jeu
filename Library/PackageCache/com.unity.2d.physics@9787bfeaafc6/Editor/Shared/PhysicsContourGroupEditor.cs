using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Inspector for PhysicsContourGroupGeometry.
    // The contour list UI lives in ContourGroupGeometryDrawer, a property drawer on ContourGroupGeometry shared with PhysicsAreaContour's local m_Geometry.
    // This editor renders a PropertyField on the wrapped `value` so that drawer is used.
    // The alternative, the generic PhysicsAssetBaseEditor, would flatten `value` into its raw m_Contours array instead.
    [CustomEditor(typeof(PhysicsContourGroupGeometry))]
    internal sealed class PhysicsContourGroupEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();

            // The same shared-asset notice the components' Edit-mode panels carry, since editing here changes every user of the asset too.
            root.Add(PhysicsComponentEditor.CreateSharedAssetEditNote());

            var field = new PropertyField(serializedObject.FindProperty(PhysicsAssetBase.ValueFieldName), string.Empty);
            field.Bind(serializedObject);
            root.Add(field);
            return root;
        }
    }
}
