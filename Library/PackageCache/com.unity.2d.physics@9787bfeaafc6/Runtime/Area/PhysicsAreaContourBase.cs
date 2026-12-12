using Unity.Collections;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Base for area components built from a contour group (one or more contours).
    /// The group is turned into many shapes: filled convex polygons, or closed runs of chain segments, selected by the output type.
    /// Concrete areas differ only in where the contour group comes from.
    /// </summary>
    /// <remarks>
    /// See <see cref="ContourGroupGeometry"/>, <see cref="output"/>, and <see cref="ResolveContourGroup"/>.
    /// </remarks>
    public abstract class PhysicsAreaContourBase : PhysicsArea
    {
        /// <summary>
        /// How a contour group is realized as shapes.
        /// </summary>
        public enum OutputType
        {
            /// <summary>
            /// Filled convex polygons (concave/holes resolved by decomposition and winding).
            /// </summary>
            Polygons,

            /// <summary>
            /// Hollow, one-sided chain segments, one closed run per contour.
            /// </summary>
            Segments
        }

        // Only this assembly can construct (and therefore derive) a contour-area base.
        // A custom area derives PhysicsArea instead, so external assemblies have no accessible constructor here.
        private protected PhysicsAreaContourBase() { }

        /// <summary>
        /// Whether the contour group becomes filled polygons or closed runs of chain segments.
        /// </summary>
        /// <remarks>
        /// Changing this needs a call to <see cref="PhysicsArea.ApplyGeometry"/> to take effect.
        /// The polygon output is steered by <see cref="maxPolygonVertices"/> and <see cref="useDelaunay"/>; the segment output by <see cref="reverseWinding"/>.
        /// </remarks>
        public OutputType output { get => m_Output; set => m_Output = value; }

        /// <summary>
        /// The maximum number of vertices in each convex polygon produced when decomposing the contours.
        /// Used only when the output is polygons.
        /// Changing this needs a call to ApplyGeometry to take effect.
        /// </summary>
        /// <remarks>
        /// Accepted values range from 3 to <see cref="PhysicsConstants.MaxPolygonVertices"/>.
        /// A value outside that range is clamped to the nearest end of it.
        /// A lower value decomposes the contours into more, smaller polygons.
        /// See <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public int maxPolygonVertices { get => m_MaxPolygonVertices; set => m_MaxPolygonVertices = Mathf.Clamp(value, 3, PhysicsConstants.MaxPolygonVertices); }

        /// <summary>
        /// Whether Delaunay tessellation is used when decomposing the contours into convex polygons.
        /// Used only when the output is polygons.
        /// Changing this needs a call to ApplyGeometry to take effect.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public bool useDelaunay { get => m_UseDelaunay; set => m_UseDelaunay = value; }

        /// <summary>
        /// Whether every contour's winding is reversed, which selects the side the one-sided segment makes contact on.
        /// Used only when the output is segments.
        /// Changing this needs a call to ApplyGeometry to take effect.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea.ApplyGeometry"/> and <see cref="ContourGeometry.isClockwise"/>.
        /// </remarks>
        public bool reverseWinding { get => m_ReverseWinding; set => m_ReverseWinding = value; }

        /// <summary>
        /// The number of shapes the decomposition discarded on the last build, such as collinear or near-coincident geometry.
        /// </summary>
        /// <remarks>
        /// A non-zero value can explain thin gaps in the polygon output.
        /// This is always zero for the segment output, which traces each contour directly and so has no decomposition step to discard anything.
        /// </remarks>
        public int rejectedShapeCount { get => m_RejectedShapeCount; protected set => m_RejectedShapeCount = value; }

        // Whether the resolved contour group holds vertices closer together than the minimum edge length.
        // The build merges them rather than failing; the inspector reads this to show a notice explaining that the output differs from the authored data.
        // A group with nothing to build from is a different problem with its own notice, so the group must hold enough vertices before its spacing is worth reporting on.
        internal bool hasTooCloseVertices
        {
            get
            {
                var group = ResolveContourGroup();
                return group != null && group.isValid && !group.areEdgesValid;
            }
        }

        /// <summary>
        /// Whether this area's geometry has a radius that the Transform scale can affect.
        /// </summary>
        /// <remarks>
        /// Returns false: a contour's generated polygons and segments carry no radius, so the inspector's Scale Radius option does not apply. The area's scale still affects vertex positions through the transform matrix.
        /// </remarks>
        protected internal override bool usesScaleRadius => false;

        /// <summary>
        /// Whether this area always produces exactly one shape.
        /// </summary>
        /// <remarks>
        /// Returns false: a contour group becomes any number of shapes, so there is no single shape handle to surface under Info.
        /// </remarks>
        protected internal override bool producesSingleShape => false;

        /// <summary>
        /// The contour group that drives this area (local or from a shared asset).
        /// </summary>
        /// <returns>The contour group to build this area's shapes from, or null when none is resolved.</returns>
        protected abstract ContourGroupGeometry ResolveContourGroup();

        /// <summary>
        /// Produce the identity-space polygon decomposition.
        /// The default decomposes the resolved contour group per instance.
        /// Subclasses with shareable geometry (e.g. a sprite) override this to return a cached result.
        /// The caller owns the returned array and disposes it.
        /// </summary>
        /// <param name="allocator">The allocator for the result, which the caller must dispose.</param>
        /// <returns>The convex polygons the resolved contour group decomposes into, or an empty array when none resolves.</returns>
        protected virtual NativeArray<PolygonGeometry> GetIdentityPolygons(Allocator allocator)
        {
            m_RejectedShapeCount = 0;

            var group = ResolveContourGroup();
            if (group == null || !group.isValid)
                return default;

            var polygons = group.CreatePolygons(PhysicsTransform.identity, clampedMaxPolygonVertices, m_UseDelaunay, out var rejected, allocator);
            m_RejectedShapeCount = rejected;
            return polygons;
        }

        /// <summary>
        /// Produce the identity-space chain-segment decomposition.
        /// The default decomposes the resolved contour group per instance; subclasses with shareable geometry override this.
        /// The caller owns the returned array and disposes it.
        /// </summary>
        /// <param name="allocator">The allocator for the result, which the caller must dispose.</param>
        /// <returns>The chain segments tracing the resolved contour group's edges, or an empty array when none resolves.</returns>
        protected virtual NativeArray<ChainSegmentGeometry> GetIdentitySegments(Allocator allocator)
        {
            // Each contour is traced directly into chain segments, with no decomposition step, so there is nothing to reject.
            m_RejectedShapeCount = 0;

            var group = ResolveContourGroup();
            if (group == null || !group.isValid)
                return default;

            return group.CreateSegments(PhysicsTransform.identity, isLoop: true, allocator);
        }

        /// <summary>
        /// Builds this area's shapes from the resolved contour group, as filled polygons or closed segment runs per <see cref="output"/>.
        /// </summary>
        /// <param name="context">The body, placement and definition to build with, and the calls that create the shapes.</param>
        protected override void GenerateShapes(in PhysicsAreaShapeContext context)
        {
            // A contour turned by its own placement under a non-uniform or mirrored scale is decomposed from a placed copy instead (see TryGetPlacedContourGroup).
            var placed = TryGetPlacedContourGroup(context.relative, out var placedGroup);

            // Get the geometry in identity space (per-instance or cached), then transform into body space.
            switch (output)
            {
                case OutputType.Polygons:
                {
                    var polygons = placed ? GetPlacedPolygons(placedGroup, Allocator.Temp) : GetIdentityPolygons(Allocator.Temp);
                    if (polygons.IsCreated)
                    {
                        PhysicsComposerOutput.EmitPolygons(polygons, context, context.relative, context.applyScaleRadius);
                        polygons.Dispose();
                    }

                    break;
                }

                case OutputType.Segments:
                {
                    var segments = placed ? GetPlacedSegments(placedGroup, Allocator.Temp) : GetIdentitySegments(Allocator.Temp);
                    if (segments.IsCreated)
                    {
                        if (m_ReverseWinding)
                            ReverseWinding(segments);

                        PhysicsComposerOutput.EmitSegments(segments, context, context.relative);
                        segments.Dispose();
                    }

                    break;
                }
            }
        }

        /// <summary>
        /// Adds this area's filled polygon decomposition to a composer as one atomic polygon-batch layer.
        /// </summary>
        /// <remarks>
        /// A single batch keeps a concave or multi-contour source as one operand, so every boolean operation (OR/AND/NOT/XOR) stays correct for it. The identity-space decomposition is transformed into composer space, compacted to the valid pieces, then added.
        /// </remarks>
        /// <param name="composer">Composer to add the layer to.</param>
        /// <param name="areaToComposer">Matrix mapping this area's geometry into the composite's pose space.</param>
        /// <param name="extraTransform">That layer's own placement, applied on top of <paramref name="areaToComposer"/>.</param>
        /// <param name="composite">That layer's composite arguments.</param>
        /// <param name="order">That layer's order among the composite's other layers.</param>
        protected override void AddCompositeLayers(PhysicsComposer composer, Matrix4x4 areaToComposer, PhysicsTransform extraTransform, LayerSettings composite, int order)
            => AddPolygonLayer(composer, GetIdentityPolygons(Allocator.Temp), areaToComposer, extraTransform, composite, order);

        // A composite pulling this area's geometry also passes the rest of the chain to its body, so a contour turned by its own placement turns after the whole chain's scale (see TryGetPlacedContourGroup).
        private protected override void AddCompositeLayers(PhysicsComposer composer, Matrix4x4 areaToComposer, PhysicsTransform extraTransform, LayerSettings composite, int order, Matrix4x4 composerToBody)
        {
            if (!TryGetPlacedContourGroup(composerToBody * areaToComposer, out var placedGroup))
            {
                AddCompositeLayers(composer, areaToComposer, extraTransform, composite, order);
                return;
            }

            AddPolygonLayer(composer, GetPlacedPolygons(placedGroup, Allocator.Temp), areaToComposer, extraTransform, composite, order);
        }

        // Transform an identity-space polygon decomposition into composer space and add its valid pieces as one layer, disposing the decomposition.
        private static void AddPolygonLayer(PhysicsComposer composer, NativeArray<PolygonGeometry> polygons, Matrix4x4 areaToComposer, PhysicsTransform extraTransform, LayerSettings composite, int order)
        {
            if (!polygons.IsCreated)
                return;

            // Contour polygons carry no radius, so radius scaling does not apply.
            PolygonGeometry.Transform(polygons.AsSpan(), areaToComposer, scaleRadius: false);

            var valid = 0;
            for (var i = 0; i < polygons.Length; i++)
            {
                if (polygons[i].isValid)
                    polygons[valid++] = polygons[i];
            }

            if (valid > 0)
                composer.AddLayer(polygons.AsReadOnlySpan().Slice(0, valid), extraTransform, composite.operation, order, composite.curveStride, composite.reverseWinding);

            polygons.Dispose();
        }

        // A copy of the resolved contour group with each contour's own placement applied to its vertices so it turns after the outer matrix's in-plane scale, the same as turning the Transform.
        // The composer and the segment builder take a contour's placement only as a rigid transform, which a non-uniform or mirrored outer scale would skew or turn the wrong way.
        // Returns false, building nothing, when no contour needs this (see PhysicsCompoundTransform.TryGetPlacementAfterScale); the identity-space geometry is used unchanged then, cached or not.
        // The copy is made per build, so it only costs when a contour is actually turned under such a scale.
        private bool TryGetPlacedContourGroup(Matrix4x4 outer, out ContourGroupGeometry placedGroup)
        {
            placedGroup = null;

            var group = ResolveContourGroup();
            if (group == null || !group.isValid)
                return false;

            var needed = false;
            for (var i = 0; i < group.contourCount && !needed; i++)
            {
                var contour = group[i];
                needed = contour != null && PhysicsCompoundTransform.TryGetPlacementAfterScale(outer, contour.transformation, out _);
            }

            if (!needed)
                return false;

            var contours = new ContourGeometry[group.contourCount];
            for (var i = 0; i < contours.Length; i++)
            {
                var contour = group[i];
                if (contour == null || !PhysicsCompoundTransform.TryGetPlacementAfterScale(outer, contour.transformation, out var placement))
                {
                    contours[i] = contour;
                    continue;
                }

                var placedContour = contour.Transform(placement);
                placedContour.transformation = PhysicsTransform.identity;
                contours[i] = placedContour;
            }

            placedGroup = new ContourGroupGeometry(contours);
            return true;
        }

        // Decompose a placed contour group into polygons, recording the rejected count the same as GetIdentityPolygons does.
        private NativeArray<PolygonGeometry> GetPlacedPolygons(ContourGroupGeometry placedGroup, Allocator allocator)
        {
            var polygons = placedGroup.CreatePolygons(PhysicsTransform.identity, clampedMaxPolygonVertices, m_UseDelaunay, out var rejected, allocator);
            m_RejectedShapeCount = rejected;
            return polygons;
        }

        // Trace a placed contour group into chain segments; nothing is decomposed, so nothing is rejected.
        private NativeArray<ChainSegmentGeometry> GetPlacedSegments(ContourGroupGeometry placedGroup, Allocator allocator)
        {
            m_RejectedShapeCount = 0;
            return placedGroup.CreateSegments(PhysicsTransform.identity, isLoop: true, allocator);
        }

        // Flip the winding of a chain-segment batch in place, which flips the side its one-sided collision faces.
        // Each segment carries its own ghosts (ghost1 -> point1 -> point2 -> ghost2), so reversing is a per-segment swap of both pairs, independent of the batch order.
        // That keeps a concatenated multi-contour batch correct, and leaves whatever produced the segments (including a cached decomposition) untouched.
        private static void ReverseWinding(NativeArray<ChainSegmentGeometry> segments)
        {
            for (var i = 0; i < segments.Length; i++)
            {
                var chainSegment = segments[i];
                var segment = chainSegment.segment;

                segments[i] = new ChainSegmentGeometry(SegmentGeometry.Create(segment.point2, segment.point1), chainSegment.ghost2, chainSegment.ghost1);
            }
        }

        // The maximum polygon vertices kept inside the valid range for decomposing.
        // The setter already clamps, but loaded data never passes through it.
        internal int clampedMaxPolygonVertices => Mathf.Clamp(m_MaxPolygonVertices, 3, PhysicsConstants.MaxPolygonVertices);

        #region Internal

        [SerializeField] internal OutputType m_Output = OutputType.Polygons;

        [SerializeField]
        [Range(3, PhysicsConstants.MaxPolygonVertices)]
        [Tooltip("The maximum number of vertices in each convex polygon produced when decomposing the contours.")]
        internal int m_MaxPolygonVertices = PhysicsConstants.MaxPolygonVertices;

        [SerializeField]
        [Tooltip("Whether Delaunay tessellation is used when decomposing the contours into convex polygons; it is generally higher quality.")]
        internal bool m_UseDelaunay = true;

        [SerializeField]
        [Tooltip("Whether every contour's winding is reversed, flipping the side the one-sided segment makes contact on.")]
        internal bool m_ReverseWinding;

        // The last build's discard count, reset at the start of every decomposition so a stale value never lingers.
        private int m_RejectedShapeCount;

        #endregion
    }
}
