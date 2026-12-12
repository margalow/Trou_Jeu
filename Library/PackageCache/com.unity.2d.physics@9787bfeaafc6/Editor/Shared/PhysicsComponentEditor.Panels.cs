using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Section builders: the User Data section, external-subclass fields, and the Custom Properties section with its shared-asset notice.
    internal abstract partial class PhysicsComponentEditor
    {
        // Build the top-level "User Data" section: the user-data struct's fields flattened into a lockable section foldout.
        // Each component places this as a top-level section, before the final Info section.
        // Returns the foldout so a caller can toggle its visibility (the Simulation hides it under the default world).
        protected Foldout BuildUserDataSection(VisualElement root, SerializedProperty userDataProp)
        {
            var foldout = CreateSection("UserData", L10n.Tr("User Data"), defaultExpanded: false);
            root.Add(foldout);
            var content = AddLockable(foldout);
            AddStructFields(content, userDataProp);
            return foldout;
        }

        // Draw the serialized fields a user's own subclass adds, with no editor file required.
        // Renders every visible field whose declaring type lives OUTSIDE the package runtime assembly (the user's subclass).
        // Uses a lockable section foldout with default labels and the same play-mode locking as the rest.
        // The package's own fields are declared in the package assembly, so they are excluded here (the hand-built sections place those).
        // The foldout is created lazily, so it is absent entirely when the subclass adds no fields of its own.
        protected void BuildExternalSubclassFields(VisualElement root, string sectionId, string sectionTitle, bool defaultExpanded = true)
        {
            var packageAssembly = typeof(PhysicsPoseProvider).Assembly;
            var targetType = target.GetType();

            VisualElement content = null;
            var iterator = serializedObject.GetIterator();
            var enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (iterator.propertyPath == "m_Script")
                    continue;

                var declaringType = ResolveDeclaringType(targetType, iterator.name);
                if (declaringType == null || declaringType.Assembly == packageAssembly)
                    continue;

                if (content == null)
                {
                    var foldout = CreateSection(sectionId, sectionTitle, defaultExpanded);
                    root.Add(foldout);
                    content = AddLockable(foldout);
                }

                content.Add(new PropertyField(iterator.Copy()));
            }
        }

        // Find the type that actually declares a serialized field by walking up from the concrete type.
        // DeclaredOnly stops the search at the type that owns the field, so its Assembly is the real source.
        // A private field declared on a base class is not returned by a single GetField on the derived type.
        protected static Type ResolveDeclaringType(Type type, string fieldName)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            for (var t = type; t != null; t = t.BaseType)
            {
                var field = t.GetField(fieldName, flags);
                if (field != null)
                    return field.DeclaringType;
            }

            return null;
        }

        // Append the Custom Properties section: a standard section foldout holding the definition properties surfaced for this concrete component type.
        // The active PhysicsCustomProperties asset decides which properties appear and, through its name, what the section is called.
        // The section stays hidden when no settings asset is assigned, when none are configured for this type, or when nothing configured resolves.
        // Scope: definition-only, resolving the local definition or an assigned definition asset; the Contact/Material override re-rooting is not handled.
        // Pass isApplicable to hide the section when it returns false, even if properties are configured.
        // Pass applicabilityWatch to name a property whose change re-evaluates isApplicable (e.g. the Use Default World toggle).
        protected void AppendCustomPropertiesSection(VisualElement root, Func<bool> isApplicable = null, SerializedProperty applicabilityWatch = null)
        {
            var assetProp = serializedObject.FindProperty(DefinitionAssetFieldName);
            var componentType = target.GetType();

            // Built once, so both the persisted expansion state and the lockable registration survive every rebuild.
            // The section id is fixed rather than taken from the title, so renaming the settings asset does not reset whether the section is open.
            var foldout = CreateSection(CustomPropertiesSectionId, DefaultCustomPropertiesTitle, defaultExpanded: true);
            foldout.style.display = DisplayStyle.None;
            root.Add(foldout);

            // The fields are lockable, since component-field editing during play is not supported (consistent with the other authoring sections).
            var fieldsHolder = AddLockable(foldout);

            void RebuildSection()
            {
                fieldsHolder.Clear();
                foldout.style.display = DisplayStyle.None;
                foldout.text = DefaultCustomPropertiesTitle;
                SetSectionSharedNotice(foldout, shared: false);

                // Caller-supplied applicability: PhysicsSimulation hides the section under Use Default World.
                // Its definition is external, so surfacing the unused local definition properties would be misleading.
                if (isApplicable != null && !isApplicable())
                    return;

                var settings = PhysicsPackageEditorSettings2D.instance.components;

                // Effective paths merge any family-group surfaced properties (e.g. the Area Group) with this component type's own.
                // A property surfaced on the base shows on every concrete type.
                var paths = settings != null ? settings.GetEffectivePaths(componentType) : null;
                if (paths == null || paths.Count == 0)
                    return;

                // A broken definition asset has no values to surface; leave the section hidden, as the definition slot's warning icon already flags it.
                if (assetProp != null && IsBrokenAssetReference(assetProp))
                    return;

                // Resolve where the definition currently reads from: the assigned definition asset, else the local one.
                var asset = assetProp != null ? assetProp.objectReferenceValue : null;
                var sourceObject = asset != null ? new SerializedObject(asset) : serializedObject;
                var sourceRoot = asset != null ? PhysicsAssetBase.ValueFieldName : DefinitionFieldName;

                // Set once any one surfaced property turns out to read from the shared asset rather than from this component.
                // The section can hold both kinds at once, so the notice reports that some of them are shared rather than all.
                var anyShared = false;

                var fields = new List<VisualElement>();

                foreach (var path in paths)
                {
                    // Definition-relative first (the common case), bound to whichever object holds the definition (the asset, or this component).
                    // A path not found there is one of the component's own fields (see PhysicsDefinitionCatalog.GetOwnFieldProperties).
                    // Those always live on this component directly, never on a definition asset, so they resolve and bind against this component's own SerializedObject.
                    var prop = sourceObject.FindProperty($"{sourceRoot}.{path}");
                    var bindObject = sourceObject;
                    if (prop == null)
                    {
                        prop = serializedObject.FindProperty(path);
                        bindObject = serializedObject;
                    }

                    if (prop == null)
                        continue;

                    if (asset != null && bindObject == sourceObject)
                        anyShared = true;

                    // A surfaced Custom Color property gets the same "Clear" affordance as in the surface material drawer.
                    // The section surfaces each property individually, so the SurfaceMaterial drawer never runs here; detect the property and build the shared row directly.
                    // The custom draw color is the only Color across the physics definitions, so a Color property is always it.
                    var field = prop.propertyType == SerializedPropertyType.Color
                        ? SurfaceMaterialDrawer.CreateCustomColorField(prop)
                        : new PropertyField(prop);
                    field.Bind(bindObject);
                    fields.Add(field);
                }

                if (fields.Count == 0)
                    return;

                // The active settings' own name titles the section, so it is clear which settings these properties come from.
                // An unnamed settings asset falls back to the generic title.
                if (!string.IsNullOrEmpty(settings.Name))
                    foldout.text = settings.Name;

                SetSectionSharedNotice(foldout, anyShared);

                foreach (var field in fields)
                    fieldsHolder.Add(field);

                foldout.style.display = DisplayStyle.Flex;
            }

            RebuildSection();

            // Rebuild on a definition-asset assign/clear/swap (it flips the source the surfaced properties read from).
            // Deferred via schedule so we never re-enter the binding system synchronously inside the change callback.
            if (assetProp != null)
                foldout.TrackPropertyValue(assetProp, _ => foldout.schedule.Execute(RebuildSection));

            // Re-evaluate applicability when its source changes (e.g. the Use Default World toggle flips).
            if (applicabilityWatch != null)
                foldout.TrackPropertyValue(applicabilityWatch, _ => foldout.schedule.Execute(RebuildSection));

            // Rebuild live when the authoring config changes (a property added/removed/reordered/toggled, or the active settings asset swapped).
            // This keeps an open inspector up to date without a reselect.
            Action onSettingsChanged = () => foldout.schedule.Execute(RebuildSection);
            foldout.RegisterCallback<AttachToPanelEvent>(_ => PhysicsCustomProperties.Changed += onSettingsChanged);
            foldout.RegisterCallback<DetachFromPanelEvent>(_ => PhysicsCustomProperties.Changed -= onSettingsChanged);
        }

        // Show or hide the shared-asset notice on a section header: an info icon at the right-hand end whose tooltip warns that editing reaches every component using the asset.
        // The icon is built on first use and reused after that, so a section that is never shared never creates one.
        private static void SetSectionSharedNotice(Foldout foldout, bool shared)
        {
            var header = foldout?.Q<Toggle>();
            if (header == null)
                return;

            var icon = header.Q<Image>(SharedNoticeIconName);
            if (icon == null)
            {
                if (!shared)
                    return;

                icon = new Image
                {
                    name = SharedNoticeIconName,
                    image = EditorGUIUtility.IconContent("console.infoicon").image,
                    scaleMode = ScaleMode.ScaleToFit,
                    tooltip = L10n.Tr("Some of these properties come from a shared asset. Editing a shared asset changes every component that uses it."),
                    style =
                    {
                        width = 16,
                        height = 16,
                        marginRight = 2,
                        flexShrink = 0
                    }
                };

                // Pushes the icon to the right-hand end, away from the section title.
                icon.style.marginLeft = StyleKeyword.Auto;
                header.Add(icon);
            }

            icon.style.display = shared ? DisplayStyle.Flex : DisplayStyle.None;
        }

        #region Internal

        // The Custom Properties section's fixed id, and the title it falls back to when the active settings asset carries no name of its own.
        private const string CustomPropertiesSectionId = "CustomProperties";
        private const string SharedNoticeIconName = "physics-section-shared-notice";
        private static readonly string DefaultCustomPropertiesTitle = L10n.Tr("Custom Properties");

        #endregion
    }
}
