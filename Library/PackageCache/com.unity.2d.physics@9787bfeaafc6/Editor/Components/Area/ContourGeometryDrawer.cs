using UnityEditor;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Property drawer for a single ContourGeometry.
    // Routes through the shared ContourGeometryInspector builder, so a standalone contour edits identically to one in a group or a composite layer.
    [CustomPropertyDrawer(typeof(ContourGeometry))]
    internal sealed class ContourGeometryDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
            => ContourGeometryInspector.CreateFields(property);
    }
}
