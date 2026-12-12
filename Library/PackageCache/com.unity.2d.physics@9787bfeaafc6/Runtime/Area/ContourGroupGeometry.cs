using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// One or more contours that together describe the whole shape of a contour-based area.
    /// Because the contours combine under the odd-winding rule, a group can describe a region with holes in it, or several disconnected islands, which a single outline cannot.
    /// </summary>
    /// <remarks>
    /// This is the geometry the contour-based areas work from: <see cref="PhysicsAreaContour"/> exposes it for you to author directly, and <see cref="PhysicsAreaSprite"/> fills one in from a sprite outline.
    /// An anti-clockwise contour encloses solid space, a clockwise contour overlapping it cuts a hole, and contours that do not overlap become separate islands.
    /// <see cref="CreatePolygons(PhysicsTransform, Allocator)"/> unions every contour and decomposes the result into convex polygons, since the engine takes only convex shapes with a limited vertex count.
    /// <see cref="CreateSegments"/> instead converts each contour into its own closed chain of one-sided segments, and returns them concatenated.
    /// Each contour keeps its own placement (<see cref="ContourGeometry.transformation"/>), applied within whatever transform you pass, so one contour can be moved and turned relative to the others.
    /// A group is a managed object with no fixed size, so treat it as setup data rather than per-frame data: <see cref="Transform(PhysicsTransform)"/> and its overloads each allocate a new group, and the conversion methods return native arrays you must dispose after use.
    /// See also <see cref="defaultGeometry"/>, <see cref="isValid"/>, and <see cref="areEdgesValid"/>.
    /// </remarks>
    [Serializable]
    public sealed class ContourGroupGeometry : IEnumerable<ContourGeometry>
    {
        /// <summary>
        /// Create an empty group.
        /// </summary>
        public ContourGroupGeometry() => m_Contours = new List<ContourGeometry>();

        /// <summary>
        /// Create a group from a sequence of contours.
        /// </summary>
        /// <param name="contours">The contours to copy into the group, in order.</param>
        public ContourGroupGeometry(IEnumerable<ContourGeometry> contours) => m_Contours = new List<ContourGeometry>(contours);

        /// <summary>
        /// A default group: a single default contour.
        /// Returns a NEW instance on every access.
        /// </summary>
        /// <remarks>
        /// See <see cref="ContourGeometry.defaultGeometry"/>.
        /// </remarks>
        public static ContourGroupGeometry defaultGeometry => new(new[] { ContourGeometry.defaultGeometry });

        /// <summary>
        /// The number of contours in the group.
        /// </summary>
        public int contourCount => m_Contours.Count;

        /// <summary>
        /// Get the contour at the given index.
        /// </summary>
        /// <param name="index">The zero-based contour index.</param>
        public ContourGeometry this[int index] => m_Contours[index];

        /// <summary>
        /// Whether the group has at least one contour and every contour is valid.
        /// </summary>
        public bool isValid
        {
            get
            {
                if (m_Contours.Count == 0)
                    return false;

                for (var i = 0; i < m_Contours.Count; i++)
                {
                    var contour = m_Contours[i];
                    if (contour == null || !contour.isValid)
                        return false;
                }

                return true;
            }
        }

        /// <summary>
        /// Whether every contour in the group has all its edges long enough to build from.
        /// </summary>
        /// <remarks>
        /// A group holding no contour has no edge at all, so it reports false rather than passing a check it never took part in, as does a group holding an empty contour.
        /// See <see cref="ContourGeometry.areEdgesValid"/>.
        /// </remarks>
        public bool areEdgesValid
        {
            get
            {
                if (m_Contours.Count == 0)
                    return false;

                for (var i = 0; i < m_Contours.Count; i++)
                {
                    var contour = m_Contours[i];
                    if (contour == null || !contour.areEdgesValid)
                        return false;
                }

                return true;
            }
        }

        /// <summary>
        /// Append a contour to the group.
        /// </summary>
        /// <param name="contour">The contour to append.</param>
        public void Add(ContourGeometry contour) => m_Contours.Add(contour);

        /// <summary>
        /// Insert a contour at the given index.
        /// </summary>
        /// <param name="index">The zero-based index to insert at.</param>
        /// <param name="contour">The contour to insert.</param>
        public void Insert(int index, ContourGeometry contour) => m_Contours.Insert(index, contour);

        /// <summary>
        /// Remove the contour at the given index.
        /// </summary>
        /// <param name="index">The zero-based index of the contour to remove.</param>
        public void RemoveAt(int index) => m_Contours.RemoveAt(index);

        /// <summary>
        /// Remove every contour.
        /// </summary>
        public void Clear() => m_Contours.Clear();

        /// <summary>
        /// Transform every contour by a rigid transform, returning a NEW group.
        /// </summary>
        /// <param name="transform">The rigid transform to apply to every contour.</param>
        /// <returns>A new group holding the transformed contours.</returns>
        public ContourGroupGeometry Transform(PhysicsTransform transform)
        {
            var result = new ContourGroupGeometry();
            for (var i = 0; i < contourCount; i++)
                result.Add(m_Contours[i].Transform(transform));
            return result;
        }

        /// <summary>
        /// Inverse-transform every contour by a rigid transform, returning a NEW group.
        /// </summary>
        /// <param name="transform">The rigid transform to invert and apply to every contour.</param>
        /// <returns>A new group holding the inverse-transformed contours.</returns>
        public ContourGroupGeometry InverseTransform(PhysicsTransform transform)
        {
            var result = new ContourGroupGeometry();
            for (var i = 0; i < contourCount; i++)
                result.Add(m_Contours[i].InverseTransform(transform));
            return result;
        }

        /// <summary>
        /// Transform every contour by a matrix, returning a NEW group.
        /// </summary>
        /// <param name="transform">The matrix to apply to every contour.</param>
        /// <returns>A new group holding the transformed contours.</returns>
        public ContourGroupGeometry Transform(Matrix4x4 transform)
        {
            var result = new ContourGroupGeometry();
            for (var i = 0; i < contourCount; i++)
                result.Add(m_Contours[i].Transform(transform));
            return result;
        }

        /// <summary>
        /// Inverse-transform every contour by a matrix, returning a NEW group.
        /// </summary>
        /// <param name="transform">The matrix to invert and apply to every contour.</param>
        /// <returns>A new group holding the inverse-transformed contours.</returns>
        public ContourGroupGeometry InverseTransform(Matrix4x4 transform)
        {
            transform = transform.inverse;
            return Transform(transform);
        }

        /// <summary>
        /// Decompose the group into convex polygon pieces. A single contour uses the
        /// direct polygon decomposition; multiple contours use a composer so that
        /// opposite-wound contours cut holes (odd-winding). An empty array is returned when nothing valid
        /// is present.
        /// </summary>
        /// <remarks>
        /// See <see cref="PolygonGeometry"/> and <see cref="PhysicsComposer"/>.
        /// </remarks>
        /// <param name="transform">The transform positioning the generated geometry.</param>
        /// <param name="allocator">The allocator for the result, which the caller must dispose.</param>
        /// <returns>The convex polygons the group decomposes into, or an empty array when the group has no valid contour.</returns>
        public NativeArray<PolygonGeometry> CreatePolygons(PhysicsTransform transform, Allocator allocator = Allocator.Temp)
        {
            var count = contourCount;
            if (count == 0)
                return default;

            if (count == 1)
                return m_Contours[0].CreatePolygons(transform, allocator);

            using var composer = PhysicsComposer.Create();
            // Always use Delaunay tessellation (matches the single-contour path's default).
            composer.useDelaunay = true;
            foreach (var contour in m_Contours)
            {
                if (contour == null || contour.vertexCount < 3)
                    continue;

                // The contour's own winding decides solid vs hole under odd-winding; reverseWinding is left false.
                // A future per-contour override can flip it without mutating shared data.
                // Every layer unions (OR), so layer order is irrelevant and is left at its default.
                // The contour's own placement sits inside the supplied transform, matching what the single-contour path does.
                using var vertices = contour.CopyVertices(Allocator.Temp);
                composer.AddLayer(vertices.AsReadOnlySpan(), transform.MultiplyTransform(contour.transformation));
            }

            return composer.CreatePolygonGeometry(Vector2.one, allocator);
        }

        /// <summary>
        /// Decompose the group into convex polygon pieces with explicit composer
        /// settings, reporting how many pieces the composer rejected. Every contour is fed as a layer, so a
        /// single contour and a multi-contour group (opposite windings cut holes) both take the composer path.
        /// </summary>
        /// <remarks>
        /// See <see cref="PolygonGeometry"/>.
        /// </remarks>
        /// <param name="transform">The transform positioning the generated geometry.</param>
        /// <param name="maxPolygonVertices">The maximum vertices per convex piece, in [3, PhysicsConstants.MaxPolygonVertices].</param>
        /// <param name="useDelaunay">Whether Delaunay tessellation is used.</param>
        /// <param name="rejectedGeometryCount">The number of pieces the composer rejected (collinear, too close, and similar).</param>
        /// <param name="allocator">The allocator for the result, which the caller must dispose.</param>
        /// <returns>The convex polygons the group decomposes into, or an empty array when the group has no contour.</returns>
        public NativeArray<PolygonGeometry> CreatePolygons(PhysicsTransform transform, int maxPolygonVertices, bool useDelaunay, out int rejectedGeometryCount, Allocator allocator = Allocator.Temp)
        {
            rejectedGeometryCount = 0;

            if (contourCount == 0)
                return default;

            using var composer = PhysicsComposer.Create();
            composer.useDelaunay = useDelaunay;
            composer.maxPolygonVertices = maxPolygonVertices;

            foreach (var contour in m_Contours)
            {
                if (contour == null || contour.vertexCount < 3)
                    continue;

                // The contour's own winding decides solid vs hole under odd-winding; reverseWinding is left false.
                // The contour's own placement sits inside the supplied transform, matching what the single-contour path does.
                using var vertices = contour.CopyVertices(Allocator.Temp);
                composer.AddLayer(vertices.AsReadOnlySpan(), transform.MultiplyTransform(contour.transformation));
            }

            var polygons = composer.CreatePolygonGeometry(Vector2.one, allocator);

            rejectedGeometryCount = composer.rejectedGeometryCount;
            return polygons;
        }

        /// <summary>
        /// Expand the group into per-segment geometry, one chain per contour,
        /// concatenated. An empty array is returned when nothing valid is present.
        /// </summary>
        /// <remarks>
        /// Each contour merges vertices closer together than the minimum edge length before building, so one degenerate pair never costs the whole contour.
        /// See <see cref="ChainSegmentGeometry"/> and <see cref="ContourGeometry.CreateSegments"/>.
        /// </remarks>
        /// <param name="transform">The transform positioning the generated geometry.</param>
        /// <param name="isLoop">Whether each chain closes back on itself.</param>
        /// <param name="allocator">The allocator for the result, which the caller must dispose.</param>
        /// <returns>The concatenated chain segments for every contour, or an empty array when the group has no valid contour.</returns>
        public NativeArray<ChainSegmentGeometry> CreateSegments(PhysicsTransform transform, bool isLoop, Allocator allocator = Allocator.Temp)
        {
            var count = contourCount;
            if (count == 0)
                return default;

            if (count == 1)
                return m_Contours[0].CreateSegments(transform, isLoop, allocator);

            // Accumulate every contour's segments into one native list (no managed temp), then copy out.
            using var accumulated = new NativeList<ChainSegmentGeometry>(Allocator.Temp);
            for (var i = 0; i < count; i++)
            {
                var contour = m_Contours[i];
                if (contour == null || contour.vertexCount < 2)
                    continue;

                var segments = contour.CreateSegments(transform, isLoop);
                if (!segments.IsCreated)
                    continue;

                accumulated.AddRange(segments);
                segments.Dispose();
            }

            return accumulated.IsEmpty ? default : accumulated.ToArray(allocator);
        }

        /// <summary>
        /// Enumerate the contours without allocating (struct enumerator).
        /// </summary>
        /// <returns>An enumerator over the group's contours.</returns>
        public Enumerator GetEnumerator() => new(m_Contours);

        IEnumerator<ContourGeometry> IEnumerable<ContourGeometry>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>
        /// A zero-allocation enumerator over the group's contours.
        /// </summary>
        public struct Enumerator : IEnumerator<ContourGeometry>
        {
            private readonly List<ContourGeometry> m_List;
            private int m_Index;

            internal Enumerator(List<ContourGeometry> list)
            {
                m_List = list;
                m_Index = -1;
            }

            /// <summary>
            /// The contour at the current position.
            /// </summary>
            public ContourGeometry Current => m_List[m_Index];

            object IEnumerator.Current => Current;

            /// <summary>
            /// Advance to the next contour.
            /// </summary>
            /// <returns>Whether a next contour exists.</returns>
            public bool MoveNext() => m_List != null && ++m_Index < m_List.Count;

            /// <summary>
            /// Reset to before the first contour.
            /// </summary>
            public void Reset() => m_Index = -1;

            /// <summary>
            /// No-op; present to satisfy the disposable interface.
            /// </summary>
            /// <remarks>
            /// See <see cref="IDisposable"/>.
            /// </remarks>
            public void Dispose() { }
        }

        #region Internal

        // Single source of truth for the serialized field name; used by the editor to build property paths.
        internal const string ContoursFieldName = nameof(m_Contours);

        [SerializeField] private List<ContourGeometry> m_Contours;

        #endregion
    }
}
