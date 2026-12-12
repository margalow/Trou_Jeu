using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Reads sprites' physics outlines and keeps the results, so many objects using the same sprite work it out once between them.
    /// Use this when you are building shapes from a lot of sprites yourself and want to avoid the cost and the allocations, for instance a tilemap where hundreds of cells share a handful of sprites. For one sprite at a time, the extension methods on <see cref="PhysicsSpriteExtensions"/> are simpler and hand you your own copy.
    /// </summary>
    /// <remarks>
    /// Everything here hands back the cache's own data rather than a copy, which is what makes it free, and what you have to be careful about:
    /// treat what you get as read-only, because changing it changes what every other user of that sprite sees, and use it straight away, because it stops being valid once that sprite is invalidated, the play state changes, or scripts are reloaded. Copy anything you need to keep or to transform.
    /// The outlines are read in the sprite's own space with no transform applied, which is why one result serves every object using the sprite. Apply your own transform to your copy.
    /// A sprite with no physics outline gives you an empty result rather than an error.
    /// </remarks>
    public static partial class PhysicsSpriteCache
    {
        // Level 1: the sprite's physics outlines, read once into a managed contour group.
        [NoAutoStaticsCleanup] private static readonly Dictionary<Sprite, ContourGroupGeometry> s_Contours = new();

        // Level 2: the identity-space decomposition, one native array per key.
        // Segments depend only on the sprite; polygons also depend on the decomposition settings, so they carry a settings-aware key.
        [NoAutoStaticsCleanup] private static readonly Dictionary<PolygonKey, PolygonEntry> s_Polygons = new();
        [NoAutoStaticsCleanup] private static readonly Dictionary<Sprite, NativeArray<ChainSegmentGeometry>> s_Segments = new();

        // Reused scratch of the polygon keys to drop for one sprite, so invalidation makes no per-call allocation.
        [NoAutoStaticsCleanup] private static readonly List<PolygonKey> s_PolygonRemovalScratch = new();

        /// <summary>
        /// Get a sprite's physics outlines, reading them on the first call and reusing them afterwards.
        /// </summary>
        /// <remarks>
        /// This is the cache's own object, not a copy: do not add to it, remove from it, or move its vertices, because every other user of that sprite sees the same one. Build your own <see cref="ContourGroupGeometry"/> from it if you need to change anything.
        /// Returns null for a null sprite, and an empty group for a sprite with no physics outline.
        /// </remarks>
        /// <param name="sprite">The sprite whose outlines you want.</param>
        /// <returns>The cached outlines, or null when the sprite is null.</returns>
        public static ContourGroupGeometry GetContourGroup(Sprite sprite)
        {
            if (sprite == null)
                return null;

            if (s_Contours.TryGetValue(sprite, out var group))
                return group;

            group = BuildContourGroup(sprite);
            s_Contours.Add(sprite, group);
            return group;
        }

        /// <summary>
        /// Get a sprite's outlines split into convex polygons, using the decomposition settings you pass, and find out how many pieces were dropped for being too small or too thin.
        /// </summary>
        /// <remarks>
        /// The result is the cache's own storage, so treat it as read-only and use it before anything invalidates that sprite. Copy it if you need to keep it or transform it.
        /// Results are kept per settings combination, so asking for the same sprite with different settings builds and keeps both.
        /// A rejected count above zero explains a shape that came out with gaps in it or missing pieces.
        /// </remarks>
        /// <param name="sprite">The sprite whose outlines you want.</param>
        /// <param name="maxPolygonVertices">The most vertices any one polygon may have, from three to <see cref="PhysicsConstants.MaxPolygonVertices"/>.</param>
        /// <param name="useDelaunay">Whether to use Delaunay tessellation, which tends to give more evenly shaped polygons.</param>
        /// <param name="rejectedGeometryCount">How many pieces were dropped rather than turned into polygons.</param>
        /// <returns>The polygons, or an empty span when the sprite is null or has no physics outline.</returns>
        public static ReadOnlySpan<PolygonGeometry> GetPolygons(Sprite sprite, int maxPolygonVertices, bool useDelaunay, out int rejectedGeometryCount)
        {
            rejectedGeometryCount = 0;
            if (sprite == null)
                return ReadOnlySpan<PolygonGeometry>.Empty;

            var key = new PolygonKey(sprite, maxPolygonVertices, useDelaunay);
            if (!s_Polygons.TryGetValue(key, out var entry))
            {
                var group = GetContourGroup(sprite);

                var polygons = default(NativeArray<PolygonGeometry>);
                var rejected = 0;
                if (group is { isValid: true })
                    polygons = group.CreatePolygons(PhysicsTransform.identity, maxPolygonVertices, useDelaunay, out rejected, Allocator.Persistent);

                entry = new PolygonEntry(polygons, rejected);
                s_Polygons.Add(key, entry);
            }

            rejectedGeometryCount = entry.rejectedGeometryCount;
            return entry.polygons.IsCreated ? entry.polygons.AsReadOnlySpan() : ReadOnlySpan<PolygonGeometry>.Empty;
        }

        /// <summary>
        /// Get a sprite's outlines as closed runs of one-sided chain segments, for a hollow shape rather than a filled one.
        /// </summary>
        /// <remarks>
        /// The result is the cache's own storage, so treat it as read-only and use it before anything invalidates that sprite. Copy it if you need to keep it or transform it.
        /// Each outline becomes its own closed run, and the segments make contact on one side only, following the direction the outline is wound in.
        /// </remarks>
        /// <param name="sprite">The sprite whose outlines you want.</param>
        /// <returns>The chain segments, or an empty span when the sprite is null or has no physics outline.</returns>
        public static ReadOnlySpan<ChainSegmentGeometry> GetSegments(Sprite sprite)
        {
            if (sprite == null)
                return ReadOnlySpan<ChainSegmentGeometry>.Empty;

            if (!s_Segments.TryGetValue(sprite, out var segments))
            {
                var group = GetContourGroup(sprite);
                segments = group is { isValid: true }
                    ? group.CreateSegments(PhysicsTransform.identity, isLoop: true, Allocator.Persistent)
                    : default;
                s_Segments.Add(sprite, segments);
            }

            return segments.IsCreated ? segments.AsReadOnlySpan() : ReadOnlySpan<ChainSegmentGeometry>.Empty;
        }

        /// <summary>
        /// Forget everything cached for a sprite, so the next call reads its outlines again.
        /// </summary>
        /// <remarks>
        /// Call this after changing a sprite's physics outline yourself. The Editor does it for you when a sprite asset is reimported.
        /// This frees the storage that earlier calls handed out, so any span you are still holding for this sprite stops being valid here.
        /// Components using the sprite are told about the change, through <see cref="PhysicsSpriteExtensions.physicsGeometryChanged"/>, and rebuild their shapes.
        /// </remarks>
        /// <param name="sprite">The sprite to forget; a null sprite is ignored.</param>
        public static void Invalidate(Sprite sprite)
        {
            if (sprite == null)
                return;

            RemoveSpritePolygons(sprite);

            if (s_Segments.TryGetValue(sprite, out var segments))
            {
                if (segments.IsCreated)
                    segments.Dispose();
                s_Segments.Remove(sprite);
            }

            s_Contours.Remove(sprite);

            // Notify consumers so any component built from this sprite rebuilds from the fresh outline.
            // Raised even when nothing was cached, so a consumer whose sprite just gained an outline still rebuilds; subscribers keep only the events for their own sprite.
            PhysicsSpriteExtensions.RaiseGeometryChanged(sprite);
        }

        // Dispose and drop every settings variant of a sprite's cached polygon decomposition.
        private static void RemoveSpritePolygons(Sprite sprite)
        {
            s_PolygonRemovalScratch.Clear();
            foreach (var pair in s_Polygons)
            {
                if (!ReferenceEquals(pair.Key.sprite, sprite))
                    continue;

                if (pair.Value.polygons.IsCreated)
                    pair.Value.polygons.Dispose();
                s_PolygonRemovalScratch.Add(pair.Key);
            }

            for (var i = 0; i < s_PolygonRemovalScratch.Count; i++)
                s_Polygons.Remove(s_PolygonRemovalScratch[i]);

            s_PolygonRemovalScratch.Clear();
        }

        // Read the sprite's physics OUTLINE data (GetPhysicsOutline*, not the deprecated GetPhysicsShape*).
        // Outlines with fewer than three points are skipped so one bad outline cannot suppress the rest.
        private static ContourGroupGeometry BuildContourGroup(Sprite sprite)
        {
            var group = new ContourGroupGeometry();
            var outlineCount = sprite.GetPhysicsOutlineCount();
            for (var i = 0; i < outlineCount; i++)
            {
                var outline = sprite.GetPhysicsOutline(i);
                if (outline.Length < 3)
                    continue;

                var contour = new ContourGeometry(outline.Length);
                for (var v = 0; v < outline.Length; v++)
                    contour.Add(outline[v]);
                group.Add(contour);
            }

            return group;
        }

        // Dispose every native array and drop all entries.
        // Backs both the play-mode and code-unload hooks, which own resetting this cache.
        // The statics carry NoAutoStaticsCleanup because auto-cleanup would clear the native-array dictionaries without disposing them, leaking the Persistent memory.
        private static void ClearAll()
        {
            foreach (var entry in s_Polygons.Values)
            {
                if (entry.polygons.IsCreated)
                    entry.polygons.Dispose();
            }

            s_Polygons.Clear();

            foreach (var segments in s_Segments.Values)
            {
                if (segments.IsCreated)
                    segments.Dispose();
            }

            s_Segments.Clear();

            s_Contours.Clear();
        }

        // Clear the play-built decomposition on both play-mode transitions (entry and exit are both required).
        [OnEnteringPlayMode, OnExitingPlayMode]
        private static void OnPlayModeChanged() => ClearAll();

        // Free the Persistent native memory before assemblies unload; the no-leak hook.
        [OnCodeUnloading]
        private static void OnCodeUnloading() => ClearAll();

        // Cache key for a polygon decomposition: the sprite plus the settings that produced it.
        // Instances that share a sprite AND settings reuse one decomposition; differing settings get their own entry.
        private readonly struct PolygonKey : IEquatable<PolygonKey>
        {
            public readonly Sprite sprite;
            public readonly int maxPolygonVertices;
            public readonly bool useDelaunay;

            public PolygonKey(Sprite sprite, int maxPolygonVertices, bool useDelaunay)
            {
                this.sprite = sprite;
                this.maxPolygonVertices = maxPolygonVertices;
                this.useDelaunay = useDelaunay;
            }

            public bool Equals(PolygonKey other) => ReferenceEquals(sprite, other.sprite) && maxPolygonVertices == other.maxPolygonVertices && useDelaunay == other.useDelaunay;

            public override bool Equals(object obj) => obj is PolygonKey other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(sprite, maxPolygonVertices, useDelaunay);
        }

        // A cached decomposition together with the composer's rejected-geometry count from building it.
        private readonly struct PolygonEntry
        {
            public readonly NativeArray<PolygonGeometry> polygons;
            public readonly int rejectedGeometryCount;

            public PolygonEntry(NativeArray<PolygonGeometry> polygons, int rejectedGeometryCount)
            {
                this.polygons = polygons;
                this.rejectedGeometryCount = rejectedGeometryCount;
            }
        }
    }
}
