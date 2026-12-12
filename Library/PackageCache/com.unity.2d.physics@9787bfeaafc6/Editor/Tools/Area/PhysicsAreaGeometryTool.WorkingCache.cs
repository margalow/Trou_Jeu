using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Working-copy caching: the body-local vertex lists the handles operate on, their windings, and their transformed outline points.
    // These are pure functions of the authored geometry, the placement matrix, and (for the outlines) the body pose, so they are computed
    // once per change instead of once per GUI event; an idle mouse move over unchanged geometry converts nothing and allocates nothing.
    // Invalidation rides the exact events that rebuild the proxies (commit, undo, asset swap, any published property change, plane change),
    // and a drag detaches the cached lists to become the held drag copy, so the cache never serves mutated data.
    internal sealed partial class PhysicsAreaGeometryTool
    {
        // One area's (or one composite layer's) cached working state.
        private sealed class AreaWorkingCache
        {
            public List<List<Vector2>> contours; // Body-local vertices per contour (a path is one contour).
            public List<Vector2> centroids; // Body-local centroid per contour, the center gizmo's pivot.
            public List<Vector3[]> outlines; // Scene-space outline points per contour (a closed contour repeats its first point at the end); null slots build lazily.
            public PhysicsTransform outlinePose; // The proxy-body pose the outline points were transformed at; a body move rebuilds them.
            public bool hasOutlinePose;
        }

        // Fill one cache's per-contour derived values (centroid, an empty outline slot) from its freshly built working copies.
        private static void FillDerivedValues(AreaWorkingCache cache)
        {
            cache.centroids = new List<Vector2>(cache.contours.Count);
            cache.outlines = new List<Vector3[]>(cache.contours.Count);

            foreach (var verts in cache.contours)
            {
                var centroid = Vector2.zero;
                foreach (var vertex in verts)
                    centroid += vertex;
                cache.centroids.Add(verts.Count > 0 ? centroid / verts.Count : Vector2.zero);

                cache.outlines.Add(null);
            }
        }

        // The cached body-local working copies for a contour outline, building them (and the windings) on the first idle event after a change.
        private List<List<Vector2>> GetContourWorking(PhysicsAreaContour outline, in PhysicsSceneHandleContext context)
        {
            var key = (area: (PhysicsArea)outline, layer: 0);
            if (m_WorkingCaches.TryGetValue(key, out var cache))
                return cache.contours;

            cache = new AreaWorkingCache
            {
                contours = BuildBodyLocalContours(outline.activeGeometry, context)
            };
            FillDerivedValues(cache);

            m_WorkingCaches[key] = cache;
            return cache.contours;
        }

        // The cached body-local working copy for a path.
        private List<Vector2> GetPathWorking(PhysicsAreaPath path, in PhysicsSceneHandleContext context)
        {
            var key = (area: (PhysicsArea)path, layer: 0);
            if (m_WorkingCaches.TryGetValue(key, out var cache))
                return cache.contours[0];

            cache = new AreaWorkingCache
            {
                contours = new List<List<Vector2>> { BuildBodyLocalPath(path.activeGeometry, context) }
            };
            FillDerivedValues(cache);

            m_WorkingCaches[key] = cache;
            return cache.contours[0];
        }

        // The cached centroid for one contour, or null when the cache is detached (a live drag), which makes the handle compute it itself.
        private Vector2? CachedCentroid(PhysicsArea area, int layer, int contourIndex)
        {
            if (!m_WorkingCaches.TryGetValue((area, layer), out var cache) || contourIndex >= cache.centroids.Count)
                return null;

            return cache.centroids[contourIndex];
        }

        // The cached scene-space outline points for one contour, transformed lazily and re-transformed only when the proxy body moved.
        // Returns null when the cache is detached (a live drag), which makes the handle transform the mutating working copy itself.
        private Vector3[] CachedOutlinePoints(PhysicsArea area, int layer, int contourIndex, in PhysicsSceneHandleContext context, bool closed)
        {
            if (!m_WorkingCaches.TryGetValue((area, layer), out var cache) || contourIndex >= cache.contours.Count)
                return null;

            // A body move keeps the body-local copies valid but shifts every scene-space point; drop the transformed points and re-transform lazily.
            var pose = context.body.transform;
            if (!cache.hasOutlinePose || pose.position != cache.outlinePose.position || pose.rotation.degrees != cache.outlinePose.rotation.degrees)
            {
                for (var i = 0; i < cache.outlines.Count; i++)
                    cache.outlines[i] = null;

                cache.outlinePose = pose;
                cache.hasOutlinePose = true;
            }

            var points = cache.outlines[contourIndex];
            if (points != null)
                return points;

            var verts = cache.contours[contourIndex];
            var count = verts.Count;
            points = new Vector3[closed ? count + 1 : count];

            for (var i = 0; i < count; i++)
                points[i] = context.ToScenePosition(verts[i]);
            if (closed && count > 0)
                points[count] = points[0];

            cache.outlines[contourIndex] = points;
            return points;
        }

        // Hand the cached lists over to a starting drag: the drag mutates them freely, and the next idle event rebuilds a fresh cache.
        private void DetachWorkingCache(PhysicsArea area, int layer) => m_WorkingCaches.Remove((area, layer));

        // Drop every cached copy for one area (all its layers), on any event that rebuilds its proxy shapes.
        private void InvalidateWorkingCaches(PhysicsArea area)
        {
            s_WorkingCacheKeys.Clear();

            foreach (var key in m_WorkingCaches.Keys)
                if (key.area == area)
                    s_WorkingCacheKeys.Add(key);

            foreach (var key in s_WorkingCacheKeys)
                m_WorkingCaches.Remove(key);
        }

        private void ClearWorkingCaches() => m_WorkingCaches.Clear();

        #region Internal

        // The cached working state per (area, composite layer); a non-composite area uses layer zero.
        private readonly Dictionary<(PhysicsArea area, int layer), AreaWorkingCache> m_WorkingCaches = new();

        // Scratch list for InvalidateWorkingCaches (a dictionary cannot be modified while its keys are enumerated).
        [AutoStaticsCleanup] private static readonly List<(PhysicsArea area, int layer)> s_WorkingCacheKeys = new();

        #endregion
    }
}
