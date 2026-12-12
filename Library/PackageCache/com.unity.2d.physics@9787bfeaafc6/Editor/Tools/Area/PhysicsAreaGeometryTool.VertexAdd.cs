using System;
using System.Collections.Generic;

using Unity.Collections;
using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // The floating add-vertex handle: while the reveal key is held, the closest point on a selected shape's edge near the cursor shows a handle, and clicking it inserts a vertex there.
    // One overlap query around the cursor finds the nearby pick shapes, so the per-frame cost never scales with the scene's total vertex count; only the hit layers' own edges are then scanned.
    // One handle shows per qualifying area (overlapping areas each get their own), and each carries its full insertion identity so a click is never ambiguous.
    internal sealed partial class PhysicsAreaGeometryTool
    {
        // A qualifying spot to insert a vertex: where it lands in the authored data, and where it sits for drawing.
        private struct VertexAddCandidate
        {
            public PhysicsArea area; // The area the vertex is inserted into.
            public int layerIndex; // The pick layer: a composite's layer, a contour group's contour, or zero for a non-layered area.
            public int insertIndex; // The authored vertex index the new vertex takes.
            public Vector2 localPoint; // The insertion point in the authored (local) space the writer commits to.
            public Vector2 bodyPoint; // The same point in body space, for drawing the handle.
            public PhysicsBody body; // The body the handle context is built on (the hit pick shape's proxy body).
            public float planeDistanceSqr; // Cursor-to-point distance in the editing plane, for picking the best edge per area.
            public float normalizedDistance; // The same distance as a fraction of the show range, which the click control reports scaled so a shown handle always beats the picker.
        }

        // Run the floating add-vertex handles for this event: collect the qualifying spots around the cursor, then draw one click handle per area.
        // Nothing shows while the reveal key is up or another control owns a drag; the handle is a pure click, so it never needs to survive either state.
        private void HandleVertexAdd()
        {
            if (PhysicsSceneHandles.centerRevealArmed && GUIUtility.hotControl == 0)
                CollectVertexAddCandidates();
            else
                m_VertexAddCandidates.Clear();

            // One control id per target, reserved unconditionally and in the same order the handle dispatch uses, so the id layout never depends on the reveal key,
            // on another control owning a drag, or on how many candidates the cursor happens to be near.
            // Reserving a varying number would shift every handle id that follows, and a control grabbed on the press would no longer be the one the drag reaches.
            foreach (var obj in targets)
            {
                var controlId = GUIUtility.GetControlID(VertexAddControlHint, FocusType.Passive);

                if (obj is not PhysicsArea area)
                    continue;

                var index = VertexAddCandidateFor(area);
                if (index >= 0)
                    DrawVertexAddHandle(controlId, m_VertexAddCandidates[index]);
            }
        }

        // The candidate resolved for one area this pass, or -1 when none qualified.
        private int VertexAddCandidateFor(PhysicsArea area)
        {
            for (var i = 0; i < m_VertexAddCandidates.Count; i++)
            {
                if (m_VertexAddCandidates[i].area == area)
                    return i;
            }

            return -1;
        }

        // Find the best insertion spot per area near the cursor: one overlap query filtered to the pick shapes (circles and capsules skipped at the query level),
        // hits reduced to unique selected layers, then each hit layer's own authored edges scanned for the closest point.
        private void CollectVertexAddCandidates()
        {
            m_VertexAddCandidates.Clear();

            if (!TryGetCursorPlanePosition(out var cursorPlane, out var hit))
                return;

            var radius = HandleUtility.GetHandleSize(hit) * (handleEdgeRange <= 0f ? PhysicsGeometryToolPreferences.DefaultHandleEdgeRange : handleEdgeRange);
            var world = PhysicsProxyWorld.World;
            var geometry = new CircleGeometry
            {
                center = cursorPlane,
                radius = radius
            };

            // Circles and capsules can never take a vertex, so the query skips them outright.
            var filter = new PhysicsQuery.QueryFilter(PhysicsProxyWorld.PickCategory, PhysicsProxyWorld.PickCategory, PhysicsWorld.IgnoreFilter.IgnoreCircleShapes | PhysicsWorld.IgnoreFilter.IgnoreCapsuleShapes);
            using var results = world.OverlapGeometry(geometry, filter, Allocator.Temp);

            for (var i = 0; i < results.Length; i++)
            {
                var shape = results[i].shape;
                if (!shape.isValid)
                    continue;

                var userData = shape.ownerUserData;
                if (userData.objectValue is not PhysicsArea area || area == null || TargetOrder(area) < 0)
                    continue;

                // Only selected layers offer the handle, the same reduction the vertex handles already apply.
                var layerIndex = userData.intValue;
                var selection = SelectedLayersFor(area);
                if (selection == null || !selection.Contains(layerIndex))
                    continue;

                // A contour or path hit may be one of many chain segments of the same layer; resolve each unique layer once.
                if (ContainsVertexAddCandidate(area, layerIndex))
                    continue;

                if (!TryResolveVertexAdd(area, layerIndex, shape.body, cursorPlane, radius, out var candidate))
                    continue;

                // One handle per area: a nearer edge on another of its layers replaces the earlier one.
                var replaced = false;
                for (var c = 0; c < m_VertexAddCandidates.Count; c++)
                {
                    if (m_VertexAddCandidates[c].area != area)
                        continue;

                    if (candidate.planeDistanceSqr < m_VertexAddCandidates[c].planeDistanceSqr)
                        m_VertexAddCandidates[c] = candidate;
                    replaced = true;
                    break;
                }

                if (!replaced)
                    m_VertexAddCandidates.Add(candidate);
            }
        }

        // Whether a candidate for this exact layer has already been resolved this pass.
        private bool ContainsVertexAddCandidate(PhysicsArea area, int layerIndex)
        {
            foreach (var candidate in m_VertexAddCandidates)
                if (candidate.area == area && candidate.layerIndex == layerIndex)
                    return true;

            return false;
        }

        // Resolve the closest authored edge of one hit layer: transform the cursor into that layer's authored space, scan its own edges there, and map the winner back out.
        // Scanning in the authored space costs no per-vertex transforms; the show/hide rules then measure the mapped-back result in real plane and screen space.
        // Applies the same consent and broken-asset conditions the handle and drag paths apply, so the handle never offers an edit that could not commit.
        private bool TryResolveVertexAdd(PhysicsArea area, int layerIndex, PhysicsBody body, Vector2 cursorPlane, float radius, out VertexAddCandidate candidate)
        {
            candidate = default;

            if (!body.isValid)
                return false;

            var cursorBody = body.transform.InverseTransformPoint(cursorPlane);

            int insertIndex;
            Vector2 localPoint;
            Vector2 localStart;
            Vector2 localEnd;
            Matrix4x4 forward;

            switch (area)
            {
                case PhysicsAreaContour outline:
                {
                    if (!CanCommitGeometry(outline.geometryAssetBase))
                        return false;

                    var group = outline.activeGeometry;
                    if (group == null || layerIndex < 0 || layerIndex >= group.contourCount)
                        return false;

                    var contour = group[layerIndex];
                    if (contour.vertexCount < 3)
                        return false;

                    // The nearest edge comes from the cursor's edge query, so only the one winning edge is ever touched.
                    var edgeEnd = NearestEdgeEnd(outline, 0, layerIndex);
                    if (edgeEnd < 0 || edgeEnd >= contour.vertexCount)
                        return false;

                    // The contour's own placement rides inside the area's matrix, so the cursor lands in the space its vertices are authored in.
                    forward = ContourRelativeMatrix(group, layerIndex, BuildContext(outline, body).relativeMatrix);
                    var cursorLocal = (Vector2)forward.inverse.MultiplyPoint3x4(cursorBody);

                    insertIndex = edgeEnd;
                    localStart = contour[edgeEnd == 0 ? contour.vertexCount - 1 : edgeEnd - 1];
                    localEnd = contour[edgeEnd];
                    localPoint = ProjectOntoEdge(cursorLocal, localStart, localEnd);

                    // The neighbors must stay at least the engine's minimum edge length away, or the insert would invalidate the contour.
                    if (PathGeometry.AreTooClose(localPoint, localStart) || PathGeometry.AreTooClose(localPoint, localEnd))
                        return false;

                    break;
                }

                case PhysicsAreaPath path:
                {
                    if (!CanCommitGeometry(path.geometryAssetBase))
                        return false;

                    var pathGeometry = path.activeGeometry;
                    var vertices = pathGeometry.vertices;
                    if (vertices == null || vertices.Length < 2)
                        return false;

                    // The nearest edge comes from the cursor's edge query; an open path's edges end at indices one through count minus one.
                    var edgeEnd = NearestEdgeEnd(path, 0, 0);
                    if (edgeEnd < 1 || edgeEnd >= vertices.Length)
                        return false;

                    forward = BuildContext(path, body).relativeMatrix;
                    var cursorLocal = (Vector2)forward.inverse.MultiplyPoint3x4(cursorBody);

                    insertIndex = edgeEnd;
                    localStart = vertices[edgeEnd - 1];
                    localEnd = vertices[edgeEnd];
                    localPoint = ProjectOntoEdge(cursorLocal, localStart, localEnd);

                    if (PathGeometry.AreTooClose(localPoint, localStart) || PathGeometry.AreTooClose(localPoint, localEnd))
                        return false;

                    break;
                }

                case PhysicsAreaComposite composite:
                {
                    var compositeGeometry = composite.activeGeometry;
                    if (compositeGeometry == null || layerIndex < 0 || layerIndex >= compositeGeometry.layerCount)
                        return false;

                    var layer = compositeGeometry[layerIndex];
                    if (layer.layerKind == PhysicsAreaComposite.LayerKind.Pose || layer.scale <= 0f || !CanCommitGeometry(GetLayerAsset(layer)))
                        return false;

                    if (!composite.TryGetRelativeMatrix(out var compositeRelative))
                        return false;
                    compositeRelative = composite.transformation.ComposeWith(compositeRelative);

                    forward = compositeRelative
                        * PhysicsAreaComposite.PlacementMatrix(compositeRelative, layer.transformation.transform)
                        * Matrix4x4.Scale(new Vector3(layer.scale, layer.scale, 1f));
                    var cursorLocal = (Vector2)forward.inverse.MultiplyPoint3x4(cursorBody);

                    var proxy = ResolveLayerGeometry(layer);
                    if (proxy.shapeType != PhysicsShape.ShapeType.Polygon)
                        return false;

                    var polygon = proxy.polygonGeometry;
                    if (polygon.count < 3 || polygon.count >= PhysicsConstants.MaxPolygonVertices)
                        return false;

                    var polygonVertices = polygon.vertices;
                    PhysicsSceneHandles.ClosestEdgeScan(i => polygonVertices[i], polygon.count, cursorLocal, closed: true, out insertIndex, out localPoint, out localStart, out localEnd);
                    break;
                }

                default:
                {
                    // A non-layered primitive: only a polygon can take a vertex (circle, capsule, segment and chain-segment geometry is fixed).
                    if (!area.supportsGeometryEditing || !CanCommitGeometry(area.geometryAssetBase))
                        return false;

                    if (!TryGetAuthoredPolygon(area, out var polygon) || polygon.count < 3 || polygon.count >= PhysicsConstants.MaxPolygonVertices)
                        return false;

                    // The insert works on the authored polygon in its own space: a body-space edit round-tripped through the inverse placement
                    // recomputes the hull there, and under a scaled or rotated placement that recompute can silently swallow the freshly nudged vertex.
                    forward = BuildContext(area, body).relativeMatrix;
                    var cursorLocal = (Vector2)forward.inverse.MultiplyPoint3x4(cursorBody);

                    var polygonVertices = polygon.vertices;
                    PhysicsSceneHandles.ClosestEdgeScan(i => polygonVertices[i], polygon.count, cursorLocal, closed: true, out insertIndex, out localPoint, out localStart, out localEnd);
                    break;
                }
            }

            var bodyPoint = (Vector2)forward.MultiplyPoint3x4(localPoint);
            var planePoint = body.transform.TransformPoint(bodyPoint);

            // The show rule: the cursor must actually be near the edge, not merely overlapping the shape's interior.
            var planeDistanceSqr = (planePoint - cursorPlane).sqrMagnitude;
            if (planeDistanceSqr > radius * radius)
                return false;

            // The near-vertex hide rule, in screen space: close to an existing vertex the handle would overlap that vertex's own handle, so it yields.
            var context = BuildContext(area, body);
            var pointGui = HandleUtility.WorldToGUIPoint(context.ToScenePosition(bodyPoint));
            var startGui = HandleUtility.WorldToGUIPoint(context.ToScenePosition((Vector2)forward.MultiplyPoint3x4(localStart)));
            var endGui = HandleUtility.WorldToGUIPoint(context.ToScenePosition((Vector2)forward.MultiplyPoint3x4(localEnd)));
            var nearSqr = VertexAddNearVertexPixels * VertexAddNearVertexPixels;
            if ((pointGui - startGui).sqrMagnitude < nearSqr || (pointGui - endGui).sqrMagnitude < nearSqr)
                return false;

            candidate = new VertexAddCandidate
            {
                area = area,
                layerIndex = layerIndex,
                insertIndex = insertIndex,
                localPoint = localPoint,
                bodyPoint = bodyPoint,
                body = body,
                planeDistanceSqr = planeDistanceSqr,
                normalizedDistance = Mathf.Sqrt(planeDistanceSqr) / radius
            };
            return true;
        }

        // The clamped projection of a point onto one edge, in whatever space the edge's endpoints are in.
        private static Vector2 ProjectOntoEdge(Vector2 point, Vector2 edgeStart, Vector2 edgeEnd)
        {
            var edge = edgeEnd - edgeStart;
            var lengthSqr = edge.sqrMagnitude;
            if (lengthSqr < 1e-12f)
                return edgeStart;

            return edgeStart + edge * Mathf.Clamp01(Vector2.Dot(point - edgeStart, edge) / lengthSqr);
        }

        // The shared commit conditions every insertion writer needs: the geometry source is intact, and a shared asset only edits with consent.
        private static bool CanCommitGeometry(PhysicsAssetBase geometryAsset)
        {
            if (PhysicsComponentEditor.IsBrokenAssetReference(geometryAsset))
                return false;

            return geometryAsset == null || s_SharedConsent == SharedConsent.Granted;
        }

        // The authored (area-local) polygon a non-layered area edits: the dedicated polygon area's active geometry, or the multi-type primitive's when its active type is Polygon.
        // Any other area (or primitive type) has fixed geometry with nothing to insert into.
        private static bool TryGetAuthoredPolygon(PhysicsArea area, out PolygonGeometry polygonGeometry)
        {
            switch (area)
            {
                case PhysicsAreaPolygon polygonArea:
                    polygonGeometry = polygonArea.activeGeometry;
                    return true;

                case PhysicsAreaPrimitive primitiveArea when primitiveArea.shapeType == PhysicsShape.ShapeType.Polygon:
                    polygonGeometry = primitiveArea.activePolygonGeometry;
                    return true;

                default:
                    polygonGeometry = default;
                    return false;
            }
        }

        // Draw one candidate's click handle and insert on its click, on the control id its area already reserved.
        // The insert happens on the press itself (the handle is click-only, a drag means nothing); holding the control until release just eats the rest of the click.
        private void DrawVertexAddHandle(int controlId, in VertexAddCandidate candidate)
        {
            var context = BuildContext(candidate.area, candidate.body);
            var scenePosition = context.ToScenePosition(candidate.bodyPoint);
            var size = context.HandleSize(scenePosition);
            var evt = Event.current;

            switch (evt.GetTypeForControl(controlId))
            {
                case EventType.Layout:
                case EventType.MouseMove:
                    // The whole visible range is clickable: a shown handle always takes the click, inserting at the shown point, so the click can never fall through and deselect.
                    // The control reports the cursor's distance as a fraction of the show range, which keeps it under the shape picker's constant (see PickControlDistance)
                    // everywhere the handle shows, while a real handle directly under the cursor still reports less and wins; two overlapping areas' handles stay ordered by nearer edge.
                    HandleUtility.AddControl(controlId, candidate.normalizedDistance * VertexAddMaxControlDistance);
                    break;

                case EventType.MouseDown:
                    if (evt.button == 0 && !evt.alt && HandleUtility.nearestControl == controlId && GUIUtility.hotControl == 0)
                    {
                        GUIUtility.hotControl = controlId;
                        evt.Use();

                        CommitVertexAdd(candidate);
                        SceneView.RepaintAll();
                    }
                    break;

                case EventType.MouseUp:
                    if (GUIUtility.hotControl == controlId && evt.button == 0)
                    {
                        GUIUtility.hotControl = 0;
                        evt.Use();
                    }
                    break;

                case EventType.Repaint:
                {
                    var active = HandleUtility.nearestControl == controlId || GUIUtility.hotControl == controlId;

                    using (new Handles.DrawingScope(active ? handleHoverColor : addColor))
                        Handles.CubeHandleCap(controlId, scenePosition, Quaternion.identity, size * (active ? 1.3f : 1f), EventType.Repaint);
                    break;
                }
            }
        }

        // Write the inserted vertex into the candidate's authored data, through the same commit paths the vertex handles use.
        private void CommitVertexAdd(in VertexAddCandidate candidate)
        {
            switch (candidate.area)
            {
                case PhysicsAreaContour outline:
                {
                    var group = outline.activeGeometry;
                    if (group == null || candidate.layerIndex >= group.contourCount)
                        return;

                    CommitContourEdit(outline, CloneWithInsertedVertex(group, candidate.layerIndex, candidate.insertIndex, candidate.localPoint));
                    break;
                }

                case PhysicsAreaPath path:
                {
                    var geometry = path.activeGeometry;
                    var vertices = geometry.vertices;
                    if (vertices == null || candidate.insertIndex < 1 || candidate.insertIndex > vertices.Length - 1)
                        return;

                    var edited = new Vector2[vertices.Length + 1];
                    for (int i = 0, o = 0; i < vertices.Length; i++, o++)
                    {
                        if (i == candidate.insertIndex)
                            edited[o++] = candidate.localPoint;
                        edited[o] = vertices[i];
                    }

                    geometry.vertices = edited;
                    CommitPath(path, geometry);
                    RebuildProxy(path);
                    break;
                }

                case PhysicsAreaComposite composite:
                {
                    var compositeGeometry = composite.activeGeometry;
                    if (compositeGeometry == null || candidate.layerIndex >= compositeGeometry.layerCount)
                        return;

                    var layer = compositeGeometry[candidate.layerIndex];

                    var polygon = ResolveLayerGeometry(layer).polygonGeometry;
                    if (!TryInsertPolygonVertex(ref polygon, candidate.insertIndex, candidate.localPoint))
                        return;

                    layer.geometry = new PhysicsShape.ShapeProxy(polygon);
                    CommitCompositeLayer(composite, candidate.layerIndex, layer);
                    RebuildProxy(composite);
                    break;
                }

                default:
                {
                    if (!TryGetAuthoredPolygon(candidate.area, out var polygon))
                        return;

                    if (!TryInsertPolygonVertex(ref polygon, candidate.insertIndex, candidate.localPoint))
                        return;

                    CommitPolygon(candidate.area, polygon);
                    RebuildProxy(candidate.area);
                    break;
                }
            }
        }

        // Copy a contour group with one extra vertex inserted into one of its contours.
        // The group is authored data, so the edit builds a fresh group rather than mutating the one the component (or a shared asset) is currently holding.
        // Internal for the editor tests.
        internal static ContourGroupGeometry CloneWithInsertedVertex(ContourGroupGeometry group, int contourIndex, int insertIndex, Vector2 vertex)
        {
            var edited = new ContourGroupGeometry();

            for (var c = 0; c < group.contourCount; c++)
            {
                var source = group[c];
                var contour = new ContourGeometry(source.vertexCount + (c == contourIndex ? 1 : 0))
                {
                    transformation = source.transformation
                };

                for (var i = 0; i < source.vertexCount; i++)
                {
                    if (c == contourIndex && i == insertIndex)
                        contour.Add(vertex);
                    contour.Add(source[i]);
                }

                edited.Add(contour);
            }

            return edited;
        }

        // Insert a vertex into a polygon at the given edge, nudged off the edge line so the engine's collinear rule keeps it.
        // A vertex sitting exactly on the edge is collinear with its neighbors by construction and would be discarded when the polygon is built.
        // The nudge starts just above the engine's collinear distance and doubles until the vertex survives Validate(), so it stays the smallest offset that works.
        // Internal for the editor tests.
        internal static bool TryInsertPolygonVertex(ref PolygonGeometry polygonGeometry, int insertIndex, Vector2 point)
        {
            var count = polygonGeometry.count;
            if (count < 3 || count >= PhysicsConstants.MaxPolygonVertices || insertIndex < 0 || insertIndex >= count)
                return false;

            // The edge the point sits on runs from the previous vertex to insertIndex; its outward face normal is stored on the previous vertex.
            var normal = polygonGeometry.normals[insertIndex == 0 ? count - 1 : insertIndex - 1];

            var offset = PhysicsWorld.minPolygonCollinearDistance * PolygonInsertOffsetScale;
            for (var attempt = 0; attempt < PolygonInsertAttempts; attempt++, offset *= 2f)
            {
                var inserted = PolygonGeometry.InsertVertex(polygonGeometry, insertIndex, point + normal * offset).Validate();
                if (!inserted.isValid || inserted.count != count + 1)
                    continue;

                polygonGeometry = inserted;
                return true;
            }

            return false;
        }

        #region Internal

        // The near-vertex hide distance in screen pixels: closer than this to either edge endpoint the handle would overlap that vertex's own handle, so it hides.
        // Deliberately much larger than the engine's minimum edge length, which the insertion writers still guard independently.
        private const float VertexAddNearVertexPixels = 24f;

        // The nudge applied to an inserted polygon vertex, as a multiple of the engine's collinear distance: just above what the polygon build would discard, visibly insignificant.
        private const float PolygonInsertOffsetScale = 1.5f;

        // How many doublings of the nudge are tried before an insert is abandoned (numerical precision under a heavily scaled placement can eat the first attempt).
        private const int PolygonInsertAttempts = 3;

        // What the click control reports at the show range's outer edge: just under the shape picker's 4.9, so a visible handle always beats the picker for the click whatever the range preference.
        private const float VertexAddMaxControlDistance = 4.5f;

        // Control-id hint for the floating add-vertex handles.
        private static readonly int VertexAddControlHint = "PhysicsAreaVertexAdd".GetHashCode();

        // The insertion spots resolved this event, one per qualifying area.
        private readonly List<VertexAddCandidate> m_VertexAddCandidates = new();

        #endregion
    }
}
