using UnityEditor;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Renders the mirror's polygon through the shared PolygonGeometry field builder: flat, and with no script field.
    [CustomEditor(typeof(GeometryMirror))]
    internal sealed class GeometryMirrorEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
            => PolygonGeometryInspector.CreateFields(serializedObject.FindProperty(nameof(GeometryMirror.polygon)));
    }
}
