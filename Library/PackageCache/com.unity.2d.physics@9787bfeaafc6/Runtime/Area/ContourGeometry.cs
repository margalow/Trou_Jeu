using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// A closed outline defined by an ordered list of vertices: each vertex joins the next with an edge and the last joins back to the first, so a contour has as many edges as it has vertices.
    /// It can be concave and hold any number of vertices, which no single physics shape can represent, so an area using one contour always ends up with several shapes: a set of convex polygons filling the enclosed region, or a run of one-sided chain segments tracing its edges.
    /// </summary>
    /// <remarks>
    /// Contours are gathered into a <see cref="ContourGroupGeometry"/>, which is what the contour-based areas read to create their shapes: <see cref="PhysicsAreaContour"/>, where you author the contours yourself, and <see cref="PhysicsAreaSprite"/>, which takes them from a sprite outline.
    /// The winding order decides what the outline means: wound anti-clockwise it encloses a solid region, and wound clockwise inside another contour it cuts a hole. For segments the winding instead selects which side of each edge makes contact. See <see cref="isClockwise"/> and <see cref="Reverse"/>.
    /// <see cref="CreatePolygons"/> and <see cref="CreateSegments"/> perform those conversions directly, for when you need the geometry outside a component. <see cref="CreatePolygons"/> needs three vertices, and <see cref="CreateSegments"/> needs three for a closed run or four for an open one, because an open run has no wrap-around edge to take its end tangents from.
    /// Vertices closer together than <see cref="PhysicsWorld.minEdgeLength"/> are merged before the segments are created, so a contour that drifted below it still converts, without those vertices.
    /// Each contour carries its own <see cref="transformation"/>, an offset and rotation applied to its vertices at conversion time, so you can move and turn one contour relative to its siblings without rewriting what you authored.
    /// A contour is a managed object with no fixed size, so treat it as setup data rather than per-frame data: <see cref="Transform(PhysicsTransform)"/> and its overloads each allocate a new contour, and <see cref="CreatePolygons"/> and <see cref="CreateSegments"/> return native arrays you must dispose after use.
    /// See also <see cref="defaultGeometry"/>, <see cref="isValid"/>, and <see cref="areEdgesValid"/>.
    /// </remarks>
    [Serializable]
    public sealed class ContourGeometry : IEnumerable<Vector2>
    {
        // Single source of truth for the serialized field names; used by the editor to build property paths.
        internal const string VerticesFieldName = nameof(m_Vertices);
        internal const string TransformationFieldName = nameof(m_Transformation);

        /// <summary>
        /// Create an empty contour.
        /// </summary>
        public ContourGeometry() => m_Vertices = new List<Vector2>();

        /// <summary>
        /// Create an empty contour with the given initial capacity.
        /// </summary>
        /// <param name="capacity">The number of vertices to reserve room for.</param>
        public ContourGeometry(int capacity) => m_Vertices = new List<Vector2>(capacity);

        /// <summary>
        /// Create a contour from a sequence of vertices.
        /// </summary>
        /// <param name="vertices">The vertices to copy into the contour, in order.</param>
        public ContourGeometry(IEnumerable<Vector2> vertices) => m_Vertices = new List<Vector2>(vertices);

        /// <summary>
        /// A default contour: a unit box with corners at (+/-0.5, +/-0.5), wound anti-clockwise (a solid region under the odd-winding polygon rule).
        /// Returns a NEW instance on every access.
        /// </summary>
        public static ContourGeometry defaultGeometry => new(new[] { new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f), new Vector2(0.5f, 0.5f), new Vector2(-0.5f, 0.5f) });

        /// <summary>
        /// The number of vertices in the contour.
        /// </summary>
        public int vertexCount => m_Vertices.Count;

        /// <summary>
        /// Where the contour sits within its group: an offset and a rotation applied to its vertices when shapes are built from it.
        /// </summary>
        /// <remarks>
        /// This is rigid and carries no scale of its own: a whole group is scaled by the area's own transformation and by the GameObject Transform.
        /// The authored vertices are left alone, so this moves and turns one contour relative to its siblings without rewriting what was authored.
        /// Contour data written before this existed reads back as an unusable rotation, which resets to the identity placement on the first access.
        /// See <see cref="PhysicsTransform"/>, <see cref="CreatePolygons"/>, and <see cref="CreateSegments"/>.
        /// </remarks>
        public PhysicsTransform transformation
        {
            get
            {
                if (IsNeverAuthored(m_Transformation))
                    m_Transformation = PhysicsTransform.identity;

                return m_Transformation;
            }

            set => m_Transformation = value;
        }

        /// <summary>
        /// Get or set the vertex at the given index.
        /// </summary>
        /// <param name="index">The zero-based vertex index.</param>
        public Vector2 this[int index]
        {
            get => m_Vertices[index];
            set => m_Vertices[index] = value;
        }

        /// <summary>
        /// Whether the contour holds enough vertices to be usable.
        /// </summary>
        /// <remarks>
        /// Three is the fewest any consumer can use, so this reports false below that.
        /// It is a necessary rather than a sufficient test: an open run of chain segments needs a fourth vertex to supply its end tangents, which <see cref="CreateSegments"/> checks, since only the caller knows whether the run closes.
        /// </remarks>
        public bool isValid => m_Vertices.Count >= 3;

        /// <summary>
        /// Whether every edge of the closed contour is long enough to build from.
        /// </summary>
        /// <remarks>
        /// This is separate from <see cref="isValid"/>, which only counts the vertices: a contour can hold plenty of vertices and still have a pair too close together to form an edge.
        /// A contour with fewer than two vertices has no edge at all, so it reports false rather than passing a check it never took part in.
        /// The threshold is the stricter of the engine's two, so a contour passing this also survives the looser welding a polygon build applies.
        /// A failing contour still builds: <see cref="CreateSegments"/> merges the too-close vertices, so this reports on the authored data, not whether a build succeeds.
        /// See <see cref="PhysicsWorld.minEdgeLength"/>.
        /// </remarks>
        public bool areEdgesValid
        {
            get
            {
                var count = m_Vertices.Count;
                if (count < 2)
                    return false;

                var minSqr = PhysicsWorld.minEdgeLength * PhysicsWorld.minEdgeLength;
                for (var i = 0; i < count; i++)
                {
                    var next = i + 1 == count ? 0 : i + 1;
                    if ((m_Vertices[next] - m_Vertices[i]).sqrMagnitude <= minSqr)
                        return false;
                }

                return true;
            }
        }

        /// <summary>
        /// Whether the vertices run clockwise around the outline.
        /// The direction decides what the contour means: wound anti-clockwise it encloses solid space, and wound clockwise it cuts a hole out of any solid contour it overlaps.
        /// When the contour becomes chain segments instead, the direction selects which side of each edge makes contact, because a chain segment only makes contact on one side.
        /// Returns false for a contour with fewer than three vertices, which encloses nothing.
        /// </summary>
        /// <remarks>
        /// Use <see cref="Reverse"/> to flip the direction, which swaps solid for hole, or swaps the contact side for segments.
        /// </remarks>
        public bool isClockwise
        {
            get
            {
                var count = m_Vertices.Count;
                if (count < 3)
                    return false;

                // Sum of (x2 - x1)(y2 + y1) over the edges: positive indicates clockwise in a Y-up system.
                double sum = 0.0;
                var previous = m_Vertices[count - 1];
                for (var i = 0; i < count; i++)
                {
                    var current = m_Vertices[i];
                    sum += (double)(current.x - previous.x) * (current.y + previous.y);
                    previous = current;
                }

                return sum > 0.0;
            }
        }

        /// <summary>
        /// Append a vertex to the end of the contour.
        /// </summary>
        /// <param name="vertex">The vertex to append.</param>
        public void Add(Vector2 vertex) => m_Vertices.Add(vertex);

        /// <summary>
        /// Insert a vertex at the given index.
        /// </summary>
        /// <param name="index">The zero-based index to insert at.</param>
        /// <param name="vertex">The vertex to insert.</param>
        public void Insert(int index, Vector2 vertex) => m_Vertices.Insert(index, vertex);

        /// <summary>
        /// Remove the vertex at the given index.
        /// </summary>
        /// <param name="index">The zero-based index of the vertex to remove.</param>
        public void RemoveAt(int index) => m_Vertices.RemoveAt(index);

        /// <summary>
        /// Remove every vertex.
        /// </summary>
        public void Clear() => m_Vertices.Clear();

        /// <summary>
        /// Reverse the vertex order in place (no allocation).
        /// This flips solid &lt;-&gt; hole for polygon output and the one-way side for chain-segment output.
        /// </summary>
        /// <remarks>
        /// See <see cref="isClockwise"/>.
        /// </remarks>
        public void Reverse() => m_Vertices.Reverse();

        /// <summary>
        /// Transform the contour's vertices by a rigid transform, returning a NEW contour.
        /// </summary>
        /// <remarks>
        /// Only the vertices move; the returned contour keeps this one's <see cref="transformation"/> unchanged.
        /// </remarks>
        /// <param name="transform">The rigid transform to apply to every vertex.</param>
        /// <returns>A new contour holding the transformed vertices.</returns>
        public ContourGeometry Transform(PhysicsTransform transform)
        {
            var result = new ContourGeometry(vertexCount) { transformation = transformation };
            for (var i = 0; i < vertexCount; i++)
                result.Add(transform.TransformPoint(m_Vertices[i]));
            return result;
        }

        /// <summary>
        /// Inverse-transform the contour's vertices by a rigid transform, returning a NEW contour.
        /// </summary>
        /// <remarks>
        /// Only the vertices move; the returned contour keeps this one's <see cref="transformation"/> unchanged.
        /// </remarks>
        /// <param name="transform">The rigid transform to invert and apply to every vertex.</param>
        /// <returns>A new contour holding the inverse-transformed vertices.</returns>
        public ContourGeometry InverseTransform(PhysicsTransform transform)
        {
            var result = new ContourGeometry(vertexCount) { transformation = transformation };
            for (var i = 0; i < vertexCount; i++)
                result.Add(transform.InverseTransformPoint(m_Vertices[i]));
            return result;
        }

        /// <summary>
        /// Transform the contour's vertices by a matrix, returning a NEW contour.
        /// </summary>
        /// <remarks>
        /// Only the vertices move; the returned contour keeps this one's <see cref="transformation"/> unchanged.
        /// </remarks>
        /// <param name="transform">The matrix to apply to every vertex.</param>
        /// <returns>A new contour holding the transformed vertices.</returns>
        public ContourGeometry Transform(Matrix4x4 transform)
        {
            var result = new ContourGeometry(vertexCount) { transformation = transformation };
            for (var i = 0; i < vertexCount; i++)
                result.Add(transform.MultiplyPoint3x4(m_Vertices[i]));
            return result;
        }

        /// <summary>
        /// Inverse-transform the contour by a matrix, returning a NEW contour.
        /// </summary>
        /// <param name="transform">The matrix to invert and apply to every vertex.</param>
        /// <returns>A new contour holding the inverse-transformed vertices.</returns>
        public ContourGeometry InverseTransform(Matrix4x4 transform)
        {
            transform = transform.inverse;
            return Transform(transform);
        }

        /// <summary>
        /// Decompose the contour into convex polygon pieces. Needs three or more
        /// vertices; an empty array is returned otherwise.
        /// </summary>
        /// <remarks>
        /// The contour's own <see cref="transformation"/> is applied first, inside the supplied transform.
        /// See <see cref="PolygonGeometry"/>.
        /// </remarks>
        /// <param name="transform">The transform positioning the generated geometry.</param>
        /// <param name="allocator">The allocator for the result, which the caller must dispose.</param>
        /// <returns>The convex polygons the contour decomposes into, or an empty array when the contour has fewer than three vertices.</returns>
        public NativeArray<PolygonGeometry> CreatePolygons(PhysicsTransform transform, Allocator allocator = Allocator.Temp)
        {
            if (vertexCount < 3)
                return default;

            using var vertices = CopyVertices(Allocator.Temp);
            return PolygonGeometry.CreatePolygons(vertices.AsReadOnlySpan(), transform.MultiplyTransform(transformation), allocator);
        }

        /// <summary>
        /// Expand the contour into per-segment geometry, computing the ghost vertices.
        /// Vertices closer together than the minimum edge length are merged first, so a contour that drifted below it still builds, minus the offending vertices.
        /// </summary>
        /// <remarks>
        /// A closed run needs three or more vertices after merging; an open one needs four, since it has no wrap edge to borrow its end tangents from.
        /// An empty array is returned when there are too few.
        /// For a closed run, trailing vertices too close to the first are merged too, so the closing edge is also long enough.
        /// The contour's own <see cref="transformation"/> is applied first, inside the supplied transform.
        /// See <see cref="ChainSegmentGeometry"/>, <see cref="areEdgesValid"/>, and <see cref="PhysicsWorld.minEdgeLength"/>.
        /// </remarks>
        /// <param name="transform">The transform positioning the generated geometry.</param>
        /// <param name="isLoop">Whether the run of chain segments closes back on itself.</param>
        /// <param name="allocator">The allocator for the result, which the caller must dispose.</param>
        /// <returns>The chain segments tracing the contour's edges, or an empty array when the contour has too few vertices after welding.</returns>
        public NativeArray<ChainSegmentGeometry> CreateSegments(PhysicsTransform transform, bool isLoop, Allocator allocator = Allocator.Temp)
        {
            // Match the engine's own minimums, so a too-small contour returns empty here rather than reaching it and logging a warning.
            var minimumVertexCount = isLoop ? 3 : 4;
            if (vertexCount < minimumVertexCount)
                return default;

            using var vertices = CopyVertices(Allocator.Temp);
            var span = vertices.AsSpan();

            var keptCount = WeldVertices(span, isLoop);
            if (keptCount < minimumVertexCount)
                return default;

            return ChainSegmentGeometry.CreateSegments(span.Slice(0, keptCount), transform.MultiplyTransform(transformation), isLoop, allocator);
        }

        // Whether a placement is the all-zero value left by deserializing contour data written before the placement field existed.
        // A rotation direction is a unit vector, so a real one always has a length of one; nothing authored can produce a zero-length direction.
        // The test is deliberately narrower than PhysicsTransform.isValid: a rotation that drifted a fraction off unit length is still an authored placement and must not be reset.
        private static bool IsNeverAuthored(PhysicsTransform placement) => IsNeverAuthored(placement.rotation.direction);

        // The direction-only form, for the inspector: it reads the stored direction through its own SerializedProperty rather than rebuilding the whole struct.
        internal static bool IsNeverAuthored(Vector2 rotationDirection) => rotationDirection.sqrMagnitude < NeverAuthoredDirectionLengthSqr;

        // Compact the vertices in place, dropping any vertex closer than the minimum edge length to the previously kept one, and return the kept count.
        // For a closed run, trailing vertices too close to the first are dropped too, so the closing (wrap) edge is also long enough.
        // This is the same welding the engine's composer applies to its chain output, so authored contours get the same tolerance instead of an engine warning and no shapes.
        internal static int WeldVertices(Span<Vector2> vertices, bool isLoop)
        {
            var keptCount = 0;

            for (var i = 0; i < vertices.Length; i++)
            {
                if (keptCount > 0 && PathGeometry.AreTooClose(vertices[keptCount - 1], vertices[i]))
                    continue;

                vertices[keptCount++] = vertices[i];
            }

            if (isLoop)
            {
                while (keptCount >= 3 && PathGeometry.AreTooClose(vertices[keptCount - 1], vertices[0]))
                    --keptCount;
            }

            return keptCount;
        }

        /// <summary>
        /// Copy the vertices into a native array the caller must dispose.
        /// Used to call the engine factory methods (which take a span) without churning the managed heap.
        /// The alternative, CollectionsMarshal.AsSpan, is not in Unity's scripting API surface.
        /// </summary>
        internal NativeArray<Vector2> CopyVertices(Allocator allocator)
        {
            var count = vertexCount;
            var array = new NativeArray<Vector2>(count, allocator, NativeArrayOptions.UninitializedMemory);
            for (var i = 0; i < count; i++)
                array[i] = m_Vertices[i];

            return array;
        }

        /// <summary>
        /// Enumerate the vertices without allocating (struct enumerator).
        /// </summary>
        /// <returns>An enumerator over the contour's vertices.</returns>
        public Enumerator GetEnumerator() => new(m_Vertices);

        IEnumerator<Vector2> IEnumerable<Vector2>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>
        /// A zero-allocation enumerator over the contour vertices.
        /// </summary>
        public struct Enumerator : IEnumerator<Vector2>
        {
            private readonly List<Vector2> m_List;
            private int m_Index;

            internal Enumerator(List<Vector2> list)
            {
                m_List = list;
                m_Index = -1;
            }

            /// <summary>
            /// The vertex at the current position.
            /// </summary>
            public Vector2 Current => m_List[m_Index];

            object IEnumerator.Current => Current;

            /// <summary>
            /// Advance to the next vertex.
            /// </summary>
            /// <returns>Whether a next vertex exists.</returns>
            public bool MoveNext() => m_List != null && ++m_Index < m_List.Count;

            /// <summary>
            /// Reset to before the first vertex.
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

        // The squared direction length below which a placement is treated as never authored (see IsNeverAuthored).
        // Orders of magnitude below one, so only an exactly (or near-exactly) zero direction qualifies.
        private const float NeverAuthoredDirectionLengthSqr = 1e-8f;

        [SerializeField] private List<Vector2> m_Vertices;

        // Identity by construction, so a contour built in script needs no repair; only data written before this field existed reads back as a zero direction (see transformation).
        [SerializeField] private PhysicsTransform m_Transformation = PhysicsTransform.identity;

        #endregion
    }
}
