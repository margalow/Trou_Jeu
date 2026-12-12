using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Adds a single capsule physics shape to the physics body of the <see cref="PhysicsPose"/> on this GameObject or a parent.
    /// Use this when the shape is always a capsule; use <see cref="PhysicsAreaPrimitive"/> instead if you want to switch between shape types on one component.
    /// </summary>
    /// <remarks>
    /// The capsule geometry comes from the local <see cref="geometry"/>, or from a shared <see cref="geometryAsset"/> when one is assigned.
    /// </remarks>
    [AddComponentMenu("Physics 2D (Core)/Physics Area Capsule", 32)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsAreaCapsule.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsAreaCapsule : PhysicsAreaPrimitiveBase
    {
        /// <summary>
        /// The capsule geometry used when no geometry asset is assigned.
        /// </summary>
        /// <remarks>
        /// Changing this does not update the running shape until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// Read <see cref="activeGeometry"/> for the geometry currently in use.
        /// </remarks>
        public CapsuleGeometry geometry
        {
            get => m_Geometry;
            set => m_Geometry = value;
        }

        /// <summary>
        /// An optional shared capsule geometry asset that overrides the local geometry.
        /// </summary>
        /// <remarks>
        /// See <see cref="geometry"/>. When assigned, this asset provides the geometry; when empty, the local geometry is used.
        /// Changing this does not update the running shape until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public PhysicsCapsuleGeometry geometryAsset
        {
            get => m_GeometryAsset;
            set
            {
                m_GeometryAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// The capsule geometry currently in use.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="geometryAsset"/> value when an asset is assigned, otherwise the local <see cref="geometry"/>.
        /// It reflects the authored settings, not the live state of the shape.
        /// </remarks>
        public CapsuleGeometry activeGeometry => PhysicsCapsuleGeometry.Resolve(m_GeometryAsset, m_Geometry);

        /// <summary>
        /// The optional shared geometry asset assigned to this area, or null when it has none.
        /// </summary>
        protected internal override PhysicsAssetBase geometryAssetBase => m_GeometryAsset;

        /// <summary>
        /// Whether this area's geometry can be edited with the Scene view geometry tool.
        /// </summary>
        /// <remarks>
        /// Returns true: the capsule geometry is a hand-editable value the tool can write back.
        /// </remarks>
        protected internal override bool supportsGeometryEditing => true;

        // Resolves the geometry actually used to build a shape: the asset value when assigned, otherwise the local value.
        // A reference that was assigned but has since been destroyed (e.g. the asset was deleted) is never a fallback
        // candidate: this reports invalid directly, rather than silently reverting to the local geometry.
        private bool TryResolveGeometry(Matrix4x4 relative, bool applyScaleRadius, out CapsuleGeometry capsuleGeometry)
        {
            if (PhysicsAssetBase.IsMissing(m_GeometryAsset))
            {
                capsuleGeometry = default;
                return false;
            }

            capsuleGeometry = activeGeometry.Transform(relative, applyScaleRadius);
            return capsuleGeometry.isValid;
        }

        /// <summary>
        /// Builds this area's capsule shape from <see cref="activeGeometry"/>.
        /// </summary>
        /// <param name="context">The body, placement and definition to build with, and the calls that create the shape.</param>
        /// <returns>The created shape, or an invalid shape when the geometry is invalid or missing.</returns>
        protected override PhysicsShape BuildShape(in PhysicsAreaShapeContext context)
            => TryResolveGeometry(context.relative, context.applyScaleRadius, out var geo) ? context.CreateShape(geo) : default;

        /// <summary>
        /// Writes <see cref="activeGeometry"/> onto the live shape's <c>capsuleGeometry</c>.
        /// </summary>
        /// <param name="physicsShape">Live shape to update.</param>
        /// <param name="relative">Matrix mapping the geometry into the body's local space.</param>
        /// <param name="applyScaleRadius">Whether the scale carried by <paramref name="relative"/> also scales the radius.</param>
        protected override void ApplyGeometryToShape(PhysicsShape physicsShape, Matrix4x4 relative, bool applyScaleRadius)
        {
            if (TryResolveGeometry(relative, applyScaleRadius, out var geo))
                physicsShape.capsuleGeometry = geo;
        }

        /// <summary>
        /// Adds this area's capsule geometry to a composer as one layer.
        /// </summary>
        /// <param name="composer">Composer to add the layer to.</param>
        /// <param name="areaToComposer">Matrix mapping this area's geometry into the composite's pose space.</param>
        /// <param name="extraTransform">That layer's own placement, applied on top of <paramref name="areaToComposer"/>.</param>
        /// <param name="composite">That layer's composite arguments.</param>
        /// <param name="order">That layer's order among the composite's other layers.</param>
        protected override void AddCompositeLayers(PhysicsComposer composer, Matrix4x4 areaToComposer, PhysicsTransform extraTransform, LayerSettings composite, int order)
        {
            if (TryResolveGeometry(areaToComposer, scaleRadius, out var geo))
                composer.AddLayer(geo, extraTransform, composite.operation, order, composite.curveStride, composite.reverseWinding);
        }

        #region Internal

        [SerializeField] internal CapsuleGeometry m_Geometry = CapsuleGeometry.defaultGeometry;
        [SerializeField] private PhysicsCapsuleGeometry m_GeometryAsset;

        #endregion
    }
}
