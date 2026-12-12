using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Property drawer for a shape's SurfaceMaterial, applied wherever the material is shown: a component's inline definition panel, the PhysicsSurfaceMaterial override asset, and the definition asset.
    // It lays the material's fields out like the default drawer, but gives Custom Color a trailing "Clear" button.
    // A transparent Custom Color is how the renderer signals "no custom color", so Clear resets the shape to its default draw color.
    [CustomPropertyDrawer(typeof(PhysicsShape.SurfaceMaterial))]
    internal sealed class SurfaceMaterialDrawer : PropertyDrawer
    {
        // Shared builder returning the material's fields flat (no wrapping foldout), so a caller can embed them or let CreatePropertyGUI wrap them.
        // Mirrors the CreateFields pattern the geometry and filter drawers use.
        private static VisualElement CreateFields(SerializedProperty property)
        {
            var container = new VisualElement();

            var iterator = property.Copy();
            var end = iterator.GetEndProperty();
            if (iterator.NextVisible(enterChildren: true))
            {
                do
                {
                    if (SerializedProperty.EqualContents(iterator, end))
                        break;

                    // Custom Color is the material's only Color field, so it is the one that gets the Clear button; everything else is a plain row.
                    if (iterator.propertyType == SerializedPropertyType.Color)
                        container.Add(CreateCustomColorField(iterator.Copy()));
                    else
                        container.Add(new PropertyField(iterator));
                } while (iterator.NextVisible(enterChildren: false));
            }

            return container;
        }

        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            // Preserve the default struct look: a foldout titled with the field name, holding the fields.
            // The view data key is this drawer's own type, matching every physics property drawer, so all of them persist their expansion the same way.
            var root = new VisualElement();
            var foldout = new Foldout
            {
                text = property.displayName,
                value = false,
                viewDataKey = typeof(SurfaceMaterialDrawer).ToString()
            };
            root.Add(foldout);
            foldout.Add(CreateFields(property));
            return root;
        }

        // The Custom Color field with a trailing "Clear" button that resets it to a transparent color (the renderer's "no custom color").
        // The button is enabled only when there is a color to clear.
        // Internal so the pinned "custom component properties" panel can reuse it when it surfaces the custom color on its own, outside this drawer.
        internal static VisualElement CreateCustomColorField(SerializedProperty colorProperty)
        {
            // Re-resolve the color by path at click and refresh time so the row survives an undo or a serialized-object rebuild.
            var serializedObject = colorProperty.serializedObject;
            var path = colorProperty.propertyPath;

            var row = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    alignItems = Align.Center
                }
            };

            var field = new PropertyField(colorProperty)
            {
                style =
                {
                    flexGrow = 1
                }
            };
            row.Add(field);

            var clear = new Button(() =>
            {
                var color = serializedObject.FindProperty(path);
                if (color == null)
                    return;

                color.colorValue = Color.clear;
                serializedObject.ApplyModifiedProperties();
            })
            {
                text = L10n.Tr("Clear"),
                tooltip = L10n.Tr("Reset the custom draw color so the shape uses its default color."),
                style =
                {
                    marginLeft = 4
                }
            };
            row.Add(clear);

            // Gray the button out when the color is already clear, so it only offers an action when there is one.
            void RefreshEnabled()
            {
                var color = serializedObject.FindProperty(path);
                clear.SetEnabled(color != null && color.colorValue != Color.clear);
            }

            RefreshEnabled();
            field.TrackPropertyValue(colorProperty, _ => RefreshEnabled());

            return row;
        }
    }
}
