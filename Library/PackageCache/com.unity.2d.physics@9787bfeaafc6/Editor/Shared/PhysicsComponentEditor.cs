using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Shared base for the Physics component editors (Simulation, Pose, Area). Provides the common
    // UI Toolkit scaffolding so every component reads consistently:
    //  - play-mode greying of authoring containers, while foldout toggles and live Info stay live,
    //  - an asset slot + Select builder, and local-struct flattening,
    //  - a throttled live-Info refresh driven by PostSimulate, and Info field binding.
    internal abstract partial class PhysicsComponentEditor : UnityEditor.Editor
    {
        // SerializedObject of THIS editor, used to bind the live Info fields declared on the editor.
        protected SerializedObject editorObject { get; private set; }

        protected virtual void OnEnable()
        {
            PhysicsEvents.PostSimulate += OnPostSimulate;
            s_PlayModeChanged += ApplyPlayModeLock;
            PhysicsPlayModeEditPrefs.Changed += ApplyPlayModeLock;
        }

        protected virtual void OnDisable()
        {
            PhysicsEvents.PostSimulate -= OnPostSimulate;
            s_PlayModeChanged -= ApplyPlayModeLock;
            PhysicsPlayModeEditPrefs.Changed -= ApplyPlayModeLock;
        }

        [OnEnteringPlayMode, OnExitingPlayMode]
        private static void OnPlayModeChanged() => s_PlayModeChanged?.Invoke();

        // Code reload may not run OnDisable on every live editor, so drop any stale handlers to avoid invoking destroyed instances after the reload.
        [OnCodeUnloading]
        private static void OnCodeUnloading()
        {
            s_PlayModeChanged = null;
            PhysicsCustomProperties.ClearSubscribers();
            PhysicsPlayModeEditPrefs.ClearSubscribers();
        }

        // Per-build setup: a fresh editor SerializedObject and a cleared lockable list.
        // Call first in CreateInspectorGUI, before adding any lockable containers.
        protected void BeginInspector()
        {
            editorObject = new SerializedObject(this);
            m_Lockable.Clear();
        }

        // Which play-mode editing preference this component answers to.
        // None means it is never editable during play, whatever the user has opted into.
        protected virtual PhysicsPlayModeEditPrefs.PlayModeEditTargets playModeEditTarget => PhysicsPlayModeEditPrefs.PlayModeEditTargets.None;

        // Gray the registered authoring containers during play; foldout toggles / live Info stay live.
        // The "Play Mode Edit" preference lets a user opt into editing a kind of component while playing, the same as in edit mode.
        // An editor that also shows or hides fields by play state overrides this to refresh them alongside the graying.
        protected virtual void ApplyPlayModeLock()
        {
            var enabled = PhysicsPlayModeEditPrefs.AllowsEdit(playModeEditTarget);
            foreach (var element in m_Lockable)
                element?.SetEnabled(enabled);
        }

        // Create a child container, register it for play-mode greying, and return it.
        protected VisualElement AddLockable(VisualElement parent)
        {
            var container = new VisualElement();
            parent.Add(container);
            m_Lockable.Add(container);
            return container;
        }

        // Accumulate time and report whether the live Info should refresh now.
        // Always refreshes while paused so single-stepping shows fresh values.
        protected bool ThrottleInfo(float deltaTime)
        {
            m_InfoUpdateTime += deltaTime;
            if (!EditorApplication.isPaused && m_InfoUpdateTime < InfoUpdatePeriod)
                return false;
            m_InfoUpdateTime = 0f;
            return true;
        }

        // Create a section foldout whose expand/collapse state is persisted (and resettable) via PhysicsInspectorPrefs.
        // The id is suffixed with the editor type so different editors don't collide on the same section name.
        protected Foldout CreateSection(string id, string text, bool defaultExpanded)
        {
            var fullId = $"{GetType().Name}.{id}";
            var foldout = new Foldout
            {
                text = text,
                value = PhysicsInspectorPrefs.GetExpanded(fullId, defaultExpanded)
            };
            SetFoldoutTooltip(foldout, SectionTooltip(id));
            foldout.RegisterValueChangedCallback(evt =>
            {
                // Ignore events bubbling up from nested foldouts; only persist this foldout's own state.
                if (evt.target == foldout)
                    PhysicsInspectorPrefs.SetExpanded(fullId, foldout.value);
            });
            return foldout;
        }

        // Show or clear a notice icon on a section header, so a collapsed section still says something inside it needs attention.
        // A section can carry several notices at once, each identified by its own key, and the header shows the most severe of them.
        // Passing null for severity clears that key's notice.
        protected static void SetSectionNotice(Foldout foldout, string key, HelpBoxMessageType? severity)
        {
            var header = foldout?.Q<Toggle>();
            if (header == null)
                return;

            // The icon lives at the end of the header row, built on first use and reused after that.
            var icon = header.Q<Image>(SectionNoticeIconName);
            if (icon == null)
            {
                icon = new Image
                {
                    name = SectionNoticeIconName,
                    userData = new Dictionary<string, HelpBoxMessageType>(),
                    style =
                    {
                        width = 16,
                        height = 16,
                        marginLeft = 4,
                        marginRight = 2,
                        flexShrink = 0
                    }
                };

                // Pushes the icon to the right-hand end, away from the section title.
                icon.style.marginLeft = StyleKeyword.Auto;
                header.Add(icon);
            }

            var notices = (Dictionary<string, HelpBoxMessageType>)icon.userData;
            if (severity.HasValue)
                notices[key] = severity.Value;
            else
                notices.Remove(key);

            if (notices.Count == 0)
            {
                icon.style.display = DisplayStyle.None;
                return;
            }

            // Warning outranks info, so a section holding both reads as a warning and shows one icon rather than two.
            var warning = notices.ContainsValue(HelpBoxMessageType.Warning) || notices.ContainsValue(HelpBoxMessageType.Error);
            icon.image = EditorGUIUtility.IconContent(warning ? "console.warnicon" : "console.infoicon").image;
            icon.tooltip = warning ? L10n.Tr("Warning: expand this section to see it.") : L10n.Tr("Information: expand this section to see it.");
            icon.style.display = DisplayStyle.Flex;
        }

        // Describe a foldout, showing the description only while the foldout is collapsed.
        // The text goes on the header toggle rather than the foldout, since a tooltip on the foldout covers its whole expanded area and every child field that has none of its own inherits it.
        // Open, the tooltip would drop over the first fields inside, which is exactly where the user is reading once they have expanded the section, so it is cleared until the section closes again.
        internal static void SetFoldoutTooltip(Foldout foldout, string tooltip)
        {
            var header = foldout.Q<Toggle>();
            if (header == null)
                return;

            header.tooltip = foldout.value ? string.Empty : tooltip;
            foldout.RegisterValueChangedCallback(evt =>
            {
                // Ignore a bool change bubbling up from a nested foldout or a child toggle; only this foldout's own state decides.
                if (evt.target == foldout)
                    header.tooltip = foldout.value ? string.Empty : tooltip;
            });
        }

        // Gray a foldout's header to read as part of the disabled Info content, while leaving it interactive so it can still expand and collapse.
        // Disabled fields render at half opacity; matching that on the header keeps the look consistent.
        // Uses opacity, not SetEnabled, so the toggle stays interactive and can still expand and collapse.
        protected static void GreyFoldoutHeader(Foldout foldout)
        {
            var header = foldout.Q<Toggle>();
            if (header != null)
                header.style.opacity = 0.5f;
        }

        // Generic, role-level description shown as each standard foldout's tooltip.
        // Keyed by the stable section id so every section of a type reads the same.
        // Deliberately avoids concrete type names (family words like "area" are fine) so the text does not go stale.
        private static string SectionTooltip(string id) => id switch
        {
            "CustomProperties" => L10n.Tr("Properties chosen in the project's Custom Properties settings and surfaced here, so the ones you use most sit at the top."),
            "Dependency" => L10n.Tr("How this component finds the object it attaches to: automatically from the hierarchy, or an explicit reference."),
            "Properties" => L10n.Tr("Settings this component adds of its own, on top of the shared ones above."),
            "Definition" => L10n.Tr("Configuration values for this object, edited inline or loaded from a shared asset."),
            "Geometry" => L10n.Tr("The area's shape geometry, edited inline or loaded from a shared asset."),
            "Transformation" => L10n.Tr("An offset, rotation and scale applied to the geometry, on top of the GameObject's own Transform."),
            "Callbacks" => L10n.Tr("Optional callbacks you can wire to your own methods without writing a script."),
            "Overrides" => L10n.Tr("Optional overrides applied on top of the area's definition."),
            "Info" => L10n.Tr("Live, read-only values read back from the running simulation."),
            "Handle" => L10n.Tr("The underlying physics object's identity: whether it exists, and its world, index and generation."),
            "UserData" => L10n.Tr("Custom user data carried on this object; the physics system does not use it."),
            _ => string.Empty
        };

        // A read-only Info field bound to a property on this editor (live state mirrored from physics).
        // The parent is any container (an Info foldout, or the inspector root for a top-level indicator).
        // Returns the field so a caller can gate its live refresh on the field actually being visible.
        protected PropertyField AddInfoField(VisualElement parent, string propertyName)
        {
            var field = new PropertyField(editorObject.FindProperty(propertyName));
            field.SetEnabled(false);
            field.Bind(editorObject);
            parent.Add(field);
            return field;
        }

        // Add a persisted "Handle" sub-foldout at the top of an Info foldout, exposing the underlying physics object's identity.
        // Valid is the concrete object's isValid, color-coded green (true) / red (false); World/Index/Generation come from its PhysicsHandle.
        // Read isValid on the concrete object (e.g. PhysicsShape.isValid), never PhysicsHandle.isValid, whose meaning is only the handle-pool slot.
        // Returns an Action that refreshes the rows from the getters.
        // Handle identity and validity change only when the object is created or destroyed, so call the returned Action on those events, not every frame.
        protected Action AddHandleInfo(VisualElement infoFoldout, Func<bool> getValid, Func<PhysicsHandle> getHandle)
            => BuildHandleInfo(infoFoldout, getValid, hasWorld: true, () => getHandle().world, () => getHandle().index, () => getHandle().generation);

        // As AddHandleInfo, but for a PhysicsWorld, which is itself a world and so has no World row.
        // Index and Generation come straight off the world, which has no PhysicsHandle.
        protected Action AddWorldHandleInfo(VisualElement infoFoldout, Func<bool> getValid, Func<int> getIndex, Func<int> getGeneration)
            => BuildHandleInfo(infoFoldout, getValid, hasWorld: false, getWorld: null, getIndex, getGeneration);

        // Shared builder for the Handle sub-foldout used by AddHandleInfo and AddWorldHandleInfo.
        private Action BuildHandleInfo(VisualElement infoFoldout, Func<bool> getValid, bool hasWorld, Func<int> getWorld, Func<int> getIndex, Func<int> getGeneration)
        {
            var foldout = CreateSection("Handle", L10n.Tr("Handle"), defaultExpanded: false);
            GreyFoldoutHeader(foldout);

            // Valid: greyed label, but the value keeps its full-strength green/red so it stays readable (not dimmed like the rest).
            var validValue = new Label();
            var validField = new LabeledValueField(L10n.Tr("Valid"), validValue)
            {
                tooltip = L10n.Tr("Whether the underlying physics object currently exists.")
            };
            validField.Q<Label>(className: BaseField<bool>.labelUssClassName).SetEnabled(false);
            foldout.Add(validField);

            // World/Index/Generation sit in a single disabled content element, so they gray like the other read-only Info fields.
            var content = new VisualElement();
            content.SetEnabled(false);
            foldout.Add(content);

            var worldValue = hasWorld ? AddHandleValueRow(content, L10n.Tr("World"), L10n.Tr("The index of the world the object lives in.")) : null;
            var indexValue = AddHandleValueRow(content, L10n.Tr("Index"), L10n.Tr("The object's slot index within its world."));
            var generationValue = AddHandleValueRow(content, L10n.Tr("Generation"), L10n.Tr("The generation that distinguishes a reused slot from a previous occupant."));

            infoFoldout.Insert(0, foldout);

            return () =>
            {
                var valid = getValid();
                validValue.text = valid ? L10n.Tr("True") : L10n.Tr("False");
                validValue.style.color = valid ? ValidValueColor : InvalidValueColor;
                if (worldValue != null)
                    worldValue.value = getWorld().ToString();
                indexValue.value = getIndex().ToString();
                generationValue.value = getGeneration().ToString();
            };
        }

        // A read-only Handle row: a label and a read-only text field in the dark input box, matching the other Info rows.
        // The caller's content block is disabled, so the row grays with the rest of the foldout.
        private static TextField AddHandleValueRow(VisualElement parent, string label, string tooltip)
        {
            var value = new TextField
            {
                isReadOnly = true
            };
            var field = new LabeledValueField(label, value)
            {
                tooltip = tooltip
            };
            parent.Add(field);
            return value;
        }

        // Called after each simulation step; refresh cached live state if the Info foldout is open.
        protected abstract void OnPostSimulate(PhysicsWorld world, float deltaTime);

        // Force every editor view (Scene AND Game) to redraw now.
        // A geometry/shape change only shows on the next view repaint, which otherwise waits for a mouse move.
        // The Game view in particular does not follow SceneView.RepaintAll().
        // Call this after a manual Apply*/Refresh* that changes what the world draws.
        protected static void RepaintAllViews() => UnityEditorInternal.InternalEditorUtility.RepaintAllViews();

        // Place content (e.g. a Button) in the inspector value column, aligned under the field above it, rather than spanning the full inspector width.
        // Returns the wrapper to add and to toggle for display.
        protected static VisualElement CreateValueColumnRow(VisualElement content)
        {
            // Fill the value column: a Button's own .unity-button style sets flex-grow 0, which wins over the input class.
            // The inline style is needed to make the content stretch to the right like a value field.
            content.style.flexGrow = 1;
            return new ValueColumnField(content);
        }

        // A BaseField used only for layout: a blank (non-empty) label keeps the label element so the inspector's label-width alignment runs.
        // The hosted content becomes the input, so it fills the value column.
        // An empty/null label would remove the label element and collapse the column, so the single space matters.
        private sealed class ValueColumnField : BaseField<bool>
        {
            public ValueColumnField(VisualElement content) : base(" ", content) => AddToClassList(alignedFieldUssClassName);
        }

        // A read-only aligned field showing a real label and a custom value element (e.g. a color-coded Label).
        // Like ValueColumnField but with a real label, so it sits under the inspector's label column with the value beside it.
        private sealed class LabeledValueField : BaseField<bool>
        {
            public LabeledValueField(string label, VisualElement content) : base(label, content) => AddToClassList(alignedFieldUssClassName);
        }

        // The single source of truth for the package's panel and card styling.
        // Every rounded panel, card, and HelpBox border in the package reads PanelBorderColor; change it here to restyle them all.
        // PanelBackgroundColor is the faint translucent fill shared by the inline panels.
        internal static readonly Color PanelBorderColor = new(0.5f, 0.5f, 0.5f, 0.40f);
        internal static readonly Color PanelBackgroundColor = new(0.5f, 0.5f, 0.5f, 0.10f);

        // Greens/reds chosen to read against both the light and dark editor themes, for an Info foldout's True/False value.
        private static readonly Color ValidValueColor = new(0.36f, 0.78f, 0.36f);
        private static readonly Color InvalidValueColor = new(0.86f, 0.36f, 0.32f);

        // The corner radius shared by every panel and card.
        internal const float PanelCornerRadius = 4f;

        // Load and attach the reorderable card-list stylesheet, which neutralises the ListView item hover tint.
        // The hover highlight spans the whole row and reads badly behind a bordered, multi-field card.
        // The stylesheet is scoped to the list's own subtree; AssetDatabase caches the load, so calling this per inspector build is cheap.
        internal static void ApplyCardListStyle(ListView list)
        {
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>("Packages/com.unity.2d.physics/Editor/Shared/StyleSheets/PhysicsReorderableCardList.uss");
            if (sheet != null)
                list.styleSheets.Add(sheet);
        }

        // Load and attach the vertex-list stylesheet, which keeps the selected row in the focused highlight color while the list is unfocused.
        // The selected row usually echoes a scene-view vertex grab, so the Scene view holds window focus and the stock unfocused grey reads as barely selected.
        internal static void ApplyVertexListStyle(ListView list)
        {
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>("Packages/com.unity.2d.physics/Editor/Shared/StyleSheets/PhysicsVertexList.uss");
            if (sheet != null)
                list.styleSheets.Add(sheet);
        }

        // Apply the standard rounded border (PanelBorderColor, width 1, PanelCornerRadius) to a list-card or panel.
        // The single place the card border treatment is defined, so the list-card drawers all match.
        internal static void ApplyCardBorder(VisualElement element)
        {
            element.style.borderTopWidth = element.style.borderBottomWidth =
                element.style.borderLeftWidth = element.style.borderRightWidth = 1;
            element.style.borderTopColor = element.style.borderBottomColor =
                element.style.borderLeftColor = element.style.borderRightColor = PanelBorderColor;
            element.style.borderTopLeftRadius = element.style.borderTopRightRadius =
                element.style.borderBottomLeftRadius = element.style.borderBottomRightRadius = PanelCornerRadius;
        }

        // Append the multi-simulation notice: an info box shown while a multi-edit's targets resolve to different simulation worlds, which the editing tools refuse to enter.
        // Re-evaluated on a slow poll, since the resolution can change without any of this inspector's own properties changing (a pose or simulation edited elsewhere).
        // Does nothing on a single-target inspector, which can never span worlds.
        protected void AppendMultiWorldNotice(VisualElement root)
        {
            if (targets.Length < 2)
                return;

            var notice = new HelpBox(L10n.Tr("Multi-object editing across different simulations isn't supported."), HelpBoxMessageType.Info);
            ApplyHelpBoxPanelStyle(notice);
            notice.style.marginTop = 4;
            notice.style.marginBottom = 8;
            notice.style.display = DisplayStyle.None;
            root.Add(notice);

            Refresh();
            notice.schedule.Execute(Refresh).Every(500);

            void Refresh() => notice.style.display = PhysicsProxyWorld.SpansWorlds(targets) ? DisplayStyle.Flex : DisplayStyle.None;
        }

        // Apply the shared rounded-panel border style to a HelpBox.
        // All warning and info HelpBoxes use this so they have a consistent look.
        // Margins are not set here; each call site controls its own spacing.
        // Internal, not protected, so shared UI builders that are not editors themselves (see CompositeDrivenNote) can reuse the same style.
        internal static void ApplyHelpBoxPanelStyle(HelpBox help)
        {
            help.style.borderTopColor = PanelBorderColor;
            help.style.borderBottomColor = PanelBorderColor;
            help.style.borderLeftColor = PanelBorderColor;
            help.style.borderRightColor = PanelBorderColor;
            help.style.borderTopLeftRadius = PanelCornerRadius;
            help.style.borderTopRightRadius = PanelCornerRadius;
            help.style.borderBottomLeftRadius = PanelCornerRadius;
            help.style.borderBottomRightRadius = PanelCornerRadius;
        }

        // The notice shown at the top of any panel that edits a shared asset inline (the Edit display mode, and the asset's own inspector).
        // Internal, not protected, so shared UI builders that are not editors themselves can reuse it.
        internal static HelpBox CreateSharedAssetEditNote()
        {
            var help = new HelpBox(L10n.Tr("Editing a shared asset changes every component that uses it."), HelpBoxMessageType.Info);
            ApplyHelpBoxPanelStyle(help);
            help.style.marginBottom = 8;
            return help;
        }

        // A warning box for a component that searches for its own pose and found none, carrying a button that adds one to this GameObject.
        // Areas and constraints both hit this, but they do not share a base type (a constraint is not a PhysicsPoseProvider), so the shared piece lives here.
        // The caller passes the message, already localized, so it can name its own component.
        // The caller decides which of its targets still need a pose and how to re-resolve them afterwards; this only builds the box and wires the click.
        // Returns the box, hidden until the caller shows it.
        internal static HelpBox CreateAddPoseBox(string message, Action onAddPose)
        {
            var help = new HelpBox(message, HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(help);
            help.style.marginTop = 4;
            help.style.marginBottom = 8;
            help.style.display = DisplayStyle.None;

            var button = new Button(onAddPose)
            {
                text = L10n.Tr("Add Physics Pose"),
                tooltip = string.Format(L10n.Tr("Add a {0} to this GameObject and use it."), nameof(PhysicsPose))
            };
            button.style.flexGrow = 1;

            // The row carries the growth so the button fills the width under the message.
            var row = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row,
                    flexGrow = 1,
                    marginTop = 6
                }
            };
            row.Add(button);
            help.Add(row);

            return help;
        }

        // Replace a callback target that landed on one of this package's own components with a suitable one from the same GameObject.
        // Dropping a GameObject onto the target field lets Unity pick any MonoBehaviour on it, which is often a physics component sitting alongside.
        // A physics component never handles callbacks itself, so it is swapped for one of the user's own scripts on that GameObject.
        // A script that can receive the callbacks wins; failing that any of their scripts is used, so the note beside the field can explain what it is missing and they know where to add it.
        // With no script of theirs at all there is nothing to point at, so the target is cleared and a dialog says why, since a cleared field alone explains nothing.
        // A target the user picked deliberately is left alone, even when it implements nothing.
        internal static MonoBehaviour ResolvePickedCallbackTarget(MonoBehaviour assigned, Func<MonoBehaviour, bool> implementsRequired)
        {
            if (assigned == null || !PhysicsCallbackTarget.IsPackageComponent(assigned))
                return assigned;

            MonoBehaviour fallback = null;
            foreach (var candidate in assigned.gameObject.GetComponents<MonoBehaviour>())
            {
                if (candidate == null || PhysicsCallbackTarget.IsPackageComponent(candidate))
                    continue;

                if (implementsRequired(candidate))
                    return candidate;

                fallback ??= candidate;
            }

            if (fallback != null)
                return fallback;

            EditorUtility.DisplayDialog(
                L10n.Tr("Callback Target"),
                string.Format(L10n.Tr("'{0}' has no script that could receive these callbacks, so the Callback Target was left empty.\n\nAdd your own script to it, then assign that."), assigned.gameObject.name),
                L10n.Tr("OK"));

            return null;
        }

        #region Internal

        protected const float InfoUpdatePeriod = 0.25f;
        private float m_InfoUpdateTime;

        // Name of the notice icon added to a section header, used to find it again on later updates (see SetSectionNotice).
        private const string SectionNoticeIconName = "physics-section-notice";

        // The local definition struct and its shared asset slot.
        // Verified uniform across all four component families (area / pose / simulation / constraint).
        // The shared editor reaches them by these names generically via FindProperty, which ignores access level.
        internal const string DefinitionFieldName = "m_Definition";
        internal const string DefinitionAssetFieldName = "m_DefinitionAsset";

        // Containers greyed in play mode.
        // Foldout toggles and the live Info foldout are NOT registered here, so they stay interactive while their contents gray.
        private readonly List<VisualElement> m_Lockable = new();

        // Play-mode greying is driven by a single static lifecycle hook (below) that fans out to every open inspector via this event.
        // Replaces a per-instance EditorApplication.playModeStateChanged subscription with the new attribute system.
        // The editors are instances, so the static hook reaches them through the event.
        // NoAutoStaticsCleanup: this is deliberately invoked on the play-mode transition (OnPlayModeChanged) and nulled only on unload (OnCodeUnloading); auto-nulling on the transition would race that invoke.
        [NoAutoStaticsCleanup]
        private static event Action s_PlayModeChanged;

        #endregion
    }
}
