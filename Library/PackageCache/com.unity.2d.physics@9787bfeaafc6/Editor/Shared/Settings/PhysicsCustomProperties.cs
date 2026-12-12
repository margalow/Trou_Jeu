using System;
using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    /// <summary>
    /// Project asset listing, per concrete component type, which definition properties are surfaced to the Custom Properties section on that component's inspector.
    /// This is authoring-only configuration with no runtime effect; it is assigned via Project Settings under Physics Core 2D > Package.
    /// </summary>
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsCustomProperties.asset")]
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Custom Properties", fileName = nameof(PhysicsCustomProperties), order = 47)]
    internal sealed class PhysicsCustomProperties : ScriptableObject
    {
        /// <summary>
        /// The surfaced property paths configured for one concrete component type.
        /// </summary>
        [Serializable]
        internal sealed class TypeEntry
        {
            // Full type name of the concrete component, e.g. "Unity.U2D.Physics.PhysicsAreaCircle".
            public string typeName;

            // Paths relative to the component's definition struct, e.g. "surfaceMaterial.customColor".
            // A path a component does not have is skipped when surfacing, so a stale one is harmless.
            public List<string> properties = new();
        }

        /// <summary>
        /// One property surfaced on a concrete component type by a family group it derives from, along with the group's friendly label.
        /// </summary>
        internal readonly struct InheritedProperty
        {
            public readonly string path;
            public readonly string groupLabel;

            public InheritedProperty(string path, string groupLabel)
            {
                this.path = path;
                this.groupLabel = groupLabel;
            }
        }

        /// <summary>
        /// An optional display name baked into this asset, shown as its label on the Package settings page and as the title of the component's Custom Properties section.
        /// </summary>
        public string Name => m_DisplayName;

        internal static void RaiseChanged() => Changed?.Invoke();
        internal static void ClearSubscribers() => Changed = null;

        private void OnValidate() => RaiseChanged();

        /// <summary>
        /// The property paths configured directly against a concrete component type, or null when none are configured.
        /// This excludes anything inherited from a family group; see GetEffectivePaths for the merged set.
        /// </summary>
        public IReadOnlyList<string> GetPaths(Type componentType)
        {
            if (componentType == null)
                return null;

            var fullName = componentType.FullName;
            foreach (var entry in m_Types)
                if (entry != null && entry.typeName == fullName)
                    return entry.properties;

            return null;
        }

        /// <summary>
        /// The property paths IN EFFECT for a concrete component type, in the order they should be surfaced.
        /// Paths from any configured family group whose type is a base of this component come first (the "group run"), then the type's own (the "own run").
        /// Duplicates are dropped with the group winning. Null when nothing applies.
        /// </summary>
        public IReadOnlyList<string> GetEffectivePaths(Type componentType)
        {
            if (componentType == null)
                return null;

            var definitionValueType = PhysicsDefinitionCatalog.GetDefinitionValueType(componentType);

            List<string> result = null;
            var seen = new HashSet<string>();

            foreach (var groupPass in s_BothPasses)
            {
                foreach (var entry in m_Types)
                {
                    if (!Matches(entry, componentType, groupPass))
                        continue;

                    foreach (var path in entry.properties)
                    {
                        if (string.IsNullOrEmpty(path))
                            continue;

                        // The same central ignore list the Add-Property picker uses, so a property dropped from authoring never surfaces even if an older stored path still names it.
                        if (PhysicsDefinitionCatalog.IsIgnoredDefinitionProperty(definitionValueType, path))
                            continue;

                        if (!seen.Add(path))
                            continue;

                        result ??= new List<string>();
                        result.Add(path);
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// The properties a concrete component type inherits from the family groups configured in this asset, each paired with the group's friendly label.
        /// Deduplicated by path in group order. Empty when the type inherits nothing, and always empty for a family type, which has no base to inherit from.
        /// </summary>
        public List<InheritedProperty> GetInheritedProperties(Type componentType)
        {
            var result = new List<InheritedProperty>();
            if (componentType == null)
                return result;

            var seen = new HashSet<string>();
            foreach (var entry in m_Types)
            {
                if (!Matches(entry, componentType, groupPass: true))
                    continue;

                var label = PhysicsDefinitionCatalog.FamilyLabel(ResolveType(entry.typeName));
                foreach (var path in entry.properties)
                {
                    if (string.IsNullOrEmpty(path) || !seen.Add(path))
                        continue;

                    result.Add(new InheritedProperty(path, label));
                }
            }

            return result;
        }

        #region Internal

        // Whether a stored entry applies to a component type on the given pass.
        // The group pass matches an entry whose type is a PROPER base of the component (a family group such as PhysicsArea).
        // The own pass matches the exact type by full name, which is what lets a user's own component, declared in a separate assembly, resolve at all.
        private static bool Matches(TypeEntry entry, Type componentType, bool groupPass)
        {
            if (entry == null || string.IsNullOrEmpty(entry.typeName))
                return false;

            if (!groupPass)
                return entry.typeName == componentType.FullName;

            var type = ResolveType(entry.typeName);
            return type != null && type != componentType && type.IsAssignableFrom(componentType);
        }

        // Resolve a stored full type name through the runtime assembly, where the components and their family bases live.
        // Null for a name that assembly does not carry, which covers a user's own component type.
        private static Type ResolveType(string typeName) => typeof(PhysicsArea).Assembly.GetType(typeName);

        // The two passes GetEffectivePaths makes, group first so a group-surfaced property wins over the same path on the concrete type.
        private static readonly bool[] s_BothPasses = { true, false };

        // An optional, human-readable identity for this settings asset, baked in so it travels between projects.
        // The Package page shows it as an editable row label; a blank name falls back to "Custom Properties" on the component's inspector section.
        // Named m_DisplayName, not m_Name: UnityEngine.Object already serializes a native m_Name (the object name).
        [SerializeField] internal string m_DisplayName;

        [SerializeField] internal List<TypeEntry> m_Types = new();

        // Raised when any settings asset is edited, or the live assignment changes.
        // Open component inspectors subscribe so they can rebuild their Custom Properties section without a reselect.
        // Editor-only and static; nulled on code unload (see PhysicsComponentEditor) to drop stale handlers.
        // NoAutoStaticsCleanup: that OnCodeUnloading hook owns the cleanup, and subscribers attach/detach with their UI, so it must not auto-null on a play-mode transition.
        [NoAutoStaticsCleanup]
        internal static event Action Changed;

        #endregion
    }
}
