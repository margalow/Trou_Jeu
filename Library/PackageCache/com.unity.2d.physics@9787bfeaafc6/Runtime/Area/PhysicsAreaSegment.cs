using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Adds a single line segment physics shape to the physics body of the <see cref="PhysicsPose"/> on this GameObject or a parent.
    /// A segment encloses no space and makes contact on one side only, so use it for a wall or floor something can pass behind. For several joined segments use <see cref="PhysicsAreaPath"/>.
    /// </summary>
    /// <remarks>
    /// The segment geometry comes from the local <see cref="geometry"/>, or from a shared <see cref="geometryAsset"/> when one is assigned.
    /// </remarks>
    [AddComponentMenu("Physics 2D (Core)/Physics Area Segment", 34)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsAreaSegment.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsAreaSegment : PhysicsAreaPrimitiveBase
    {
        /// <summary>
        /// The segment geometry used when no geometry asset is assigned.
        /// </summary>
        /// <remarks>
        /// Changing this does not update the running shape until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// Read <see cref="activeGeometry"/> for the geometry currently in use.
        /// </remarks>
        public SegmentGeometry geometry
        {
            get => m_Geometry;
            set => m_Geometry = value;
        }

        /// <summary>
        /// An optional shared segment geometry asset that overrides the local geometry.
        /// </summary>
        /// <remarks>
        /// See <see cref="geometry"/>. When assigned, this asset provides the geometry; when empty, the local geometry is used.
        /// Changing this does not update the running shape until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public PhysicsSegmentGeometry geometryAsset
        {
            get => m_GeometryAsset;
            set
            {
                m_GeometryAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// The segment geometry currently in use.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="geometryAsset"/> value when an asset is assigned, otherwise the local <see cref="geometry"/>.
        /// It reflects the authored settings, not the live state of the shape.
        /// </remarks>
        public SegmentGeometry activeGeometry => PhysicsSegmentGeometry.Resolve(m_GeometryAsset, m_Geometry);

        /// <summary>
        /// The optional shared geometry asset assigned to this area, or null when it has none.
        /// </summary>
        protected internal override PhysicsAssetBase geometryAssetBase => m_GeometryAsset;

        /// <summary>
        /// Whether this area's geometry has a radius that the Transform scale can affect.
        /// </summary>
        /// <remarks>
        /// Returns false: segment geometry has no radius, so the inspector's Scale Radius option does not apply.
        /// </remarks>
        protected internal override bool usesScaleRadius => false;

        /// <summary>
        /// Whether this area is eligible to be referenced by a Pose-kind <see cref="PhysicsAreaComposite.CompositeLayer"/>.
        /// </summary>
        /// <remarks>
        /// Returns false: a segment encloses no area, so it is not valid composer input.
        /// </remarks>
        protected internal override bool canContributeToComposer => false;

        /// <summary>
        /// Whether this area's geometry can be edited with the Scene view geometry tool.
        /// </summary>
        /// <remarks>
        /// Returns true: the segment geometry is a hand-editable value the tool can write back.
        /// </remarks>
        protected internal override bool supportsGeometryEditing => true;

        // Resolves the geometry actually used to build a shape: the asset value when assigned, otherwise the local value.
        // Segment geometry has no radius, so scaleRadius is not applicable.
        // A reference that was assigned but has since been destroyed (e.g. the asset was deleted) is never a fallback
        // candidate: this reports invalid directly, rather than silently reverting to the local geometry.
        private bool TryResolveGeometry(Matrix4x4 relative, out SegmentGeometry segmentGeometry)
        {
            if (PhysicsAssetBase.IsMissing(m_GeometryAsset))
            {
                segmentGeometry = default;
                return false;
            }

            segmentGeometry = activeGeometry.Transform(relative);
            return segmentGeometry.isValid;
        }

        /// <summary>
        /// Builds this area's segment shape from <see cref="activeGeometry"/>.
        /// </summary>
        /// <param name="context">The body, placement and definition to build with, and the calls that create the shape.</param>
        /// <returns>The created shape, or an invalid shape when the geometry is invalid or missing.</returns>
        protected override PhysicsShape BuildShape(in PhysicsAreaShapeContext context)
            => TryResolveGeometry(context.relative, out var geo) ? context.CreateShape(geo) : default;

        /// <summary>
        /// Writes <see cref="activeGeometry"/> onto the live shape's <c>segmentGeometry</c>.
        /// </summary>
        /// <param name="physicsShape">Live shape to update.</param>
        /// <param name="relative">Matrix mapping the geometry into the body's local space.</param>
        /// <param name="applyScaleRadius">Unused: segment geometry has no radius.</param>
        protected override void ApplyGeometryToShape(PhysicsShape physicsShape, Matrix4x4 relative, bool applyScaleRadius)
        {
            if (TryResolveGeometry(relative, out var geo))
                physicsShape.segmentGeometry = geo;
        }

        #region Internal

        [SerializeField] internal SegmentGeometry m_Geometry = SegmentGeometry.defaultGeometry;
        [SerializeField] private PhysicsSegmentGeometry m_GeometryAsset;

        #endregion
    }
}
