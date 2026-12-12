using System;
using System.Reflection;
using Unity.Scripting.LifecycleManagement;
using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Asset slot UI and the local-definition/shared-asset conversion machinery (Make Local / Make Asset, value copy, inline panels).
    internal abstract partial class PhysicsComponentEditor
    {
        // An asset reference field with companion buttons.
        // With an asset assigned: optionally a Make Local button, which copies the asset into the component's local field.
        // Navigating to the asset needs no button of its own: double-clicking the assigned reference in the field opens it, as with any object field.
        // With no asset (local mode): a Make Asset button that creates a shared asset from the local data and assigns it.
        // Pass localPath (the local field's property path) to enable both Make Local and Make Asset with the default copies.
        // Leave localPath null for slots with no local alternative (e.g. the area override slots).
        // Pass makeLocalOverride / makeAssetOverride to supply a custom copy (e.g. the area definition, which bakes/resets its overrides).
        // Each override replaces the matching default.
        // Pass isGeometryAsset true when the slot's local data is edited by the scene geometry tool, so the default Make Asset
        // exits that tool before assigning (see MakeLocalToAsset); a custom makeAssetOverride handles this itself instead.
        // Pass makeAssetTooltip to override the Make Asset button's tooltip when the created asset carries more than the plain local value
        // (e.g. the area definition, whose asset also folds in the Contact/Material overrides).
        // Pass fieldTooltip to override the field's own tooltip for a slot that is not a local-or-shared definition (e.g. the Simulation World slot, a plain identity reference).
        // Pass makeAssetBlockedReason for a slot whose local data can hold something an asset cannot: a non-null reason disables Make Asset and becomes its tooltip
        // (e.g. the composite, whose Pose layers reference scene components). Pass makeAssetRefreshOn so edits to that local data re-evaluate the reason.
        // Returns the field so callers can react to the assignment changing (e.g. to rebuild a local section below it).
        // Internal (not protected): CompositeGeometryDrawer (a PropertyDrawer, not an Editor subclass) reuses this for a composite layer's
        // per-layer asset slots, supplying its own makeAssetOverride since the layer's local storage doesn't match the asset's value type.
        internal static PropertyField AddAssetSlot(VisualElement parent, SerializedProperty prop, string label, string localPath = null, Action makeLocalOverride = null, Action makeAssetOverride = null, bool isGeometryAsset = false, string makeAssetTooltip = null, string fieldTooltip = null, Func<string> makeAssetBlockedReason = null, SerializedProperty makeAssetRefreshOn = null)
        {
            var row = new VisualElement
            {
                style =
                {
                    flexDirection = FlexDirection.Row
                }
            };
            var field = new PropertyField(prop, label)
            {
                style =
                {
                    flexGrow = 1
                },
                tooltip = fieldTooltip ?? L10n.Tr("Optional shared asset providing these values; leave empty to edit them inline.")
            };
            // A warning icon shown only when the slot references an asset that has since been destroyed (see IsMissingReference).
            // It sits between the field and the buttons, at the field's right edge, with the reason in its tooltip.
            var warningIcon = new Image
            {
                image = EditorGUIUtility.IconContent("console.warnicon").image,
                tooltip = L10n.Tr("This does not reference a saved asset. Assign a valid asset or clear the field."),
                style =
                {
                    width = 16,
                    height = 16,
                    alignSelf = Align.Center,
                    marginLeft = 6,
                    marginRight = 3
                }
            };
            // The slot outlives the property it was built from: the list view recycles rows, and a deleted layer leaves a
            // recycled row whose captured SerializedProperty throws on any read. Every deferred use therefore re-resolves
            // the property by path (see ResolveProperty below); creation-time uses of 'prop' are safe and stay direct.
            var serializedObject = prop.serializedObject;
            var propertyPath = prop.propertyPath;

            row.Add(field);
            row.Add(warningIcon);

            // Optional Make Local: copy the assigned asset into the local field, then clear the asset reference so further edits affect only this component.
            Button makeLocal = null;
            if (localPath != null || makeLocalOverride != null)
            {
                var copy = makeLocalOverride ?? (() =>
                {
                    var current = ResolveProperty();
                    if (current != null)
                        MakeAssetLocal(current, localPath);
                });
                makeLocal = new Button(copy)
                {
                    text = L10n.Tr("Make Local"),
                    tooltip = L10n.Tr("Copy the asset into this component as a local copy, so edits affect only this component."),

                    // Not focusable, like the list buttons: a click would otherwise leave the theme's focus ring behind.
                    focusable = false,
                    style =
                    {
                        width = 80
                    }
                };
                row.Add(makeLocal);
            }

            // Optional Make Asset: create a shared asset from the local data and assign it, the inverse of Make Local.
            // Shown only in local mode (no asset), so it never appears alongside Make Local.
            // The resolved tooltip is kept so UpdateButtons can restore it after a blocked reason has replaced it.
            Button makeAsset = null;
            var resolvedMakeAssetTooltip = makeAssetTooltip ?? L10n.Tr("Create a shared asset from this local data and use it, so it can be shared between components.");
            if (localPath != null || makeAssetOverride != null)
            {
                var create = makeAssetOverride ?? (() =>
                {
                    var current = ResolveProperty();
                    if (current != null)
                        MakeLocalToAsset(current, localPath, isGeometryAsset);
                });
                makeAsset = new Button(create)
                {
                    text = L10n.Tr("Make Asset"),
                    tooltip = resolvedMakeAssetTooltip,

                    // Not focusable, like the list buttons: a click would otherwise leave the theme's focus ring behind.
                    focusable = false,
                    style =
                    {
                        width = 85
                    }
                };
                row.Add(makeAsset);
            }

            parent.Add(row);
            field.Bind(prop.serializedObject);

            // Make Local needs an assigned asset (nothing to copy otherwise).
            // Make Asset is the local-mode inverse, so it shows only when none is assigned.
            // A missing reference counts as assigned (it still holds an instance id), so it keeps Make Local and adds the warning icon.
            void UpdateButtons()
            {
                // A recycled row can refresh while its property no longer exists; there is nothing to show for it, so leave the buttons as they are.
                var current = ResolveProperty();
                if (current == null)
                    return;

                var broken = IsBrokenAssetReference(current);

                // Visibility follows the real assignment: an assigned asset offers Make Local, an empty slot offers Make Asset.
                // A broken reference keeps that natural layout but disables whatever is visible, since neither action can do anything against a reference that resolves to no saved asset.
                var assigned = current.objectReferenceValue != null;
                if (makeLocal != null)
                {
                    makeLocal.style.display = assigned ? DisplayStyle.Flex : DisplayStyle.None;
                    makeLocal.SetEnabled(!broken);
                }
                if (makeAsset != null)
                {
                    makeAsset.style.display = assigned ? DisplayStyle.None : DisplayStyle.Flex;

                    // A blocked slot stays visible but refuses, and the reason replaces the tooltip so the disabled button explains itself.
                    var blockedReason = makeAssetBlockedReason?.Invoke();
                    makeAsset.SetEnabled(!broken && blockedReason == null);
                    makeAsset.tooltip = blockedReason ?? resolvedMakeAssetTooltip;
                }
                warningIcon.style.display = broken ? DisplayStyle.Flex : DisplayStyle.None;
            }

            UpdateButtons();
            field.TrackPropertyValue(prop, _ => UpdateButtons());
            if (makeAssetRefreshOn != null)
                field.TrackPropertyValue(makeAssetRefreshOn, _ => UpdateButtons());
            field.RegisterCallback<AttachToPanelEvent>(_ => UpdateButtons());

            return field;

            // Look the slot's property up fresh by its stored path.
            // Returns null when the path no longer resolves, which happens while the list view recycles this row or after the row's layer was deleted.
            SerializedProperty ResolveProperty() => serializedObject.FindProperty(propertyPath);
        }

        // Whether an asset reference slot holds a reference that does not resolve to a saved project asset.
        // Two cases both count as broken: a destroyed reference (the asset file was deleted, leaving a "fake null" with the entity id still set),
        // and a live object that is not a project asset (e.g. a stray ScriptableObject baked into the scene, which has no asset path).
        // A genuinely empty slot has no entity id, so this reports it as not broken.
        internal static bool IsBrokenAssetReference(SerializedProperty prop)
        {
            if (prop.objectReferenceEntityIdValue == default)
                return false;

            var reference = prop.objectReferenceValue;

            return reference == null || string.IsNullOrEmpty(AssetDatabase.GetAssetPath(reference));
        }

        // The same broken-reference test against a resolved object reference rather than a serialized property, for callers that hold the object directly (e.g. scene tools).
        // A genuinely unassigned reference is a real null, so this reports it as not broken; a destroyed reference or a live object that is not a saved asset is broken.
        internal static bool IsBrokenAssetReference(UnityEngine.Object reference)
        {
            if (ReferenceEquals(reference, null))
                return false;

            return reference == null || string.IsNullOrEmpty(AssetDatabase.GetAssetPath(reference));
        }

        // Copy the assigned asset's wrapped value into the component's local field, then clear the asset reference.
        // Uses leaf-by-leaf SerializedProperty copies (see CopyValue) to avoid the boxedValue assert.
        // The boxedValue getter asserts on structs that declare a parameterless constructor, which our definition and geometry structs do.
        // The leaf walk is still a true deep copy, including reference-type values (e.g. ContourGroupGeometry).
        // Done through SerializedProperty so the edit is one undo step.
        // The component's OnValidate rebuilds the live object and the local inspector section (via TrackPropertyValue).
        internal static void MakeAssetLocal(SerializedProperty assetProp, string localPath)
        {
            var asset = assetProp.objectReferenceValue;
            if (asset == null)
                return;

            var localProp = assetProp.serializedObject.FindProperty(localPath);
            if (localProp == null)
                return;

            using var assetSerialized = new SerializedObject(asset);
            var valueProp = assetSerialized.FindProperty(PhysicsAssetBase.ValueFieldName);
            if (valueProp == null)
                return;

            CopyValue(valueProp, localProp);
            assetProp.objectReferenceValue = null;
            assetProp.serializedObject.ApplyModifiedProperties();
        }

        // Deep-copy a serialized value (struct or inline reference type) from one property to another of the same type, leaf by leaf.
        // This replaces SerializedProperty.boxedValue, whose GETTER asserts on our definition/geometry structs.
        // They declare an explicit parameterless constructor (so new() yields sensible defaults).
        // The editor serialization system boxes a struct by running that constructor through the reference-type init path, which trips a value-type assert.
        // The walk descends into every composite (our structs and arrays serialize as Generic) and copies only the actual leaves.
        // Leaf boxedValue is safe: the assert only fires on a type with a parameterless constructor, and leaves (float/int/bool/Vector2/enum) have none.
        // Walking the leaves also deep-clones nested reference types (e.g. ContourGroupGeometry) for free.
        // Internal (not private): CompositeGeometryDrawer reuses this to copy a composite layer's contour group into a new asset,
        // where the source and destination share the same ContourGroupGeometry layout but boxedValue on the whole struct is not safe.
        internal static void CopyValue(SerializedProperty source, SerializedProperty destination)
        {
            var iterator = source.Copy();
            var end = source.GetEndProperty();
            var sourceRoot = source.propertyPath;
            var destRoot = destination.propertyPath;
            var destObject = destination.serializedObject;

            var enterChildren = true;
            while (iterator.NextVisible(enterChildren) && !SerializedProperty.EqualContents(iterator, end))
            {
                // Descend into composites (Generic), copy everything else as a leaf.
                // Visiting an array's size leaf first resizes the destination array, so the element paths below it then resolve.
                enterChildren = iterator.propertyType == SerializedPropertyType.Generic;
                if (enterChildren)
                    continue;

                var relativePath = iterator.propertyPath.Substring(sourceRoot.Length);
                var destProp = destObject.FindProperty(destRoot + relativePath);
                if (destProp != null)
                    destProp.boxedValue = iterator.boxedValue;
            }
        }

        // Inverse of MakeAssetLocal: build a new asset from the component's local value (see CreateAssetFromLocal).
        // Asks where to save it, then assigns the saved asset back to the slot.
        // The component now references the shared asset.
        // On a multi-selection the asset is built from the active object's local value and assigned to all of them.
        // Asset creation is not part of the undo step (a known caveat): undo un-assigns the reference but the created file remains.
        // isGeometryAsset exits the scene geometry tool first (if active) so the user must explicitly re-enter editing on the
        // new asset, which is also where Unity's own asset-modification warnings (if enabled) get a chance to fire.
        private static void MakeLocalToAsset(SerializedProperty assetProp, string localPath, bool isGeometryAsset = false)
        {
            if (isGeometryAsset && PhysicsAreaGeometryTool.isActive)
                ToolManager.RestorePreviousTool();

            var asset = CreateAssetFromLocal(assetProp, localPath);
            if (asset == null)
                return;

            if (!PhysicsAssetCreation.SaveNewAsset(asset, asset.GetType().Name))
                return;

            assetProp.objectReferenceValue = asset;
            assetProp.serializedObject.ApplyModifiedProperties();
        }

        // The testable core of Make Asset: create a new asset of the slot's concrete type and deep-copy the
        // component's local value into it. No save dialog (see PhysicsAssetCreation) and no slot assignment;
        // the caller owns persisting/assigning or destroying the returned asset. The copy walks the value's
        // serialized leaves (see CopyValue, which sidesteps the boxedValue struct assert), so reference-type
        // values (e.g. ContourGroupGeometry) deep-copy too. Returns null if the slot type or value field can't
        // be resolved.
        internal static PhysicsAssetBase CreateAssetFromLocal(SerializedProperty assetProp, string localPath)
        {
            var localProp = assetProp.serializedObject.FindProperty(localPath);
            if (localProp == null)
                return null;

            var assetType = ResolveFieldType(assetProp);
            if (assetType == null)
                return null;

            var asset = CreateInstance(assetType);
            using var assetSerialized = new SerializedObject(asset);
            var valueProp = assetSerialized.FindProperty(PhysicsAssetBase.ValueFieldName);
            if (valueProp == null)
            {
                DestroyImmediate(asset);
                return null;
            }

            CopyValue(localProp, valueProp);
            assetSerialized.ApplyModifiedProperties();
            return asset as PhysicsAssetBase;
        }

        // The concrete serialized type behind an asset reference slot, resolved by walking the property path through the target type's fields.
        // A PhysicsArea*Asset slot yields the right PhysicsAssetBase<T> subclass to instantiate.
        // Returns null if any path segment can't be resolved.
        internal static Type ResolveFieldType(SerializedProperty prop)
        {
            var type = prop.serializedObject.targetObject.GetType();
            foreach (var segment in prop.propertyPath.Split('.'))
            {
                var field = GetFieldRecursive(type, segment);
                if (field == null)
                    return null;
                type = field.FieldType;
            }

            return type;
        }

        // Find a serialized field by name on a type or any of its base types.
        // A private field declared on a base class is not returned by a single GetField on the derived type.
        private static FieldInfo GetFieldRecursive(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var field = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null)
                    return field;
            }

            return null;
        }

        // Rebuild the inline panel shown beneath an asset slot, wrapped in the shared rounded panel so it reads as one isolated block.
        // With no asset: the local struct's fields are flattened inline and editable.
        // With an asset: the asset's own value is shown per the Definition Display preference (hidden, read-only, or edited inline).
        // Used for the inline geometry and for definitions with no per-instance overrides; never for property drawing of the assets themselves.
        // With several objects selected referencing different assets, the panel is cleared, since a single-asset preview would be misleading.
        protected static void RebuildLocalPanel(VisualElement container, SerializedProperty assetProp, string localPath, params string[] excludeFieldNames)
        {
            container.Clear();

            if (assetProp.hasMultipleDifferentValues)
            {
                ApplyInlinePanelStyle(container, show: false);
                return;
            }

            // A broken reference has no meaningful values to show: the runtime builds nothing from it, and the local data it hides is not in effect.
            // Hide the panel entirely rather than show an empty or misleading box; the slot's warning icon already flags the problem.
            if (IsBrokenAssetReference(assetProp))
            {
                ApplyInlinePanelStyle(container, show: false);
                return;
            }

            var asset = assetProp.objectReferenceValue;
            if (asset == null)
            {
                var inner = new VisualElement();
                container.Add(inner);

                // Routed through the shared builder so a struct with a drawer of its own (a joint definition, for one) is drawn by that drawer instead of flattened past it.
                AddStructFields(inner, assetProp.serializedObject.FindProperty(localPath), excludeFieldNames);
                ApplyInlinePanelStyle(container, show: true);
                return;
            }

            ApplyInlinePanelStyle(container, show: BuildAssetValuePanel(container, asset, PhysicsInspectorPrefs.definitionDisplay, excludeFieldNames));
        }

        // Build the panel content for an assigned asset per the given display mode: nothing (Off), the value read-only (View), or the value editable under the shared-asset notice (Edit).
        // The fields bind to the asset's own SerializedObject, so an Edit-mode change lands on the asset, records undo there, and reaches every live component through the asset's Changed event.
        // The fields sit in an inner element so disabling them in View mode grays the fields while the panel border stays crisp.
        // Returns whether any content was built, which is whether the caller should show the panel.
        internal static bool BuildAssetValuePanel(VisualElement container, UnityEngine.Object asset, AssetPanelDisplay display, params string[] excludeFieldNames)
        {
            if (display == AssetPanelDisplay.Off)
                return false;

            if (display == AssetPanelDisplay.Edit)
                container.Add(CreateSharedAssetEditNote());

            var inner = new VisualElement();
            container.Add(inner);

            var assetObject = new SerializedObject(asset);
            AddStructFields(inner, assetObject.FindProperty(PhysicsAssetBase.ValueFieldName), excludeFieldNames);

            if (display == AssetPanelDisplay.View)
                inner.SetEnabled(false);

            return true;
        }

        // Toggles the rounded panel border (identical to the package's other inline panels) on an inline section's container.
        // When shown: a small top/bottom margin isolates it, and a left inset keeps foldout disclosure triangles clear of the border.
        // When hidden: reset to a plain container, so no bordered empty box shows while an asset is assigned.
        // paddingLeft defaults to the standard inset used by every area's Geometry and definition panels; the composite passes a smaller value so its draggable layer list and per-layer panels sit tighter to the left.
        internal static void ApplyInlinePanelStyle(VisualElement container, bool show, int paddingLeft = 16)
        {
            if (show)
            {
                // Override the local section's inherited top margin with a small, symmetric gap.
                // This clears the border off the asset slot above and the next foldout below.
                container.style.marginTop = 4;
                container.style.marginBottom = 4;
                container.style.paddingTop = container.style.paddingBottom = 8;
                // The left inset keeps foldout disclosure triangles (e.g. polygon Vertices/Normals, or Contact Filter) clear of the border.
                container.style.paddingLeft = paddingLeft;
                container.style.paddingRight = 10;
                container.style.backgroundColor = PanelBackgroundColor;
                ApplyCardBorder(container);
            }
            else
            {
                container.style.marginTop = 0;
                container.style.marginBottom = 0;
                container.style.paddingTop = container.style.paddingBottom = 0;
                container.style.paddingLeft = container.style.paddingRight = 0;
                container.style.backgroundColor = StyleKeyword.Null;
                container.style.borderTopWidth = container.style.borderBottomWidth = 0;
                container.style.borderLeftWidth = container.style.borderRightWidth = 0;
            }
        }

        // Drop the outer foldout a struct's own drawer adds, so its content reads inline in a panel that already carries the heading.
        // The drawer builds its content when the field binds, so this waits for that rather than looking straight away.
        // The foldout is held open and its header hidden, rather than the content being reparented, so the drawer keeps ownership of everything it built.
        private static void UnwrapDrawerFoldout(PropertyField field)
        {
            field.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);

            void OnGeometryChanged(GeometryChangedEvent evt)
            {
                var foldout = field.Q<Foldout>();
                if (foldout == null)
                    return;

                field.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);

                // The drawer gives its foldout a view-data key, so the window silently saves and restores the open state under that key.
                // A saved collapsed state would shut the content behind the hidden header with nothing left to reopen it, surviving reselects and reloads.
                // The foldout is pure presentation here, so the key is cleared: nothing is saved, nothing is restored, and it stays exactly as set below.
                foldout.viewDataKey = null;
                foldout.value = true;

                var header = foldout.Q<Toggle>();
                if (header != null)
                    header.style.display = DisplayStyle.None;

                // The foldout indents its content by one level, which the missing header no longer accounts for.
                var content = foldout.contentContainer;
                if (content != null)
                    content.style.marginLeft = 0;
            }
        }

        // Add a struct property's visible child fields directly into the container, with no wrapping foldout.
        // A local struct then reads inline under its section foldout instead of nesting.
        // Serialized child names in excludeFieldNames are skipped (matching InspectorElement.FillDefaultInspector).
        protected static void AddFlattenedChildren(VisualElement container, SerializedProperty structProp, params string[] excludeFieldNames)
        {
            var iterator = structProp.Copy();
            var end = iterator.GetEndProperty();
            if (iterator.NextVisible(enterChildren: true))
            {
                do
                {
                    if (SerializedProperty.EqualContents(iterator, end))
                        break;

                    if (Array.IndexOf(excludeFieldNames, iterator.name) >= 0)
                        continue;

                    var field = new PropertyField(iterator);
                    field.Bind(structProp.serializedObject);
                    container.Add(field);
                    ApplySiblingFlagRule(field, structProp, iterator.name);
                } while (iterator.NextVisible(enterChildren: false));
            }
        }

        // Hide a field while a sibling flag says its value is not authored: the engine derives it and discards the authored one.
        // A hidden field, not a disabled one, since a disabled field implies its value is meaningful.
        // The rule keys on serialized names, so it covers the field wherever the struct is drawn (a component's inline panel and the definition asset's own inspector).
        // The visibility tracks the flag live, so ticking it hides the field without a rebuild.
        private static void ApplySiblingFlagRule(PropertyField field, SerializedProperty structProp, string fieldName)
        {
            foreach (var (hiddenField, flagField) in HiddenWhenSiblingFlagSet)
            {
                if (fieldName != hiddenField)
                    continue;

                var flagProp = structProp.serializedObject.FindProperty(structProp.propertyPath + "." + flagField);
                if (flagProp == null)
                    return;

                field.style.display = flagProp.boolValue ? DisplayStyle.None : DisplayStyle.Flex;
                field.TrackPropertyValue(flagProp, p => field.style.display = p.boolValue ? DisplayStyle.None : DisplayStyle.Flex);
                return;
            }
        }

        // Add a serializable struct's fields inline, with no wrapping foldout.
        // A type with its own property drawer is drawn via that drawer's public CreateFields builder.
        // That preserves the drawer's behavior (Polygon's read-only normals/centroid, User Data's object field) instead of duplicating it.
        // Plain structs with no drawer fall back to flattening their visible child fields directly.
        internal static void AddStructFields(VisualElement container, SerializedProperty structProp, params string[] excludeFieldNames)
        {
            switch (structProp.type)
            {
                case nameof(PolygonGeometry):
                    container.Add(PolygonGeometryInspector.CreateFields(structProp));
                    return;
                case nameof(ContourGroupGeometry):
                    container.Add(ContourGroupGeometryDrawer.CreateFields(structProp));
                    return;
                case nameof(PhysicsShape.ContactFilter):
                    container.Add(BindStructContext(structProp, ContactFilterInspector.CreateFields(structProp)));
                    return;
                case nameof(PhysicsQuery.QueryFilter):
                    container.Add(BindStructContext(structProp, QueryFilterInspector.CreateFields(structProp)));
                    return;
                case nameof(PhysicsUserData):
                    container.Add(PhysicsUserDataInspector.CreateFields(structProp));
                    return;

                // A joint definition has a drawer that groups it into foldouts, so the whole struct goes in as one field and the drawer lays it out.
                // The ignore joint's definition has no drawer (it carries a single field), so it falls through and flattens.
                case nameof(PhysicsDistanceJointDefinition):
                case nameof(PhysicsFixedJointDefinition):
                case nameof(PhysicsHingeJointDefinition):
                case nameof(PhysicsRelativeJointDefinition):
                case nameof(PhysicsSliderJointDefinition):
                case nameof(PhysicsWheelJointDefinition):
                {
                    var field = new PropertyField(structProp, string.Empty);
                    field.Bind(structProp.serializedObject);
                    UnwrapDrawerFoldout(field);
                    container.Add(field);
                    return;
                }

                default:
                    AddFlattenedChildren(container, structProp, excludeFieldNames);
                    return;
            }
        }

        // Wrap a struct inspector's fields in an element bound to the struct property, so relative binding paths resolve.
        // ContactFilterInspector and QueryFilterInspector build their mask fields with relative binding paths (e.g. "m_Categories.bitMask"),
        // which only resolve when an ancestor is bound to the struct property; the type's own PropertyDrawer supplies that context, but
        // flattening the fields directly does not, so without this the masks and group index read zero and edits do not persist.
        private static VisualElement BindStructContext(SerializedProperty structProp, VisualElement fields)
        {
            var wrapper = new BindableElement { bindingPath = structProp.propertyPath };
            wrapper.Add(fields);
            wrapper.Bind(structProp.serializedObject);

            return wrapper;
        }

        #region Internal

        // Definition fields hidden while a sibling flag in the same struct is set, because the flag makes the engine derive the value and discard the authored one.
        // Serialized names from the engine's joint definitions: an auto anchor is resolved from the bodies' placement at create, and an auto distance from the anchors.
        // NoAutoStaticsCleanup: an immutable name table, so it never needs resetting.
        [NoAutoStaticsCleanup]
        private static readonly (string hiddenField, string flagField)[] HiddenWhenSiblingFlagSet =
        {
            ("m_LocalAnchorA", "m_AutoAnchorA"),
            ("m_LocalAnchorB", "m_AutoAnchorB"),
            ("m_Distance", "m_AutoDistance")
        };

        #endregion
    }
}
