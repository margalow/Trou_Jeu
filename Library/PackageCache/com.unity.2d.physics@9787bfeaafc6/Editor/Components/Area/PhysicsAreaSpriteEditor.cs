using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // The sprite area sources its contour group from a Sprite's physics outline(s).
    // This overrides only the Geometry section to add the source selector, the Sprite slot, and the Flip toggles; the Output selector and its settings come from the shared contour base.
    // In SpriteRenderer mode it also shows the Sprite Renderer Update selector (Off/Auto) and, when Off, the Read Sprite Renderer button.
    // Everything else (Pose, Definition, Info, warning footer) is inherited unchanged.
    // The exact-type [CustomEditor] wins over the base's editorForChildClasses registration.
    [CustomEditor(typeof(PhysicsAreaSprite))]
    [CanEditMultipleObjects]
    internal sealed class PhysicsAreaSpriteEditor : PhysicsAreaContourBaseEditor
    {
        protected override VisualElement BuildGeometrySection(VisualElement root)
        {
            var geometryFoldout = CreateSection("Geometry", L10n.Tr("Geometry"), defaultExpanded: true);
            root.Add(geometryFoldout);
            var content = AddLockable(geometryFoldout);

            // Notice first, so a merged-vertices explanation sits above the geometry it is about.
            AddTooCloseVerticesNotice(content);

            // Sprite Source selects where the sprite comes from; Output selects how its outline(s) are realized.
            var sourceProp = serializedObject.FindProperty(nameof(PhysicsAreaSprite.m_SpriteSource));
            var updateProp = serializedObject.FindProperty(nameof(PhysicsAreaSprite.m_SpriteRendererUpdate));
            var spriteField = new PropertyField(serializedObject.FindProperty(nameof(PhysicsAreaSprite.m_Sprite)), L10n.Tr("Sprite"))
            {
                tooltip = L10n.Tr("The sprite whose outline defines this area's shapes.")
            };
            var updateField = new PropertyField(updateProp, L10n.Tr("Sprite Renderer Update"))
            {
                tooltip = L10n.Tr("Whether the area follows the Sprite Renderer's sprite in real time (Auto), or only when Read Sprite Renderer is pressed (Off).")
            };
            var flipRow = CreateFlipRow();

            // Reads the geometry and flip from the Sprite Renderer now.
            // Only useful in Off mode; Auto follows every swap automatically.
            var readButton = new Button
            {
                text = L10n.Tr("Read Sprite Renderer"),
                tooltip = L10n.Tr("Re-read this area's geometry and flip from the Sprite Renderer now.")
            };
            readButton.clicked += () =>
            {
                foreach (var t in targets)
                    (t as PhysicsArea)?.ApplyGeometry();

                RepaintAllViews();
            };
            var readRow = CreateValueColumnRow(readButton);

            content.Add(new PropertyField(sourceProp, L10n.Tr("Sprite Source"))
            {
                tooltip = L10n.Tr("Where the sprite outline comes from: the Sprite Renderer on this GameObject, or an explicit sprite.")
            });
            content.Add(spriteField);
            content.Add(updateField);
            content.Add(flipRow);
            content.Add(readRow);
            AddOutputSettings(content);

            // The explicit Sprite slot is only meaningful for the Custom source; the Sprite Renderer Update selector only for the SpriteRenderer source.
            // The Flip toggles are shown only for Custom, where they are editable; the SpriteRenderer source takes its flip straight from the renderer, so they are hidden.
            // The Read Sprite Renderer button is shown only for the SpriteRenderer source in Off mode (Auto follows swaps automatically, Custom applies its own field edits).
            // Build once and toggle display/enabled from the source and update values; never rebuild/re-Bind inside the callback (the editor pattern).
            void UpdateSourceFieldsVisibility()
            {
                var custom = sourceProp.enumValueIndex == (int)PhysicsAreaSprite.SpriteSourceType.Custom;
                var spriteRenderer = !custom;
                var off = updateProp.enumValueIndex == (int)PhysicsAreaSprite.SpriteRendererUpdateType.Off;

                spriteField.style.display = custom ? DisplayStyle.Flex : DisplayStyle.None;
                updateField.style.display = spriteRenderer ? DisplayStyle.Flex : DisplayStyle.None;
                flipRow.style.display = custom ? DisplayStyle.Flex : DisplayStyle.None;
                readRow.style.display = spriteRenderer && off ? DisplayStyle.Flex : DisplayStyle.None;
            }

            UpdateSourceFieldsVisibility();
            content.TrackPropertyValue(sourceProp, _ => UpdateSourceFieldsVisibility());
            content.TrackPropertyValue(updateProp, _ => UpdateSourceFieldsVisibility());

            return content;
        }

        // Both Flip toggles share one row, matching the SpriteRenderer's "Flip [ ] X [ ] Y" layout.
        // The X toggle is a real aligned field carrying the "Flip" prefix label.
        // Only an actual BaseField gets the inspector label-width sync, so X must be a Toggle (not a plain element).
        // Its checkbox-then-letter is shown via the toggle text.
        // The Y toggle follows immediately, label-less.
        // The toggles bind by path (the inspector binds the whole hierarchy to the target's serializedObject).
        private static VisualElement CreateFlipRow()
        {
            var row = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row
                }
            };

            var flipX = new Toggle(L10n.Tr("Flip"))
            {
                text = L10n.Tr("X"),
                bindingPath = nameof(PhysicsAreaSprite.m_FlipX)
            };
            flipX.AddToClassList(BaseField<bool>.alignedFieldUssClassName);
            flipX.style.flexGrow = 0;
            flipX.style.flexShrink = 0;
            row.Add(flipX);

            var flipY = new Toggle
            {
                text = L10n.Tr("Y"),
                bindingPath = nameof(PhysicsAreaSprite.m_FlipY)
            };
            flipY.style.marginLeft = 8;
            row.Add(flipY);

            return row;
        }
    }
}
