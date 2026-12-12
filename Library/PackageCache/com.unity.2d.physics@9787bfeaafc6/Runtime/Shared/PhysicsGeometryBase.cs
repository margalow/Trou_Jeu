namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// The base every geometry asset shares, so a reference slot typed to this accepts any of them while rejecting the definition assets.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsGeometry{T}"/> for what a geometry asset is and how sharing one works.
    /// </remarks>
    public abstract class PhysicsGeometryBase : PhysicsAssetBase
    {
        // Only this assembly can construct (and therefore derive) a geometry asset base.
        // Users consume the provided concrete geometry assets; custom asset types are not a derivation point.
        private protected PhysicsGeometryBase() { }

        // Try to express this asset's geometry as a single shape proxy (circle, capsule, polygon, segment, or chain segment).
        // Returns false when the asset cannot be represented as one proxy, e.g. a multi-contour group.
        // The composer uses only the filled proxy types (circle, capsule, polygon); the others are valid proxies but are ignored when compositing.
        internal abstract bool TryGetShapeProxy(out PhysicsShape.ShapeProxy proxy);

        // Whether this asset's shape kind is one a composite can build, independent of whether its current value is valid.
        // Fixed per asset type: a circle asset only ever yields a circle, so PhysicsAreaComposite can refuse an unusable asset the moment its layer is written.
        internal virtual bool isComposable => false;
    }

    /// <summary>
    /// Holds one piece of geometry as a project asset, so several areas can share it.
    /// Assign one to an area's geometry asset slot and that area uses the asset instead of the geometry stored on the component itself, which lets you change the shape in a single place rather than on every component.
    /// </summary>
    /// <remarks>
    /// Create one from the Assets menu, under Create &gt; 2D &gt; Physics (Core) &gt; Area. A new asset starts at the same default value the geometry type itself uses.
    /// Editing the asset in the Inspector updates every area using it straight away, in both edit mode and Play mode, so you can change a shared shape and watch every area take it.
    /// Setting <see cref="value"/> from a script is different: nothing is watching for that, so call <see cref="PhysicsArea.ApplyGeometry"/> on the areas concerned. The same applies in a player build, where the automatic Inspector path does not exist at all.
    /// Deleting the asset while an area still references it leaves that area with no usable geometry, rather than quietly falling back to the geometry the component held before the asset was assigned.
    /// </remarks>
    /// <typeparam name="T">The geometry this asset holds.</typeparam>
    public abstract class PhysicsGeometry<T> : PhysicsGeometryBase
    {
        // Only this assembly can construct (and therefore derive) a typed geometry asset base.
        // Users consume the provided concrete geometry assets; custom asset types are not a derivation point.
        // Seeds value with the API default before deserialization, so a field missing from an asset saved by an older version keeps its default rather than zero.
        private protected PhysicsGeometry() => Reset();

        /// <summary>
        /// The geometry this asset holds.
        /// </summary>
        /// <remarks>
        /// Editing this in the Inspector updates every area using the asset automatically. Setting it from a script does not, so call <see cref="PhysicsArea.ApplyGeometry"/> on those areas afterwards.
        /// </remarks>
        public T value;

        /// <summary>
        /// Resolve an asset-or-local geometry slot: an unassigned reference (a real null) falls back to <paramref name="local"/>.
        /// </summary>
        /// <remarks>
        /// A reference that was assigned but has since been destroyed (e.g. the asset was deleted) is not treated as a
        /// fallback candidate: it returns <c>default(T)</c>, which reads as invalid, rather than silently reverting to
        /// stale local data the user may not expect to see again.
        /// </remarks>
        internal static T Resolve(PhysicsGeometry<T> asset, T local) => ReferenceEquals(asset, null) ? local : (asset != null ? asset.value : default);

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
        // Notifies subscribed components so they rebuild against the now-missing reference instead of keeping stale live shapes.
        private void OnDestroy() => RaiseChanged();
    }
}
