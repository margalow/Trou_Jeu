using System.Collections.Generic;

using Unity.Collections;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Query proxies: invisible per-vertex circles and per-edge segments in the edit world, so a single broadphase overlap at the cursor
    // answers "which vertices and edges are near" without any per-vertex scan on the main thread.
    // Only areas with windowed vertex handles carry them: contour groups and paths.
    // The shapes are body-local on the area's pooled proxy body, so an object move is one body pose copy and they ride along untouched.
    // They rebuild with the pick shapes (commit, undo, asset swap), and identity rides in each shape's owner user data.
    internal sealed partial class PhysicsAreaGeometryTool
    {
        // Rebuild an area's vertex shapes onto its proxy body, one zero-radius circle per authored vertex.
        // The placement chains mirror the handle working copies exactly, so a query hit's vertex index addresses the same vertex the handles edit.
        private static void BuildVertexShapes(PhysicsArea area, PhysicsBody proxyBody, NativeList<PhysicsShape> vertexShapes)
        {
            DestroyProxyShapes(vertexShapes);

            switch (area)
            {
                case PhysicsAreaContour outline:
                    BuildContourQueryShapes(outline, proxyBody, vertexShapes, edges: false);
                    break;

                case PhysicsAreaPath path:
                    BuildPathQueryShapes(path, proxyBody, vertexShapes, edges: false);
                    break;
            }
        }

        // Rebuild an area's edge shapes onto its proxy body, one segment per authored edge (including a contour's wrap-around edge).
        // The edge grip and the add-vertex previews resolve their nearest edge through these instead of scanning every edge.
        private static void BuildEdgeShapes(PhysicsArea area, PhysicsBody proxyBody, NativeList<PhysicsShape> edgeShapes)
        {
            DestroyProxyShapes(edgeShapes);

            switch (area)
            {
                case PhysicsAreaContour outline:
                    BuildContourQueryShapes(outline, proxyBody, edgeShapes, edges: true);
                    break;

                case PhysicsAreaPath path:
                    BuildPathQueryShapes(path, proxyBody, edgeShapes, edges: true);
                    break;
            }
        }

        // One vertex circle (or edge segment) per authored element of every contour in the group, placed with the same chain the contour handles use.
        private static void BuildContourQueryShapes(PhysicsAreaContour outline, PhysicsBody proxyBody, NativeList<PhysicsShape> shapes, bool edges)
        {
            var group = outline.activeGeometry;
            if (group == null)
                return;

            if (!TryGetOwningCompositeRelative(outline, out var relative, out _) && !outline.TryGetGeometryRelativeMatrix(out relative))
                return;
            relative = outline.transformation.ComposeWith(relative);

            var definition = PhysicsArea.PrepareEditWorldDefinition(outline.activeDefinition);

            for (var c = 0; c < group.contourCount; c++)
            {
                var contour = group[c];

                // Each contour's own placement sits inside the area's matrix, so its query shapes land on the same vertices its handles do.
                var placed = ContourRelativeMatrix(group, c, relative);

                if (edges)
                    AppendEdgeSegments(proxyBody, shapes, definition, outline, group: 0, contourIndex: c, contour.vertexCount, closed: true, i => placed.MultiplyPoint3x4(contour[i]));
                else
                    AppendVertexCircles(proxyBody, shapes, definition, outline, group: 0, contourIndex: c, contour.vertexCount, i => placed.MultiplyPoint3x4(contour[i]));
            }
        }

        // One vertex circle (or edge segment) per authored path element, placed with the same chain the path handles use.
        private static void BuildPathQueryShapes(PhysicsAreaPath path, PhysicsBody proxyBody, NativeList<PhysicsShape> shapes, bool edges)
        {
            var vertices = path.activeGeometry.vertices;
            if (vertices == null || vertices.Length == 0)
                return;

            if (!TryGetOwningCompositeRelative(path, out var relative, out _) && !path.TryGetGeometryRelativeMatrix(out relative))
                return;
            relative = path.transformation.ComposeWith(relative);

            var definition = PhysicsArea.PrepareEditWorldDefinition(path.activeDefinition);

            if (edges)
                AppendEdgeSegments(proxyBody, shapes, definition, path, group: 0, contourIndex: 0, vertices.Length, closed: false, i => relative.MultiplyPoint3x4(vertices[i]));
            else
                AppendVertexCircles(proxyBody, shapes, definition, path, group: 0, contourIndex: 0, vertices.Length, i => relative.MultiplyPoint3x4(vertices[i]));
        }

        // Batch-create one contour's worth of vertex circles: the category filter and hidden draw state ride the creation definition, and identity lands in one batched owner-user-data call.
        // Zero radius is valid circle geometry, and the world renderer skips circles at or below zero radius, so they are invisible without any draw flag.
        private static void AppendVertexCircles(PhysicsBody proxyBody, NativeList<PhysicsShape> vertexShapes, PhysicsShapeDefinition definition,
            PhysicsArea area, int group, int contourIndex, int count, System.Func<int, Vector2> vertexAt)
        {
            if (count == 0)
                return;

            definition.contactFilter = new PhysicsShape.ContactFilter(PhysicsProxyWorld.VertexCategory, PhysicsProxyWorld.VertexCategory, 0);
            definition.worldDrawing = false;

            // Editor tooling may allocate, so the transient buffers are fine.
            var circles = new NativeArray<CircleGeometry>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var userDatas = new NativeArray<PhysicsUserData>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);

            for (var i = 0; i < count; i++)
            {
                circles[i] = new CircleGeometry { center = vertexAt(i), radius = 0f };
                userDatas[i] = new PhysicsUserData
                {
                    objectValue = area,
                    vector3IntValue = new Vector3Int(group, contourIndex, i)
                };
            }

            using (circles)
            using (userDatas)
            {
                var created = proxyBody.CreateShapeBatch(circles.AsReadOnlySpan(), definition);
                if (!created.IsCreated || created.Length == 0)
                    return;

                using (created)
                {
                    PhysicsShape.SetOwnerUserData(created.AsReadOnlySpan(), userDatas.AsReadOnlySpan().Slice(0, created.Length));
                    vertexShapes.AddRange(created);
                }
            }
        }

        // Batch-create one contour's worth of edge segments: each edge keyed by its authored END vertex index
        // (the wrap-around edge ends at zero), matching how the vertex handles number their edges.
        // The category filter and hidden draw state ride the creation definition, and identity lands in one batched owner-user-data call.
        // An edge whose transformed endpoints sit below the engine's minimum segment length is skipped (it cannot be gripped or take a vertex meaningfully),
        // so the created shapes do not map one-to-one onto authored edges; the identity stamp is what carries the mapping.
        private static void AppendEdgeSegments(PhysicsBody proxyBody, NativeList<PhysicsShape> edgeShapes, PhysicsShapeDefinition definition,
            PhysicsArea area, int group, int contourIndex, int count, bool closed, System.Func<int, Vector2> vertexAt)
        {
            var edgeCount = closed ? count : count - 1;
            if (count < 2 || edgeCount < 1)
                return;

            definition.contactFilter = new PhysicsShape.ContactFilter(PhysicsProxyWorld.EdgeCategory, PhysicsProxyWorld.EdgeCategory, 0);
            definition.worldDrawing = false;

            // Editor tooling may allocate, so the transient buffers are fine.
            var segments = new NativeArray<SegmentGeometry>(edgeCount, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var userDatas = new NativeArray<PhysicsUserData>(edgeCount, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var valid = 0;

            var firstEnd = closed ? 0 : 1;
            for (var e = 0; e < edgeCount; e++)
            {
                var end = firstEnd + e >= count ? 0 : firstEnd + e;
                var startVertex = vertexAt(end == 0 ? count - 1 : end - 1);
                var endVertex = vertexAt(end);

                if (PathGeometry.AreTooClose(startVertex, endVertex))
                    continue;

                segments[valid] = new SegmentGeometry { point1 = startVertex, point2 = endVertex };
                userDatas[valid] = new PhysicsUserData
                {
                    objectValue = area,
                    vector3IntValue = new Vector3Int(group, contourIndex, end)
                };
                valid++;
            }

            using (segments)
            using (userDatas)
            {
                if (valid == 0)
                    return;

                var created = proxyBody.CreateShapeBatch(segments.AsReadOnlySpan().Slice(0, valid), definition);
                if (!created.IsCreated || created.Length == 0)
                    return;

                using (created)
                {
                    PhysicsShape.SetOwnerUserData(created.AsReadOnlySpan(), userDatas.AsReadOnlySpan().Slice(0, created.Length));
                    edgeShapes.AddRange(created);
                }
            }
        }

        // The cursor's vertex and edge queries, run once per GUI event: one broadphase overlap per category, reduced to the nearest vertex and edge per (area, group, contour).
        // Every consumer (the dense handle window, the active-contour choice, the edge grip, the add-vertex previews) reads these results instead of scanning.
        private void CollectCursorQueries()
        {
            m_VertexHits.Clear();
            m_EdgeHits.Clear();

            if (!TryGetCursorPlanePosition(out var position, out var hit))
                return;

            // A deliberately generous radius (well beyond grab range), so the handle window appears while approaching the outline
            // rather than only once the cursor is on it; outside it a dense shape shows no handles at all.
            // The edge consumers apply their own tighter grab-range checks to what this returns.
            var geometry = new CircleGeometry
            {
                center = position,
                radius = HandleUtility.GetHandleSize(hit) * VertexWindowRadiusScale
            };

            var world = PhysicsProxyWorld.World;

            var vertexFilter = new PhysicsQuery.QueryFilter(PhysicsProxyWorld.VertexCategory, PhysicsProxyWorld.VertexCategory, PhysicsWorld.IgnoreFilter.None);
            using (var results = world.OverlapGeometry(geometry, vertexFilter, Allocator.Temp))
            {
                for (var i = 0; i < results.Length; i++)
                {
                    var shape = results[i].shape;
                    if (!shape.isValid)
                        continue;

                    var userData = shape.ownerUserData;
                    if (userData.objectValue is not PhysicsArea area || area == null)
                        continue;

                    var identity = userData.vector3IntValue;
                    var worldCenter = shape.body.transform.TransformPoint(shape.circleGeometry.center);
                    var distanceSqr = (worldCenter - position).sqrMagnitude;

                    var contourKey = (area, identity.x, identity.y);
                    if (!m_VertexHits.TryGetValue(contourKey, out var best) || distanceSqr < best.distanceSqr)
                        m_VertexHits[contourKey] = new VertexHit { vertex = identity.z, distanceSqr = distanceSqr };
                }
            }

            var edgeFilter = new PhysicsQuery.QueryFilter(PhysicsProxyWorld.EdgeCategory, PhysicsProxyWorld.EdgeCategory, PhysicsWorld.IgnoreFilter.None);
            using (var results = world.OverlapGeometry(geometry, edgeFilter, Allocator.Temp))
            {
                for (var i = 0; i < results.Length; i++)
                {
                    var shape = results[i].shape;
                    if (!shape.isValid)
                        continue;

                    var userData = shape.ownerUserData;
                    if (userData.objectValue is not PhysicsArea area || area == null)
                        continue;

                    var identity = userData.vector3IntValue;
                    var distanceSqr = (shape.ClosestPoint(position) - position).sqrMagnitude;

                    var contourKey = (area, identity.x, identity.y);
                    if (!m_EdgeHits.TryGetValue(contourKey, out var best) || distanceSqr < best.distanceSqr)
                        m_EdgeHits[contourKey] = new EdgeHit { endVertex = identity.z, distanceSqr = distanceSqr };
                }
            }
        }

        // The plane-space distance from a scene position to the nearest hidden edge shape, or float.MaxValue when none is within the probe.
        // Serves the frame element's grip avoidance (see PhysicsSceneHandleContext.outlineDistance): one broadphase overlap, no scans.
        private static float EdgeWorldDistance(Vector3 scenePosition)
        {
            var world = PhysicsProxyWorld.World;
            var position = PhysicsMath.ToPosition2D(scenePosition, world.transformPlane, world.transformPlaneCustom);

            var geometry = new CircleGeometry
            {
                center = position,
                radius = HandleUtility.GetHandleSize(scenePosition) * GripProbeRadiusScale
            };

            var nearest = float.MaxValue;
            var filter = new PhysicsQuery.QueryFilter(PhysicsProxyWorld.EdgeCategory, PhysicsProxyWorld.EdgeCategory, PhysicsWorld.IgnoreFilter.None);
            using var results = world.OverlapGeometry(geometry, filter, Allocator.Temp);

            for (var i = 0; i < results.Length; i++)
            {
                var shape = results[i].shape;
                if (!shape.isValid)
                    continue;

                nearest = Mathf.Min(nearest, (shape.ClosestPoint(position) - position).magnitude);
            }

            return nearest;
        }

        // The vertex the dense handle window should center on for one shape, or -1 when the cursor is not near it.
        private int WindowCenterVertex(PhysicsArea area, int group, int contourIndex) =>
            m_VertexHits.TryGetValue((area, group, contourIndex), out var hitEntry) ? hitEntry.vertex : -1;

        // The end-vertex index of the edge nearest the cursor for one shape, or -1 when the cursor is near none of its edges.
        private int NearestEdgeEnd(PhysicsArea area, int group, int contourIndex) =>
            m_EdgeHits.TryGetValue((area, group, contourIndex), out var hitEntry) ? hitEntry.endVertex : -1;

        // The selected contour nearest the cursor (by vertex) for one area/group, or -1 when the cursor is near none of them.
        private int NearestContourFromHits(PhysicsArea area, int group, List<int> selectedContours)
        {
            var best = -1;
            var bestSqr = float.MaxValue;

            foreach (var index in selectedContours)
            {
                if (!m_VertexHits.TryGetValue((area, group, index), out var hitEntry) || hitEntry.distanceSqr >= bestSqr)
                    continue;

                bestSqr = hitEntry.distanceSqr;
                best = index;
            }

            return best;
        }

        #region Internal

        // The vertex-window query radius as a multiple of the screen-constant handle base size.
        // Much larger than the pick radius, so a user approaching a shape sees its handles well before the cursor reaches the outline.
        private const float VertexWindowRadiusScale = 2f;

        // The grip-avoidance probe radius as a multiple of the screen-constant handle base size, comfortably wider than any add-vertex band.
        private const float GripProbeRadiusScale = 2f;

        // NoAutoStaticsCleanup: an immutable cached delegate for the frame grip's outline avoidance (no per-context allocation), so it never needs resetting.
        [NoAutoStaticsCleanup]
        private static readonly System.Func<Vector3, float> s_EdgeWorldDistance = EdgeWorldDistance;

        private struct VertexHit
        {
            public int vertex;
            public float distanceSqr;
        }

        private struct EdgeHit
        {
            public int endVertex;
            public float distanceSqr;
        }

        // This event's cursor query results: the nearest vertex and edge per (area, group, contour).
        // Cleared and refilled by CollectCursorQueries each GUI event; both stay small (only shapes within the query radius contribute).
        private readonly Dictionary<(PhysicsArea area, int group, int contour), VertexHit> m_VertexHits = new();
        private readonly Dictionary<(PhysicsArea area, int group, int contour), EdgeHit> m_EdgeHits = new();

        #endregion
    }
}
