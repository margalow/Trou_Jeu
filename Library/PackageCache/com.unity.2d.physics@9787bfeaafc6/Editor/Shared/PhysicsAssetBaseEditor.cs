using System.Linq;

using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    /// <summary>
    /// Inspector for every config-asset base type.
    /// The asset wraps a single <c>value</c> field, which Unity would otherwise draw under a redundant "Value" foldout.
    /// This editor draws the wrapped struct's child fields directly at the top level instead.
    /// Registered against the non-generic base so every concrete config and geometry asset inherits it (both generic hierarchies).
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsAssetBase{T}"/>.
    /// </remarks>
    [CustomEditor(typeof(PhysicsAssetBase), editorForChildClasses: true)]
    [CanEditMultipleObjects]
    internal sealed class PhysicsAssetBaseEditor : UnityEditor.Editor
    {
        // Build a flat container of the value struct's child fields.
        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();

            // The same shared-asset notice the components' Edit-mode panels carry, since editing here changes every user of the asset too.
            root.Add(PhysicsComponentEditor.CreateSharedAssetEditNote());

            // Serialized child names the asset hides from the flattened view (e.g. placement fields a component drives from the Transform, not the asset).
            var hidden = ((PhysicsAssetBase)target).hiddenValueFields;
            var value = serializedObject.FindProperty(PhysicsAssetBase.ValueFieldName);

            // Route through the shared builder so a value type with its own drawer (e.g. PolygonGeometry) is drawn via that drawer, not flattened past it.
            PhysicsComponentEditor.AddStructFields(root, value, hidden.ToArray());

            return root;
        }
    }
}
