using System;
using Unity.Collections;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// An open path defined by an ordered list of vertices, which a <see cref="PhysicsAreaPath"/> turns into a run of connected one-sided chain segments, one per pair of neighbouring vertices.
    /// A path needs at least two vertices, and produces one segment fewer than the vertex count.
    /// </summary>
    /// <remarks>
    /// Each segment carries ghost vertices naming its neighbours, which is what the solver reads to decide how something colliding with the path behaves as it crosses from one segment to the next, instead of catching on the join.
    /// The path has no neighbour beyond its two ends, so an extra vertex is created at each end by extending the first and last edges outward. That gives the solver something to read at the start and end vertices, so every authored vertex sits on a segment that can make contact.
    /// </remarks>
    [Serializable]
    public struct PathGeometry
    {
        /// <summary>
        /// The ordered path vertices in local space.
        /// At least two vertices are required to produce a segment.
        /// </summary>
        public Vector2[] vertices
        {
            readonly get => m_Vertices;
            set => m_Vertices = value;
        }

        /// <summary>
        /// The number of authored vertices.
        /// </summary>
        public readonly int vertexCount => m_Vertices?.Length ?? 0;

        /// <summary>
        /// The number of chain-segment shapes the authored vertices imply, which is the vertex count minus one (zero when there are fewer than two vertices).
        /// </summary>
        /// <remarks>
        /// The built count can be lower: vertices closer together than the minimum edge length merge when the segments are built.
        /// See <see cref="CreateSegments"/>.
        /// </remarks>
        public readonly int segmentCount => vertexCount < 2 ? 0 : vertexCount - 1;

        /// <summary>
        /// Whether the vertices form a valid open path.
        /// The path needs at least two vertices, and every consecutive pair must be far enough apart to make a non-degenerate segment.
        /// </summary>
        /// <remarks>
        /// Building is more forgiving: too-close vertices are merged rather than failing, so an invalid path still produces segments as long as two vertices survive the merge.
        /// See <see cref="CreateSegments"/>.
        /// </remarks>
        public readonly bool isValid => AreVerticesValid(m_Vertices);

        /// <summary>
        /// Whether every consecutive pair of vertices is far enough apart to form a valid edge.
        /// </summary>
        /// <remarks>
        /// A path with fewer than two vertices has no edge at all, so it reports false rather than passing a check it never took part in.
        /// See <see cref="PhysicsWorld.minEdgeLength"/>.
        /// </remarks>
        public readonly bool areEdgesValid
        {
            get
            {
                if (m_Vertices == null || m_Vertices.Length < 2)
                    return false;

                for (var i = 1; i < m_Vertices.Length; i++)
                {
                    if (AreTooClose(m_Vertices[i - 1], m_Vertices[i]))
                        return false;
                }

                return true;
            }
        }

        /// <summary>
        /// Test whether a set of vertices forms a valid open path.
        /// The minimum spacing matches the engine's segment-length rule, so vertices that pass this never trip the "too close" warning when the segments are built.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsWorld.linearSlop"/>.
        /// </remarks>
        /// <param name="vertices">The vertices to test.</param>
        /// <returns>True when there are at least two vertices and no consecutive pair is closer than the minimum segment length.</returns>
        public static bool AreVerticesValid(Vector2[] vertices)
        {
            if (vertices == null || vertices.Length < 2)
                return false;

            for (var i = 1; i < vertices.Length; i++)
            {
                if (AreTooClose(vertices[i - 1], vertices[i]))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Test whether two consecutive vertices are closer than the minimum segment length.
        /// The threshold is the engine's own minimum edge length, the same rule the segment builder uses, so the editor and the runtime agree on what is too close.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsWorld.minEdgeLength"/>.
        /// </remarks>
        /// <param name="a">The first vertex.</param>
        /// <param name="b">The second vertex.</param>
        /// <returns>True when the pair is too close to form a valid segment.</returns>
        public static bool AreTooClose(Vector2 a, Vector2 b)
        {
            var minSqr = PhysicsWorld.minEdgeLength * PhysicsWorld.minEdgeLength;
            return (b - a).sqrMagnitude <= minSqr;
        }

        /// <summary>
        /// A default two-vertex horizontal path, producing a single segment.
        /// </summary>
        public static PathGeometry defaultGeometry => new() { vertices = new[] { new Vector2(-0.5f, 0f), new Vector2(0.5f, 0f) } };

        /// <summary>
        /// Build the chain-segment shapes for this path, allocating a new batch.
        /// Vertices closer together than the minimum edge length are merged first, so a path that drifted below it still builds, minus the offending vertices.
        /// The extra vertex at each end is created for you, and the winding selects which side makes contact (see <paramref name="clockwise"/>).
        /// The returned array must be disposed after use unless it is empty.
        /// </summary>
        /// <remarks>
        /// See <see cref="areEdgesValid"/> and <see cref="PhysicsWorld.minEdgeLength"/>.
        /// </remarks>
        /// <param name="clockwise">Whether the segments are built clockwise, placing the contact surface on the right of the authored vertex order (a path authored left to right makes contact from below).
        /// When false (anti-clockwise) the surface is on the left, so the same path makes contact from above.</param>
        /// <param name="allocator">The allocator to use for the returned batch.</param>
        /// <returns>The chain-segment batch, or a default (uncreated) array when fewer than two vertices remain after merging.</returns>
        public readonly NativeArray<ChainSegmentGeometry> CreateSegments(bool clockwise, Allocator allocator)
        {
            var padded = BuildPaddedVertices(clockwise, Allocator.Temp);
            if (!padded.IsCreated)
                return default;

            var segments = ChainSegmentGeometry.CreateSegments(padded.AsReadOnlySpan(), PhysicsTransform.identity, isLoop: false, allocator);
            padded.Dispose();

            return segments;
        }

        /// <summary>
        /// Rewrite an existing chain-segment batch for this path in place, without allocating.
        /// The span length must equal the number of segments the path currently builds, which is the segment count when no vertices merge.
        /// Nothing is written when the lengths mismatch or fewer than two vertices remain after merging.
        /// </summary>
        /// <remarks>
        /// See <see cref="segmentCount"/> and <see cref="CreateSegments"/>.
        /// </remarks>
        /// <param name="segments">The batch to rewrite in place.</param>
        /// <param name="clockwise">Whether the segments are built clockwise, placing the contact surface on the right of the authored vertex order.
        /// When false (anti-clockwise) the surface is on the left.</param>
        public readonly void UpdateSegments(Span<ChainSegmentGeometry> segments, bool clockwise)
        {
            var padded = BuildPaddedVertices(clockwise, Allocator.Temp);
            if (!padded.IsCreated)
                return;

            // The padded run is the merged vertices plus the two ghosts, so it builds exactly its length minus three segments; a mismatched span cannot be rewritten in place.
            if (segments.Length != padded.Length - 3)
            {
                padded.Dispose();
                return;
            }

            ChainSegmentGeometry.UpdateSegments(segments, padded.AsReadOnlySpan(), PhysicsTransform.identity, isLoop: false);
            padded.Dispose();
        }

        // Build the padded vertex list the open chain-segment builder expects: the merged vertices bracketed by two synthesized ghost vertices.
        // Vertices closer together than the minimum edge length are merged first, so the built run never contains a degenerate segment.
        // Each ghost extends the terminal edge outward (twice the end vertex minus its neighbor) so the end segments keep a smooth tangent and every kept vertex is collidable.
        // The engine's collision surface faces the right of the segment direction, so anti-clockwise copies the vertices in reverse to face the surface left of the authored order.
        // Returns a default (uncreated) array when fewer than two vertices remain after merging.
        private readonly NativeArray<Vector2> BuildPaddedVertices(bool clockwise, Allocator allocator)
        {
            var count = vertexCount;
            if (count < 2)
                return default;

            var merged = new NativeArray<Vector2>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (var i = 0; i < count; ++i)
                merged[i] = m_Vertices[i];

            var keptCount = ContourGeometry.WeldVertices(merged.AsSpan(), isLoop: false);
            if (keptCount < 2)
            {
                merged.Dispose();
                return default;
            }

            var padded = new NativeArray<Vector2>(keptCount + 2, allocator, NativeArrayOptions.UninitializedMemory);

            for (var i = 0; i < keptCount; ++i)
                padded[i + 1] = merged[clockwise ? i : keptCount - 1 - i];
            merged.Dispose();

            padded[0] = 2f * padded[1] - padded[2];
            padded[keptCount + 1] = 2f * padded[keptCount] - padded[keptCount - 1];

            return padded;
        }

        #region Internal

        internal const string VerticesFieldName = nameof(m_Vertices); // The serialized field name of the vertices, used by the editor drawer to look up the array by name.
        [SerializeField] private Vector2[] m_Vertices;

        #endregion
    }
}
