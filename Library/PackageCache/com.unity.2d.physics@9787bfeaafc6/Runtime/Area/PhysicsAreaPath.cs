using Unity.Collections;
using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Adds an open run of joined, one-sided physics shapes to the physics body of the <see cref="PhysicsPose"/> on this GameObject or a parent.
    /// Use this for a surface something travels along, such as a ground line or a wall, where each pair of neighbouring vertices becomes one shape.
    /// </summary>
    /// <remarks>
    /// The path geometry comes from the local <see cref="geometry"/>, or from a shared <see cref="geometryAsset"/> when one is assigned. See <see cref="PathGeometry"/> for how the vertices become shapes, and what happens at the two ends.
    /// </remarks>
    [AddComponentMenu("Physics 2D (Core)/Physics Area Path", 35)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsAreaPath.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsAreaPath : PhysicsArea
    {
        /// <summary>
        /// The path geometry used when no geometry asset is assigned.
        /// </summary>
        /// <remarks>
        /// Changing this does not update the running shapes until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// Read <see cref="activeGeometry"/> for the geometry currently in use.
        /// </remarks>
        public PathGeometry geometry
        {
            get => m_Geometry;
            set => m_Geometry = value;
        }

        /// <summary>
        /// An optional shared path geometry asset that overrides the local geometry.
        /// </summary>
        /// <remarks>
        /// See <see cref="geometry"/>. When assigned, this asset provides the geometry; when empty, the local geometry is used.
        /// Changing this does not update the running shapes until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public PhysicsPathGeometry geometryAsset
        {
            get => m_GeometryAsset;
            set
            {
                m_GeometryAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// The path geometry currently in use.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="geometryAsset"/> value when an asset is assigned, otherwise the local <see cref="geometry"/>.
        /// It reflects the authored settings, not the live state of the shapes.
        /// </remarks>
        public PathGeometry activeGeometry => PhysicsPathGeometry.Resolve(m_GeometryAsset, m_Geometry);

        /// <summary>
        /// Whether the path's segments are built with clockwise winding, which selects the side that makes contact.
        /// </summary>
        /// <remarks>
        /// Clockwise places the contact surface on the right of the authored vertex order, so a path authored left to right makes contact from below.
        /// The default (anti-clockwise) places it on the left, so the same path makes contact from above.
        /// Changing this does not update the running shapes until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// See <see cref="ContourGeometry.isClockwise"/> for the same rule on contours.
        /// </remarks>
        public bool clockwise
        {
            get => m_Clockwise;
            set => m_Clockwise = value;
        }

        /// <summary>
        /// The optional shared geometry asset assigned to this area, or null when it has none.
        /// </summary>
        protected internal override PhysicsAssetBase geometryAssetBase => m_GeometryAsset;

        /// <summary>
        /// Whether this area's geometry has a radius that the Transform scale can affect.
        /// </summary>
        /// <remarks>
        /// Returns false: chain-segment geometry has no radius, so the inspector's Scale Radius option does not apply.
        /// </remarks>
        protected internal override bool usesScaleRadius => false;

        /// <summary>
        /// Whether this area is eligible to be referenced by a Pose-kind <see cref="PhysicsAreaComposite.CompositeLayer"/>.
        /// </summary>
        /// <remarks>
        /// Returns false: an open path encloses no area, so it is not valid composer input.
        /// </remarks>
        protected internal override bool canContributeToComposer => false;

        /// <summary>
        /// Whether this area always produces exactly one shape.
        /// </summary>
        /// <remarks>
        /// Returns false: a path produces one chain-segment shape per authored edge, so it is a multi-shape area.
        /// </remarks>
        protected internal override bool producesSingleShape => false;

        /// <summary>
        /// Whether this area's geometry can be edited with the Scene view geometry tool.
        /// </summary>
        /// <remarks>
        /// Returns true: the path's vertex list is a hand-editable value the tool can write back.
        /// </remarks>
        protected internal override bool supportsGeometryEditing => true;

        /// <summary>
        /// Builds this path's chain-segment shapes from <see cref="activeGeometry"/>.
        /// </summary>
        /// <param name="context">The body, placement and definition to build with, and the calls that create the shapes.</param>
        protected override void GenerateShapes(in PhysicsAreaShapeContext context)
        {
            var segments = activeGeometry.CreateSegments(m_Clockwise, Allocator.Temp);
            if (!segments.IsCreated)
                return;

            // The segments are built at identity, so EmitSegments folds in the body-relative transform, which already carries this area's transformation.
            PhysicsComposerOutput.EmitSegments(segments, context, context.relative);
            segments.Dispose();
        }

        /// <summary>
        /// Re-applies this path's geometry to its live shapes.
        /// When the segment count is unchanged the shapes are updated in place without recreating them (the body is woken); a changed count rebuilds the shapes.
        /// Geometry with vertices close enough to merge also rebuilds, since merging changes the built count.
        /// </summary>
        public override void ApplyGeometry()
        {
            RaiseContributionChanged();

            var pathGeometry = activeGeometry;

            // A changed segment count (vertices added or removed) cannot be an in-place batch update, so fall back to a full rebuild.
            // The same goes for geometry with vertices close enough to merge (isValid false): the built count no longer matches the authored count, and the rebuild merges them.
            if (!hasShapes || !pathGeometry.isValid || pathGeometry.segmentCount != shapeCount || !TryGetRelativeMatrix(out var relative))
            {
                Rebuild();
                return;
            }

            // Same count: recompute the segments at identity, fold in the compound transformation on top of the pose-relative matrix (matching the build path), then write them onto the existing shapes in one batch.
            var segments = new NativeArray<ChainSegmentGeometry>(pathGeometry.segmentCount, Allocator.Temp);
            pathGeometry.UpdateSegments(segments, m_Clockwise);
            ChainSegmentGeometry.Transform(segments.AsSpan(), transformation.ComposeWith(relative));
            PhysicsShape.SetBatchGeometry(shapeSpan, segments.AsReadOnlySpan());
            segments.Dispose();
        }

        /// <summary>
        /// Brings this path's shapes in step with an edit, in place when the segment count is unchanged.
        /// </summary>
        /// <remarks>
        /// Writes whatever changed in the definition, user data or callbacks to the shapes, then re-applies the geometry.
        /// See <see cref="PhysicsArea.ApplyDefinitionChanges"/> and <see cref="ApplyGeometry"/>.
        /// </remarks>
        /// <param name="context">The body, placement and definition the shapes were built with, and why they are being changed.</param>
        protected override void UpdateShapes(in PhysicsAreaShapeContext context)
        {
            ApplyDefinitionChanges(context.reasons);
            ApplyGeometry();
        }

        #region Internal

        // The serialized field name of the winding state, used by the editor to look up the property by name.
        internal const string ClockwiseFieldName = nameof(m_Clockwise);

        [SerializeField] internal PathGeometry m_Geometry = PathGeometry.defaultGeometry;
        [SerializeField] private PhysicsPathGeometry m_GeometryAsset;
        [SerializeField] private bool m_Clockwise;

        #endregion
    }
}
