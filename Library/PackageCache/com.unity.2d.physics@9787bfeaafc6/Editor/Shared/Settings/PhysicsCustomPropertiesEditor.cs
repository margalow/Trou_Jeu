using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // The custom editor for a PhysicsCustomProperties asset: the Name field, then the same editing pane the Package settings page hosts.
    // The pane stacks its two lists when the inspector is narrow, so the asset stays fully editable from here.
    // The entry list is a settings-level concept and does not appear; this inspector is already looking at one asset.
    [CustomEditor(typeof(PhysicsCustomProperties))]
    internal sealed class PhysicsCustomPropertiesEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();

            var nameProp = serializedObject.FindProperty(nameof(PhysicsCustomProperties.m_DisplayName));
            var nameField = new PropertyField(nameProp, L10n.Tr("Name"))
            {
                tooltip = L10n.Tr("An optional name for this asset, shown on the Package settings page and as the title of the component's Custom Properties section."),
                style =
                {
                    marginBottom = 6
                }
            };
            nameField.BindProperty(nameProp);
            root.Add(nameField);

            var pane = new PhysicsCustomPropertiesPane();
            pane.SetAsset((PhysicsCustomProperties)target);
            root.Add(pane);

            return root;
        }
    }
}
