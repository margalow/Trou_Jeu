using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // The "Draw Override" section of the Preferences page: the Editor draw override that replaces the draw settings of every world while it is enabled.
    // The engine owns the override itself (PhysicsDrawOverride: the state, its persistence and its effect on drawing); this page only edits it through that public API.
    // A user could build the identical page themselves with the same API.
    internal static partial class PhysicsGeometryToolPreferences
    {
        // An editable copy of the override state, so the page can use PropertyField and the Editor's own drawers for the enums and the color set rather than hand-building every control.
        // Read copies the override into the fields; Write copies the fields back through the public API.
        private sealed class DrawOverrideSettingsObject : ScriptableObject
        {
            public void Read()
            {
                var settings = PhysicsDrawOverride.settings;

                enabled = PhysicsDrawOverride.enabled;
                overrideOptions = settings.overrideOptions;
                drawOptions = settings.drawOptions;
                drawFillOptions = settings.drawFillOptions;
                drawContactType = settings.drawContactType;
                drawFilter = settings.drawFilter;
                drawTarget = settings.drawTarget;
                drawThickness = settings.drawThickness;
                drawFillAlpha = settings.drawFillAlpha;
                drawPointScale = settings.drawPointScale;
                drawNormalScale = settings.drawNormalScale;
                drawForceScale = settings.drawForceScale;
                drawAtTransform = settings.drawAtTransform;
                drawColors = settings.drawColors;
            }

            // Writes only what differs, so the refresh that follows an external change does not write the same values straight back.
            public void Write()
            {
                var settings = PhysicsDrawOverride.settings;
                settings.overrideOptions = overrideOptions;
                settings.drawOptions = drawOptions;
                settings.drawFillOptions = drawFillOptions;
                settings.drawContactType = drawContactType;
                settings.drawFilter = drawFilter;
                settings.drawTarget = drawTarget;
                settings.drawThickness = drawThickness;
                settings.drawFillAlpha = drawFillAlpha;
                settings.drawPointScale = drawPointScale;
                settings.drawNormalScale = drawNormalScale;
                settings.drawForceScale = drawForceScale;
                settings.drawAtTransform = drawAtTransform;
                settings.drawColors = drawColors;

                if (!settings.Equals(PhysicsDrawOverride.settings))
                    PhysicsDrawOverride.settings = settings;

                if (enabled != PhysicsDrawOverride.enabled)
                    PhysicsDrawOverride.enabled = enabled;
            }

            public bool enabled;
            public PhysicsDrawOverride.OverrideOptions overrideOptions;
            public PhysicsWorld.DrawOptions drawOptions;
            public PhysicsWorld.DrawFillOptions drawFillOptions;
            public PhysicsWorld.DrawContactType drawContactType;
            public PhysicsWorld.IgnoreFilter drawFilter;
            public PhysicsWorld.DrawTarget drawTarget;
            [Range(1f, 10f)] public float drawThickness;
            [Range(0f, 1f)] public float drawFillAlpha;
            [Range(0.001f, 10f)] public float drawPointScale;
            [Range(0.0001f, 10f)] public float drawNormalScale;
            [Range(0.0001f, 10f)] public float drawForceScale;
            public bool drawAtTransform;
            public PhysicsWorld.DrawColors drawColors;
        }

        // Builds the Draw Override foldout.
        // Every control binds to a DrawOverrideSettingsObject; a change writes through PhysicsDrawOverride, and a change made elsewhere (tooling, a script) is read back into the controls.
        // The holder lives until the page deactivates (ReleaseDrawOverride), never just until the foldout detaches: a docked window detaches its content on every tab switch,
        // and destroying the bound object then leaves the fields with a released binding that throws on the next interaction.
        private static Foldout BuildDrawOverrideFoldout()
        {
            ReleaseDrawOverride();

            // DontSave rather than HideAndDontSave: that one includes NotEditable, which makes the binding grey out every field bound to the object.
            var holder = ScriptableObject.CreateInstance<DrawOverrideSettingsObject>();
            holder.hideFlags = HideFlags.DontSave;
            holder.Read();
            s_DrawOverrideHolder = holder;

            var serializedObject = new SerializedObject(holder);

            var foldout = new Foldout
            {
                text = L10n.Tr("Draw Override"),
                value = EditorPrefs.GetBool(DrawOverrideExpandedKey, false)
            };
            PhysicsComponentEditor.SetFoldoutTooltip(foldout, L10n.Tr("Replace the draw settings of every physics world with your own while editing. Nothing in the project or on any world changes; only what you see is drawn differently."));
            foldout.RegisterValueChangedCallback(e =>
            {
                // Only this foldout's own state is saved; a change from the Enabled or Draw At Transform toggle inside it bubbles up here too.
                if (e.target == foldout)
                    EditorPrefs.SetBool(DrawOverrideExpandedKey, e.newValue);
            });

            var enabled = MakeField(nameof(DrawOverrideSettingsObject.enabled), "Enabled", "Turn the override on. While off, every world draws with its own settings and the values below are kept for next time.");
            var overrideOptions = MakeField(nameof(DrawOverrideSettingsObject.overrideOptions), "Overrides", "Which of the values below replace each world's own. Hide With Gizmos hides all physics drawing in a Scene or Game view whose Gizmos button is off.");

            // The value fields, each paired with the option that turns it on.
            var valueFields = new List<(PropertyField field, PhysicsDrawOverride.OverrideOptions option)>
            {
                (MakeField(nameof(DrawOverrideSettingsObject.drawOptions), "Draw Options", "What gets drawn: bodies, shapes, joints, contacts and so on."), PhysicsDrawOverride.OverrideOptions.DrawOptions),
                (MakeField(nameof(DrawOverrideSettingsObject.drawFillOptions), "Draw Fill Options", "How shape geometry is filled: interior, outline and orientation."), PhysicsDrawOverride.OverrideOptions.DrawFillOptions),
                (MakeField(nameof(DrawOverrideSettingsObject.drawContactType), "Draw Contact Type", "Where each contact point is drawn."), PhysicsDrawOverride.OverrideOptions.DrawContactType),
                (MakeField(nameof(DrawOverrideSettingsObject.drawFilter), "Draw Filter", "Kinds of body and shape left out of the drawing."), PhysicsDrawOverride.OverrideOptions.DrawFilter),
                (MakeField(nameof(DrawOverrideSettingsObject.drawTarget), "Draw Target", "Which views the worlds draw into: Scene view, Game view or both."), PhysicsDrawOverride.OverrideOptions.DrawTarget),
                (MakeField(nameof(DrawOverrideSettingsObject.drawThickness), "Draw Thickness", "Outline and orientation line thickness."), PhysicsDrawOverride.OverrideOptions.DrawThickness),
                (MakeField(nameof(DrawOverrideSettingsObject.drawFillAlpha), "Draw Fill Alpha", "Transparency of the shape interior fill."), PhysicsDrawOverride.OverrideOptions.DrawFillAlpha),
                (MakeField(nameof(DrawOverrideSettingsObject.drawPointScale), "Draw Point Scale", "Size of drawn points."), PhysicsDrawOverride.OverrideOptions.DrawPointScale),
                (MakeField(nameof(DrawOverrideSettingsObject.drawNormalScale), "Draw Normal Scale", "Length of drawn contact normals."), PhysicsDrawOverride.OverrideOptions.DrawNormalScale),
                (MakeField(nameof(DrawOverrideSettingsObject.drawForceScale), "Draw Force Scale", "Length of drawn contact forces."), PhysicsDrawOverride.OverrideOptions.DrawForceScale),
                (MakeField(nameof(DrawOverrideSettingsObject.drawAtTransform), "Draw At Transform", "Draw bodies at their Transform's pose rather than their simulated pose."), PhysicsDrawOverride.OverrideOptions.DrawAtTransform),
                (MakeField(nameof(DrawOverrideSettingsObject.drawColors), "Draw Colors", "Colors used to draw bodies, shapes, joints and contacts."), PhysicsDrawOverride.OverrideOptions.DrawColors)
            };

            foldout.Add(enabled);
            foldout.Add(overrideOptions);

            foreach (var (field, _) in valueFields)
                foldout.Add(field);

            foldout.Bind(serializedObject);
            foldout.TrackSerializedObjectValue(serializedObject, _ =>
            {
                holder.Write();
                RefreshEnabled();
            });

            // Follow external changes only while on screen; a tab switch detaches and reattaches the page's content.
            foldout.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                PhysicsDrawOverride.changed += OnChanged;
                OnChanged();
            });
            foldout.RegisterCallback<DetachFromPanelEvent>(_ => PhysicsDrawOverride.changed -= OnChanged);

            RefreshEnabled();

            return foldout;

            #region Locals

            PropertyField MakeField(string propertyName, string label, string tooltip)
            {
                var field = new PropertyField(serializedObject.FindProperty(propertyName), L10n.Tr(label))
                {
                    tooltip = L10n.Tr(tooltip)
                };

                return field;
            }

            // A value field is only editable while the override is on and that value is selected, so the page shows which values are in effect.
            void RefreshEnabled()
            {
                overrideOptions.SetEnabled(holder.enabled);

                foreach (var (field, option) in valueFields)
                    field.SetEnabled(holder.enabled && (holder.overrideOptions & option) != 0);
            }

            void OnChanged()
            {
                if (holder == null)
                    return;

                holder.Read();
                serializedObject.Update();
                RefreshEnabled();
            }

            #endregion
        }

        // Turns the override off and puts its values back to the defaults, as part of the page's Reset Preferences.
        private static void ResetDrawOverride()
        {
            PhysicsDrawOverride.enabled = false;
            PhysicsDrawOverride.settings = PhysicsDrawOverride.defaultSettings;
        }

        // Destroys the page's holder object when the page deactivates, or before a rebuild replaces it.
        private static void ReleaseDrawOverride()
        {
            if (s_DrawOverrideHolder == null)
                return;

            Object.DestroyImmediate(s_DrawOverrideHolder);
            s_DrawOverrideHolder = null;
        }

        #region Internal

        // EditorPrefs key for the Draw Override foldout's open/closed state.
        private const string DrawOverrideExpandedKey = PrefsPrefix + "DrawOverrideExpanded";

        // The object the Draw Override controls bind to while the Preferences page is active; null otherwise.
        [AutoStaticsCleanup] private static DrawOverrideSettingsObject s_DrawOverrideHolder;

        #endregion
    }
}
