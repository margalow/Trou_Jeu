using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.Scripting.LifecycleManagement;
using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    internal static class PhysicsDefinitionCatalog
    {
        internal readonly struct PropertyOption
        {
            // Path relative to the definition struct, e.g. "surfaceMaterial.m_CustomColor".
            public readonly string path;

            // Nicified property label, e.g. "Custom Color".
            public readonly string label;

            // Nicified ancestor labels for grouping, e.g. ["Surface Material"].
            public readonly string[] group;

            // The field's [Tooltip] text, or empty when it has none.
            public readonly string tooltip;

            public PropertyOption(string path, string label, string[] group, string tooltip)
            {
                this.path = path;
                this.label = label;
                this.group = group;
                this.tooltip = tooltip;
            }
        }

        // The definition asset type behind a component type's m_DefinitionAsset field, or null when it has none.
        public static Type GetDefinitionAssetType(Type componentType)
        {
            var field = GetFieldRecursive(componentType, PhysicsComponentEditor.DefinitionAssetFieldName);
            return field?.FieldType;
        }

        // The definition VALUE struct type behind a component (the T in PhysicsAssetBase<T>), or null when it has none.
        public static Type GetDefinitionValueType(Type componentType)
        {
            var assetType = GetDefinitionAssetType(componentType);
            for (var t = assetType; t != null; t = t.BaseType)
                if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(PhysicsAssetBase<>))
                    return t.GetGenericArguments()[0];
            return null;
        }

        // Whether a definition value-type property (serialized path relative to the definition struct) is ignored everywhere.
        public static bool IsIgnoredDefinitionProperty(Type definitionValueType, string path)
        {
            return definitionValueType != null
                   && s_IgnoredDefinitionProperties.TryGetValue(definitionValueType, out var ignored)
                   && ignored.Contains(path);
        }

        // Selectable properties for a component type: the user's own subclass fields first (see GetOwnFieldProperties), then the definition struct's properties.
        // The definition struct's properties are walked through a throwaway ASSET (a plain ScriptableObject, so no [ExecuteAlways] lifecycle runs).
        // A user's own fields lead the picker, ahead of the shared definition properties.
        // Empty when the type has neither.
        public static List<PropertyOption> GetSelectableProperties(Type componentType)
        {
            // A family base that declares no definition of its own has nothing to walk, so its group offers the properties every member shares.
            if (IsFamily(componentType) && GetDefinitionAssetType(componentType) == null)
                return GetSharedFamilyProperties(componentType);

            var result = new List<PropertyOption>();

            result.AddRange(GetOwnFieldProperties(componentType));

            var assetType = GetDefinitionAssetType(componentType);
            if (assetType != null)
            {
                var definitionValueType = GetDefinitionValueType(componentType);
                var asset = ScriptableObject.CreateInstance(assetType);
                try
                {
                    using var so = new SerializedObject(asset);
                    var valueProp = so.FindProperty(PhysicsAssetBase.ValueFieldName);
                    if (valueProp != null)
                        Collect(valueProp, valueProp.propertyPath, new List<string>(), result, definitionValueType);
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(asset);
                }
            }

            return result;
        }

        // Serialized fields declared directly on a user's own subclass, outside the package runtime assembly.
        // Reflection-only (no instance created), so it is safe to call from the settings page where no component is selected.
        // Mirrors the same assembly-boundary rule PhysicsComponentEditor.BuildExternalSubclassFields uses for the inspector's own-field section.
        public static List<PropertyOption> GetOwnFieldProperties(Type componentType)
        {
            var result = new List<PropertyOption>();
            if (componentType == null)
                return result;

            var packageAssembly = typeof(PhysicsPoseProvider).Assembly;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var field in componentType.GetFields(flags))
            {
                if (field.DeclaringType == null || field.DeclaringType.Assembly == packageAssembly)
                    continue;

                if (field.IsStatic || field.IsNotSerialized || field.IsInitOnly)
                    continue;

                if (!field.IsPublic && field.GetCustomAttribute<SerializeField>() == null)
                    continue;

                if (field.GetCustomAttribute<HideInInspector>() != null)
                    continue;

                var tooltip = field.GetCustomAttribute<TooltipAttribute>()?.tooltip ?? string.Empty;
                result.Add(new PropertyOption(field.Name, ObjectNames.NicifyVariableName(field.Name), Array.Empty<string>(), tooltip));
            }

            return result;
        }

        // Walk direct visible children: recurse into structs (each a group level) and record everything else as a selectable property with a definition-relative path.
        private static void Collect(SerializedProperty parent, string rootPath, List<string> group, List<PropertyOption> result, Type definitionValueType)
        {
            var child = parent.Copy();
            var end = parent.GetEndProperty();
            var enter = true;
            while (child.NextVisible(enter) && !SerializedProperty.EqualContents(child, end))
            {
                enter = false;

                // Strip the definition root prefix plus the separating dot.
                var relative = child.propertyPath.Substring(rootPath.Length + 1);

                // Centrally ignored properties are never offered, nor descended into (e.g. pose position/rotation, driven by the Transform).
                if (IsIgnoredDefinitionProperty(definitionValueType, relative))
                    continue;

                // A multi-field struct is BOTH a navigable group and selectable as a whole (a PropertyField on it renders the entire sub-struct).
                // A single-field wrapper is NOT expanded: it stays one selectable property rendered by its own drawer (drilling in would expose only the raw backing field).
                var composite = child.propertyType == SerializedPropertyType.Generic && child.hasVisibleChildren && !child.isArray;
                if (composite && CountVisibleChildren(child) > 1)
                {
                    group.Add(child.displayName);
                    result.Add(new PropertyOption(relative, child.displayName, group.ToArray(), child.tooltip)); // the whole struct
                    Collect(child, rootPath, group, result, definitionValueType); // and its fields
                    group.RemoveAt(group.Count - 1);
                    continue;
                }

                result.Add(new PropertyOption(relative, child.displayName, group.ToArray(), child.tooltip));
            }
        }

        // Count a property's immediate visible children (depth 1 only).
        private static int CountVisibleChildren(SerializedProperty prop)
        {
            var child = prop.Copy();
            var end = prop.GetEndProperty();
            var enter = true;
            var count = 0;
            while (child.NextVisible(enter) && !SerializedProperty.EqualContents(child, end))
            {
                enter = false;
                count++;
            }

            return count;
        }

        // Concrete component types marked with [PhysicsCustomProperties], the deliberate opt-in for the Add Type picker.
        // A marked type still needs at least one selectable property to appear, in case the marker outlives every property it once offered.
        // It also has to be a type one of this package's inspectors draws, see IsSurfaceable.
        public static List<Type> EligibleComponentTypes()
        {
            var seen = new HashSet<Type>();
            foreach (var t in TypeCache.GetTypesWithAttribute<PhysicsCustomPropertiesAttribute>())
                if (!t.IsAbstract && !t.IsGenericTypeDefinition && t.IsPublic && IsSurfaceable(t) && GetSelectableProperties(t).Count > 0)
                    seen.Add(t);

            var list = new List<Type>(seen);
            list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return list;
        }

        // Whether a component type has an inspector that draws the Custom Properties section.
        // The marker attribute is public, so anything at all can carry it; without this check a component nothing draws the section for would still be configurable on the settings page and then show nothing on itself.
        // The inspectors are internal and registered for child classes, so deriving from one of these roots is the only way to get one.
        public static bool IsSurfaceable(Type componentType)
        {
            if (componentType == null)
                return false;

            foreach (var root in s_SurfaceableRoots)
                if (root.IsAssignableFrom(componentType))
                    return true;

            return false;
        }

        // The abstract family bases for shared surfaced properties: an abstract base with at least one marked concrete subtype that has something to offer.
        // Returned in declaration order, which is the order the group entries appear in the Add Type picker.
        public static List<Type> FamilyTypes()
        {
            var result = new List<Type>();
            foreach (var baseType in s_FamilyBases)
            {
                var hasConcrete = false;
                foreach (var t in TypeCache.GetTypesWithAttribute<PhysicsCustomPropertiesAttribute>())
                    if (!t.IsAbstract && t.IsPublic && baseType.IsAssignableFrom(t) && GetSelectableProperties(t).Count > 0)
                    {
                        hasConcrete = true;
                        break;
                    }

                if (hasConcrete)
                    result.Add(baseType);
            }

            return result;
        }

        // The properties every member of a family shares, for a family base with no definition of its own to enumerate.
        // Only a shared property can be offered on a group: one that a single member owns would be stored against the group and then silently do nothing on all the others.
        // The set is worked out by comparing the members rather than read from a shared definition type, since each member declares its own, so it stays right when the engine adds a field to all of them.
        private static List<PropertyOption> GetSharedFamilyProperties(Type baseType)
        {
            var members = FamilyMembers(baseType);
            if (members.Count == 0)
                return new List<PropertyOption>();

            // The first member supplies the labels, nesting and order, so a group's list reads exactly like a concrete type's rather than in some derived order of its own.
            var shared = GetSelectableProperties(members[0]);

            for (var i = 1; i < members.Count; i++)
            {
                var paths = new HashSet<string>();
                foreach (var option in GetSelectableProperties(members[i]))
                    paths.Add(option.path);

                shared.RemoveAll(option => !paths.Contains(option.path));
            }

            return shared;
        }

        // The concrete members of a family that decide what its group can offer, sorted for a stable reference member.
        // Limited to the types this package declares, so a user's own component deriving from the same base cannot shrink what the group offers; it still receives every group property that applies to it.
        // A member on the exclusion list is left out entirely, see s_ExcludedFromSharedFamilyProperties.
        private static List<Type> FamilyMembers(Type baseType)
        {
            var result = new List<Type>();
            var packageAssembly = typeof(PhysicsPoseProvider).Assembly;

            foreach (var t in TypeCache.GetTypesWithAttribute<PhysicsCustomPropertiesAttribute>())
            {
                if (t.IsAbstract || !t.IsPublic || t == baseType || !baseType.IsAssignableFrom(t))
                    continue;

                if (t.Assembly != packageAssembly || s_ExcludedFromSharedFamilyProperties.Contains(t))
                    continue;

                result.Add(t);
            }

            result.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return result;
        }

        // Friendly, user-facing label for a family base (never the raw type name).
        // Empty when not a known family.
        public static string FamilyLabel(Type baseType)
        {
            if (baseType == typeof(PhysicsArea))
                return L10n.Tr("Physics Area Group");
            if (baseType == typeof(PhysicsConstraint))
                return L10n.Tr("Physics Constraint Group");
            return string.Empty;
        }

        // The shared group glyph (a stack of cards, component-family green) marking any family-group entry.
        // Family-agnostic for now; load once per call (the editor caches the asset).
        public static Texture2D FamilyIcon() =>
            PhysicsEditorIcons.Load(PhysicsIcons.ComponentIconPath + "PhysicsComponentGroup.asset");

        // Whether a resolved type is a family base (a shared "group" entry) rather than a concrete component type.
        public static bool IsFamily(Type type) => type != null && Array.IndexOf(s_FamilyBases, type) >= 0;

        // Find a serialized field by name on a type or any base (a private field on a base is not returned by a single GetField on the derived type).
        private static FieldInfo GetFieldRecursive(Type type, string name)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (f != null)
                    return f;
            }

            return null;
        }

        // Nicify a stored dotted path into a readable label, e.g. "surfaceMaterial.m_CustomColor" -> "Custom Color (Surface Material)".
        // The property leads and whatever contains it follows in parentheses, so a list of nested properties reads down its own names rather than down a repeated parent.
        public static string NicifyPath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;

            var parts = path.Split('.');
            for (var i = 0; i < parts.Length; i++)
                parts[i] = ObjectNames.NicifyVariableName(parts[i]);

            var leaf = parts[parts.Length - 1];
            if (parts.Length == 1)
                return leaf;

            return $"{leaf} ({string.Join(" / ", parts, 0, parts.Length - 1)})";
        }

        #region Internal

        // The abstract bases that can carry a shared "group" entry, in the order their groups are listed.
        // A base qualifies whether or not it declares a definition of its own: every area shares one definition, while each constraint declares its own, and both still form a family.
        // NoAutoStaticsCleanup: immutable config populated once by this initializer; auto-cleanup would null the array and leave no families at all.
        [NoAutoStaticsCleanup] private static readonly Type[] s_FamilyBases = { typeof(PhysicsArea), typeof(PhysicsConstraint) };

        // The component roots this package's inspectors cover, which between them account for every inspector that draws the Custom Properties section.
        // Areas sit under the pose provider and pose sits under the world provider, so three roots reach all five inspectors.
        // Add a root here alongside any new inspector that draws the section, or a component under it will never be offered on the settings page.
        // NoAutoStaticsCleanup: immutable config populated once by this initializer; auto-cleanup would null the array and no component would be offered at all.
        [NoAutoStaticsCleanup] private static readonly Type[] s_SurfaceableRoots = { typeof(PhysicsPoseProvider), typeof(PhysicsWorldProvider), typeof(PhysicsConstraint) };

        // Concrete family members left out when working out the properties a group can offer.
        // The Ignore constraint's definition carries almost nothing, so counting it would cut every constraint group down to a handful of properties and make the group pointless.
        // It remains a member of the family for surfacing: a group property it does not have is skipped, exactly as for any other type.
        // NoAutoStaticsCleanup: immutable config populated once by this initializer; auto-cleanup would Clear the collection and silently empty the exclusion list.
        [NoAutoStaticsCleanup] private static readonly HashSet<Type> s_ExcludedFromSharedFamilyProperties = new()
        {
            typeof(PhysicsConstraintIgnore)
        };

        // Definition value-struct properties that are never surfaceable as a custom component property.
        // Keyed by the definition value type, with serialized paths relative to the definition struct.
        // Central on purpose: the Add-Property picker and the resolve/surface step both read the one predicate below.
        // So a property is dropped from authoring everywhere through a single edit here.
        // Each entry is a property the component already owns through another mechanism, so surfacing it would mislead.
        // NoAutoStaticsCleanup: immutable config populated once by this initializer; auto-cleanup would Clear the collection and silently empty the ignore list.
        [NoAutoStaticsCleanup] private static readonly Dictionary<Type, HashSet<string>> s_IgnoredDefinitionProperties = new()
        {
            // PhysicsPose drives the body position and rotation from the Transform, so they are not authorable here.
            {
                typeof(PhysicsBodyDefinition), new HashSet<string>
                {
                    "m_Position",
                    "m_Rotation"
                }
            },
        };

        #endregion
    }
}
