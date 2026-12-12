using System;
using System.Collections.Generic;
using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// Non-generic base for the per-object configuration assets.
    /// Exposes the Changed event so a component can subscribe to any config asset without knowing the wrapped type.
    /// </summary>
    /// <remarks>
    /// See <see cref="Changed"/>.
    /// </remarks>
    public abstract class PhysicsAssetBase : ScriptableObject
    {
        // Only this assembly can construct (and therefore derive) an asset base.
        // Users consume the provided concrete assets; custom asset types are not a derivation point.
        private protected PhysicsAssetBase() { }

        /// <summary>
        /// Raised when the asset is edited in the Editor.
        /// Components holding this asset subscribe while enabled and re-apply it to their live physics object.
        /// </summary>
        /// <remarks>
        /// Subscribe and unsubscribe on the main thread only.
        /// </remarks>
        public event Action Changed
        {
            // Backed by a retained-capacity subscriber list rather than a multicast delegate.
            // One component subscribes per asset user, so the subscriber count scales with live objects; multicast would copy that whole list on every subscribe/unsubscribe.
            add => (m_Changed ??= new PhysicsEventList()).Add(value);
            remove => m_Changed?.Remove(value);
        }

        // The Changed subscriber list, created on first subscribe; null while nothing has ever subscribed.
        private PhysicsEventList m_Changed;

        // Raised by the generic subclass from its OnValidate; an event cannot be invoked by a derived class.
        private protected void RaiseChanged() => m_Changed?.Invoke();

        // Editor-only tooling hook: lets the scene geometry-editing tool fire Changed after writing `value` directly.
        // The inspector path calls OnValidate, but writing `value` + SetDirty does not reliably do so.
        // Firing Changed here ensures every subscribed component re-applies the shared asset.
        internal void NotifyChanged() => RaiseChanged();

        /// <summary>
        /// Whether an asset reference was assigned to something that has since been destroyed (e.g. the asset file was deleted).
        /// </summary>
        /// <remarks>
        /// A genuinely unassigned reference is a real null, so <see cref="object.ReferenceEquals(object,object)"/> reports it as null.
        /// A destroyed-but-still-referenced object is a "fake null": Unity's own equality operator reports it as null, but the
        /// underlying C# reference is not, so <see cref="object.ReferenceEquals(object,object)"/> reports it as not null.
        /// This distinguishes the two: only the latter case is missing.
        /// </remarks>
        internal static bool IsMissing(UnityEngine.Object reference) => !ReferenceEquals(reference, null) && reference == null;

        // Serialized field name of the wrapped value; nameof cannot reach open-generic members, so this constant is the editor binding source of truth.
        internal const string ValueFieldName = "value";

        // Editor-only tooling hook: serialized field names within the wrapped value the asset editor hides when it flattens the struct.
        // Used for placement fields a component drives from the Transform rather than the asset.
        // Default none; a concrete asset overrides to list them.
        internal virtual IReadOnlyList<string> hiddenValueFields => Array.Empty<string>();
    }

    /// <summary>
    /// Holds one set of settings as a project asset, so many components can share it.
    /// Assign one to a component's definition asset slot and the component uses the asset instead of the settings stored on itself, which lets you change them for every component at once rather than one at a time.
    /// </summary>
    /// <remarks>
    /// Editing the asset in the Inspector updates every component using it straight away, in both edit mode and Play mode.
    /// Setting <see cref="value"/> from a script is different: nothing is watching for that, so afterwards call the matching apply method on the components concerned, which is <see cref="PhysicsArea.ApplyDefinition"/>, <see cref="PhysicsPose.ApplyDefinition"/>, <see cref="PhysicsConstraint.ApplyDefinition"/>, or <see cref="PhysicsWorldProvider.Apply"/> for a simulation. The same applies in a player build, where the automatic Inspector path does not exist at all.
    /// Deleting the asset while a component still references it leaves that component with no usable settings, rather than quietly falling back to what it held before the asset was assigned.
    /// </remarks>
    /// <typeparam name="T">The settings this asset holds.</typeparam>
    public abstract class PhysicsAssetBase<T> : PhysicsAssetBase
    {
        // Only this assembly can construct (and therefore derive) a typed asset base.
        // Users consume the provided concrete assets; custom asset types are not a derivation point.
        // Seeds value with the API default before deserialization, so a field missing from an asset saved by an older version keeps its default rather than zero.
        private protected PhysicsAssetBase() => Reset();

        /// <summary>
        /// The settings this asset holds.
        /// </summary>
        /// <remarks>
        /// Editing this in the Inspector updates every component using the asset automatically. Setting it from a script does not, so call the component's apply method afterwards. See <see cref="PhysicsAssetBase{T}"/>.
        /// </remarks>
        public T value;

        /// <summary>
        /// The API-defined default the wrapped value is seeded with on creation.
        /// </summary>
        /// <remarks>
        /// See <see cref="value"/>.
        /// </remarks>
        private protected abstract T defaultValue { get; }

        // Called on construction and by the Editor when the asset is first created or reset; seeds value with the API default.
        private void Reset() => value = defaultValue;

        // Called by the Editor when the asset is edited; notifies subscribed components.
        private void OnValidate() => RaiseChanged();

        // Called when the asset is destroyed (e.g. deleted from the Project window while still referenced).
        // Notifies subscribed components so they rebuild against the now-missing reference instead of keeping stale live values.
        private void OnDestroy() => RaiseChanged();
    }
}
