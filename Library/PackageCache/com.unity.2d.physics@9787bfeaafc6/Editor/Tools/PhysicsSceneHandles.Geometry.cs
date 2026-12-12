using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Per-shape geometry handles: circle, capsule, segment, chain segment, and polygon.
    internal static partial class PhysicsSceneHandles
    {
        /// <summary>
        /// Circle handles: a size handle (radius), and the center move handle shown while the reveal key (Shift) is held.
        /// A circle has no orientation, so its center offers no rotate grip. Returns true if the geometry changed.
        /// Sets <paramref name="hovered"/> to true when any of its handles is the nearest control.
        /// When the context asks for a Transformation edit the move handle reports through <paramref name="motion"/> instead of moving the center.
        /// </summary>
        public static bool Circle(ref CircleGeometry geometry, in PhysicsSceneHandleContext context, out bool hovered, out PhysicsCenterMotion motion)
        {
            hovered = false;
            motion = default;
            var changed = false;
            var direction = context.HandleDirection;
            var right = context.TransformedVector(Vector3.right);
            var up = context.TransformedVector(Vector3.up);

            // Captured before any slider runs (the slider's evt.Use() flips evt.type to Used).
            var evtType = Event.current.type;

            var origin = context.ToScenePosition(geometry.center);
            var size = context.HandleSize(origin);
            int radiusId;

            using (new Handles.DrawingScope(Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one)))
            {
                // Radius.
                var planeScale = context.PlaneScale;
                EditorGUI.BeginChangeCheck();
                radiusId = GUIUtility.GetControlID(FocusType.Passive);
                var newRadius = HoverSlider2D(context, radiusId, right * geometry.radius * planeScale, direction, right, up, size, context.handleIdleColor, Handles.SphereHandleCap);
                if (EditorGUI.EndChangeCheck())
                {
                    // Project onto the radial axis so off-axis cursor motion does not judder the radius.
                    geometry.radius = Mathf.Max(0f, Vector3.Dot(right, newRadius)) / planeScale;
                    changed = true;
                }

                if (context.ShowLabel(IsHandleActive(radiusId)))
                    DrawLabel(context, right * geometry.radius + LabelOffset(context, size), context.RadiusLabel(geometry.radius));
            }

            // Center: move only, no rotate grip (rotating a circle about its own center changes nothing).
            if (CenterHandle(context, geometry.center, evtType, out var moveOffset, out _, out var centerHovered, allowRotation: false))
            {
                if (context.centerEditTarget == PhysicsGeometryEditTarget.Transformation)
                {
                    motion.changed = true;
                    motion.offset = moveOffset;
                }
                else
                {
                    geometry.center += moveOffset;
                    changed = true;
                }
            }

            // Any handle active (center or radius, hovered or being dragged) lights the whole shape; the active handle itself is tinted by HoverSlider2D.
            hovered = centerHovered || IsHandleActive(radiusId);
            return changed;
        }

        /// <summary>
        /// Capsule handles: a size handle (radius), a handle per endpoint, and the center move/rotate gizmo shown while the reveal key (Shift) is held.
        /// The gizmo's grip rotates both centers about their midpoint, the same gesture the pose and anchor frames use.
        /// Returns true if the geometry changed. Sets <paramref name="hovered"/> to true when any of its handles is the
        /// nearest control.
        /// When the context asks for a Transformation edit the whole-shape move and rotate report through <paramref name="motion"/> instead of moving the centers.
        /// </summary>
        public static bool Capsule(ref CapsuleGeometry geometry, in PhysicsSceneHandleContext context, out bool hovered, out PhysicsCenterMotion motion)
        {
            hovered = false;
            motion = default;
            var changed = false;
            var direction = context.HandleDirection;

            // Captured before any slider runs (the slider's evt.Use() flips evt.type to Used).
            var evtType = Event.current.type;

            // Orient the radius handle perpendicular to the capsule axis.
            var axisUp = (Vector3)(geometry.center1 - geometry.center2).normalized;
            var axisRight = new Vector3(axisUp.y, -axisUp.x, 0f);
            var right = context.TransformedVector(axisRight);
            var up = context.TransformedVector(axisUp);

            var midOrigin = context.ToScenePosition((geometry.center1 + geometry.center2) * 0.5f);

            // Radius (at the midpoint).
            var size = context.HandleSize(midOrigin);
            int radiusId;
            using (new Handles.DrawingScope(Matrix4x4.TRS(midOrigin, Quaternion.identity, Vector3.one)))
            {
                var planeScale = context.PlaneScale;
                EditorGUI.BeginChangeCheck();
                radiusId = GUIUtility.GetControlID(FocusType.Passive);
                var newRadius = HoverSlider2D(context, radiusId, right * geometry.radius * planeScale, direction, right, up, size, context.handleIdleColor, Handles.SphereHandleCap);
                if (EditorGUI.EndChangeCheck())
                {
                    // Project onto the radial axis so off-axis cursor motion does not judder the radius;
                    // clamped non-negative (isValid remains the authority on validity).
                    geometry.radius = Mathf.Max(0f, Vector3.Dot(right, newRadius)) / planeScale;
                    changed = true;
                }

                if (context.ShowLabel(IsHandleActive(radiusId)))
                    DrawLabel(context, right * geometry.radius + LabelOffset(context, size), context.RadiusLabel(geometry.radius));
            }

            // The center gizmo moves both centers, or rotates them about their midpoint via its grip.
            var pivot = (geometry.center1 + geometry.center2) * 0.5f;
            var rotation = 0f;
            var editTransformation = context.centerEditTarget == PhysicsGeometryEditTarget.Transformation;

            if (CenterHandle(context, pivot, evtType, out var moveOffset, out var centerRotation, out hovered))
            {
                if (centerRotation != 0f)
                    rotation = centerRotation;
                else if (editTransformation)
                {
                    motion.changed = true;
                    motion.offset = moveOffset;
                }
                else
                {
                    geometry.center1 += moveOffset;
                    geometry.center2 += moveOffset;
                    changed = true;
                }
            }

            // Endpoint 1.
            if (PointHandle(context, geometry.center1, right, up, direction, context.handleIdleColor, Handles.CubeHandleCap, out var move1, out var hover1))
            {
                geometry.center1 += move1;
                changed = true;
            }

            // Endpoint 2.
            if (PointHandle(context, geometry.center2, right, up, direction, context.handleIdleColor, Handles.CubeHandleCap, out var move2, out var hover2))
            {
                geometry.center2 += move2;
                changed = true;
            }

            // A whole-shape rotation turns about the midpoint, so it follows the same edit target as the move.
            if (rotation != 0f)
            {
                if (editTransformation)
                {
                    motion.changed = true;
                    motion.rotation = rotation;
                }
                else
                {
                    PhysicsMath.CosSin(rotation, out var cos, out var sin);
                    geometry.center1 = RotatePoint(geometry.center1, pivot, cos, sin);
                    geometry.center2 = RotatePoint(geometry.center2, pivot, cos, sin);
                    changed = true;
                }
            }

            // Any handle active (move-all, radius, or either endpoint, hovered or being dragged) lights the whole shape.
            hovered = hovered || IsHandleActive(radiusId) || hover1 || hover2;

            return changed;
        }

        /// <summary>
        /// Segment handles: a handle per endpoint, and the midpoint move/rotate gizmo shown while the reveal key (Shift) is held.
        /// The gizmo's grip rotates both endpoints about their midpoint, the same gesture the pose and anchor frames use.
        /// Returns true if the geometry changed. Sets
        /// <paramref name="hovered"/> to true when any of its handles is the nearest control.
        /// When the context asks for a Transformation edit the whole-shape move and rotate report through <paramref name="motion"/> instead of moving the points.
        /// </summary>
        public static bool Segment(ref SegmentGeometry geometry, in PhysicsSceneHandleContext context, out bool hovered, out PhysicsCenterMotion motion)
        {
            hovered = false;
            motion = default;
            var changed = false;
            var direction = context.HandleDirection;
            var right = context.TransformedVector(Vector3.right);
            var up = context.TransformedVector(Vector3.up);

            // Captured before any slider runs (the slider's evt.Use() flips evt.type to Used).
            var evtType = Event.current.type;

            // The center gizmo moves both points, or rotates them about their midpoint via its grip.
            var pivot = geometry.midPoint;
            var rotation = 0f;
            var editTransformation = context.centerEditTarget == PhysicsGeometryEditTarget.Transformation;

            if (CenterHandle(context, pivot, evtType, out var moveOffset, out var centerRotation, out hovered))
            {
                if (centerRotation != 0f)
                    rotation = centerRotation;
                else if (editTransformation)
                {
                    motion.changed = true;
                    motion.offset = moveOffset;
                }
                else
                {
                    geometry.point1 += moveOffset;
                    geometry.point2 += moveOffset;
                    changed = true;
                }
            }

            // Point 1.
            if (PointHandle(context, geometry.point1, right, up, direction, context.handleIdleColor, Handles.CubeHandleCap, out var move1, out var hover1))
            {
                geometry.point1 += move1;
                changed = true;
            }

            // Point 2.
            if (PointHandle(context, geometry.point2, right, up, direction, context.handleIdleColor, Handles.CubeHandleCap, out var move2, out var hover2))
            {
                geometry.point2 += move2;
                changed = true;
            }

            // A whole-shape rotation turns about the midpoint, so it follows the same edit target as the move.
            if (rotation != 0f)
            {
                if (editTransformation)
                {
                    motion.changed = true;
                    motion.rotation = rotation;
                }
                else
                {
                    PhysicsMath.CosSin(rotation, out var cos, out var sin);
                    geometry.point1 = RotatePoint(geometry.point1, pivot, cos, sin);
                    geometry.point2 = RotatePoint(geometry.point2, pivot, cos, sin);
                    changed = true;
                }
            }

            // Any handle hovered (move-all or either endpoint) lights the whole shape.
            hovered = hovered || hover1 || hover2;

            // The two points can be dragged too close for the engine to build from; the caller's isValid check keeps that out of the commit.
            // Draw the attempted segment in the invalid color so it is clear why the drag will not take.
            if (changed && !geometry.isValid)
                DrawInvalidSegment(geometry.point1, geometry.point2, context);

            return changed;
        }

        /// <summary>
        /// Chain-segment handles: the two segment endpoints (cube caps) plus the two ghost vertices
        /// (sphere caps, drawn as ghost1 -&gt; point1 -&gt; point2 -&gt; ghost2), and the midpoint move/rotate gizmo
        /// shown while the reveal key (Shift) is held. The gizmo's grip rotates the endpoints and both ghosts
        /// about the segment midpoint, the same gesture the pose and anchor frames use.
        /// Returns true if the geometry changed. Sets <paramref name="hovered"/> to true when
        /// any of its handles is the nearest control.
        /// When the context asks for a Transformation edit the whole-shape move and rotate report through <paramref name="motion"/> instead of moving the points.
        /// </summary>
        public static bool ChainSegment(ref ChainSegmentGeometry geometry, in PhysicsSceneHandleContext context, out bool hovered, out PhysicsCenterMotion motion)
        {
            hovered = false;
            motion = default;
            var changed = false;
            var direction = context.HandleDirection;
            var right = context.TransformedVector(Vector3.right);
            var up = context.TransformedVector(Vector3.up);

            // Captured before any slider runs (the slider's evt.Use() flips evt.type to Used).
            var evtType = Event.current.type;

            var segment = geometry.segment;
            var point1 = segment.point1;
            var point2 = segment.point2;
            var ghost1 = geometry.ghost1;
            var ghost2 = geometry.ghost2;

            // The center gizmo moves everything (segment endpoints and both ghosts) together, or rotates them about the segment midpoint via its grip.
            var pivot = segment.midPoint;
            var rotation = 0f;
            var editTransformation = context.centerEditTarget == PhysicsGeometryEditTarget.Transformation;

            if (CenterHandle(context, pivot, evtType, out var moveOffset, out var centerRotation, out hovered))
            {
                if (centerRotation != 0f)
                    rotation = centerRotation;
                else if (editTransformation)
                {
                    motion.changed = true;
                    motion.offset = moveOffset;
                }
                else
                {
                    point1 += moveOffset;
                    point2 += moveOffset;
                    ghost1 += moveOffset;
                    ghost2 += moveOffset;
                    changed = true;
                }
            }

            // Segment endpoint 1 (cube).
            if (PointHandle(context, point1, right, up, direction, context.handleIdleColor, Handles.CubeHandleCap, out var moveP1, out var hoverP1))
            {
                point1 += moveP1;
                changed = true;
            }

            // Segment endpoint 2 (cube).
            if (PointHandle(context, point2, right, up, direction, context.handleIdleColor, Handles.CubeHandleCap, out var moveP2, out var hoverP2))
            {
                point2 += moveP2;
                changed = true;
            }

            // Ghost vertex 1 (sphere, to distinguish from the real endpoints).
            if (PointHandle(context, ghost1, right, up, direction, context.handleIdleColor, Handles.SphereHandleCap, out var moveG1, out var hoverG1))
            {
                ghost1 += moveG1;
                changed = true;
            }

            // Ghost vertex 2 (sphere).
            if (PointHandle(context, ghost2, right, up, direction, context.handleIdleColor, Handles.SphereHandleCap, out var moveG2, out var hoverG2))
            {
                ghost2 += moveG2;
                changed = true;
            }

            // A whole-shape rotation turns about the segment midpoint, so it follows the same edit target as the move.
            if (rotation != 0f)
            {
                if (editTransformation)
                {
                    motion.changed = true;
                    motion.rotation = rotation;
                }
                else
                {
                    PhysicsMath.CosSin(rotation, out var cos, out var sin);
                    point1 = RotatePoint(point1, pivot, cos, sin);
                    point2 = RotatePoint(point2, pivot, cos, sin);
                    ghost1 = RotatePoint(ghost1, pivot, cos, sin);
                    ghost2 = RotatePoint(ghost2, pivot, cos, sin);
                    changed = true;
                }
            }

            // Any handle hovered (move-all, either endpoint, or either ghost) lights the whole shape.
            hovered = hovered || hoverP1 || hoverP2 || hoverG1 || hoverG2;

            if (changed)
            {
                geometry.segment = SegmentGeometry.Create(point1, point2);
                geometry.ghost1 = ghost1;
                geometry.ghost2 = ghost2;

                // Only the two segment endpoints carry a minimum distance (the ghosts are neighbour hints, not shape edges).
                // The caller's isValid check keeps a too-close pair out of the commit; draw it in the invalid color so the refusal is visible.
                if (!geometry.isValid)
                    DrawInvalidSegment(point1, point2, context);
            }

            return changed;
        }

        // Draw an attempted segment the engine cannot build from (its two points are too close), in the invalid color.
        // Mirrors the polygon's invalid-edit feedback: the attempt is drawn, never committed.
        private static void DrawInvalidSegment(Vector2 point1, Vector2 point2, in PhysicsSceneHandleContext context)
        {
            if (Event.current.type != EventType.Repaint)
                return;

            var a = context.ToScenePosition(point1);
            var b = context.ToScenePosition(point2);

            using (new Handles.DrawingScope(context.invalidEditColor))
            {
                Handles.DrawAAPolyLine(6f, a, b);
                Handles.DotHandleCap(0, a, Quaternion.identity, context.HandleSize(a) * 0.5f, EventType.Repaint);
                Handles.DotHandleCap(0, b, Quaternion.identity, context.HandleSize(b) * 0.5f, EventType.Repaint);
            }
        }

        /// <summary>
        /// Polygon handles: a per-vertex handle, a radius handle (rounded polygon), a floating edge grip riding the edge nearest the cursor (drag it to move that edge along its normal),
        /// and the centroid move/rotate gizmo shown while the reveal key (Shift) is held.
        /// The reveal key also arms delete: the vertex handles tint the delete color and clicking one removes it (while more than three remain).
        /// A move that makes the polygon concave or degenerate (fails <c>Validate()</c> or drops a vertex) is rejected and drawn in the delete color.
        /// Returns true if the geometry changed (and is valid).
        /// When the context asks for a Transformation edit the centroid move and the whole-polygon rotate report through <paramref name="motion"/> instead of moving the vertices.
        /// </summary>
        public static bool Polygon(ref PolygonGeometry geometry, in PhysicsSceneHandleContext context, out bool hovered, out PhysicsCenterMotion motion)
        {
            hovered = false;
            motion = default;
            var count = geometry.count;
            if (count < 3 || count > PhysicsConstants.MaxPolygonVertices)
                return false;

            var direction = context.HandleDirection;

            var evt = Event.current;
            var evtType = evt.type;

            // The reveal key arms delete on the vertex handles (delete needs a spare vertex) and hides the edge grip so the add-vertex handle can take the click.
            // Ctrl is excluded so it stays clear of Unity's snap modifier.
            var revealHeld = centerRevealArmed && !evt.control;
            var removeMode = revealHeld && count > 3;

            // Centroid: the pivot the center gizmo moves and rotates about.
            // Captured once before the loop; rotation about it leaves it invariant, so it is stable for the whole drag.
            var centroid = geometry.centroid;
            var editTransformation = context.centerEditTarget == PhysicsGeometryEditTarget.Transformation;

            // Release ends any hot drag.
            if (evtType == EventType.MouseUp)
                s_HotVertexActive = false;

            // Centroid move/rotate gizmo (reveal-key gated inside; the identity label stands in when hidden).
            // The frame's grip avoidance measures against this polygon's own edges, which have no hidden edge shapes to query.
            var centerContext = context;
            var polygonVertices = geometry.vertices;
            centerContext.outlineDistance = scene => Mathf.Sqrt(ClosestEdgeScan(k => polygonVertices[k], count, SceneToBodyLocal(centerContext, scene), closed: true, out _, out _, out _, out _));

            if (CenterHandle(centerContext, centroid, evtType, out var moveOffset, out var centerRotation, out var centroidHovered))
            {
                if (editTransformation)
                {
                    motion.changed = true;
                    motion.offset = moveOffset;
                    motion.rotation = centerRotation;
                }
                else if (centerRotation != 0f)
                {
                    // Rotate about the centroid: translate so R leaves the centroid fixed (t = c - R*c).
                    var rotate = PhysicsRotate.FromRadians(centerRotation);
                    var rotatedCentroid = new Vector2(
                        rotate.cos * centroid.x - rotate.sin * centroid.y,
                        rotate.sin * centroid.x + rotate.cos * centroid.y);
                    geometry = geometry.Transform(new PhysicsTransform(centroid - rotatedCentroid, rotate));

                    return true;
                }
                else
                {
                    geometry = geometry.Transform(new PhysicsTransform(moveOffset, PhysicsRotate.identity));

                    return true;
                }
            }

            hovered |= centroidHovered;

            // Local working copies (committed back to geometry only for accepted vertex/edge moves).
            var vertices = geometry.vertices;
            var normals = geometry.normals;
            var moved = false;

            for (int i = 0, j = count - 1; i < count; j = i++)
            {
                // Handle plane basis oriented to the edge (i-1 -> i).
                var axisUp = (Vector3)(vertices[i] - vertices[j]).normalized;
                var axisRight = new Vector3(axisUp.y, -axisUp.x, 0f);
                var right = context.TransformedVector(axisRight);
                var up = context.TransformedVector(axisUp);

                // Vertex handle (also the delete target in remove mode).
                {
                    var origin = context.ToScenePosition(vertices[i]);
                    var size = context.HandleSize(origin);
                    var controlId = GUIUtility.GetControlID(FocusType.Passive);

                    using (new Handles.DrawingScope(Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one)))
                    {
                        if (s_HotVertexActive && vertices[i] == s_HotVertex)
                            GUIUtility.hotControl = controlId;

                        EditorGUI.BeginChangeCheck();
                        var move = HoverSlider2D(context, controlId, Vector3.zero, direction, right, up, size, removeMode ? context.deleteColor : context.handleIdleColor, Handles.CubeHandleCap, hoverTint: !removeMode);
                        var dragged = EditorGUI.EndChangeCheck();

                        // An active vertex (hovered or being dragged) lights the whole shape (in move mode; delete handles carry their own color).
                        if (!removeMode)
                            hovered |= IsHandleActive(controlId);

                        // A plain drag moves the vertex; a delete-armed handle never drags (its click is the delete below).
                        if (dragged && !removeMode)
                        {
                            vertices[i] += context.body.rotation.InverseRotateVector(context.ToPlaneDelta(move));
                            s_HotVertexActive = true;
                            s_HotVertex = vertices[i];
                            moved = true;
                        }

                        // Click a vertex in remove mode to delete it.
                        if (removeMode && evtType == EventType.MouseDown && GUIUtility.hotControl == controlId)
                        {
                            geometry = PolygonGeometry.DeleteVertex(geometry, i).Validate();
                            return true;
                        }

                        if (context.ShowLabel(IsHandleActive(controlId)))
                            DrawLabel(context, LabelOffset(context, size), context.PointLabel(vertices[i]));
                    }
                }

                if (!removeMode)
                {
                    // Radius (rounded polygon): drawn once, off the first vertex.
                    if (i == 0)
                    {
                        var radiusPoint = Vector2.Lerp(vertices[i], vertices[j], 0.75f);
                        var origin = context.ToScenePosition(radiusPoint);
                        var size = context.HandleSize(origin);
                        using (new Handles.DrawingScope(Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one)))
                        {
                            var planeScale = context.PlaneScale;
                            EditorGUI.BeginChangeCheck();
                            var radiusId = GUIUtility.GetControlID(FocusType.Passive);
                            var newRadius = HoverSlider2D(context, radiusId, right * geometry.radius * planeScale, direction, right, up, size, context.handleIdleColor, Handles.SphereHandleCap);
                            if (EditorGUI.EndChangeCheck())
                            {
                                // Project onto the radial axis so off-axis cursor motion does not judder the radius.
                                geometry.radius = Mathf.Max(0f, Vector3.Dot(right, newRadius)) / planeScale;
                                return true;
                            }

                            hovered |= IsHandleActive(radiusId);

                            if (context.ShowLabel(IsHandleActive(radiusId)))
                                DrawLabel(context, right * geometry.radius + LabelOffset(context, size), context.RadiusLabel(geometry.radius));
                        }
                    }

                }
            }

            // The floating edge grip: one per polygon, riding the closest point on the edge nearest the cursor and dragging that edge along its outward normal.
            // At rest the polygon shows just its vertex handles; there is no rectangle per edge.
            // It hides while the reveal key is held, whatever the vertex count, so the add-vertex handle underneath is always clickable.
            if (!revealHeld)
            {
                // The radius grab sphere's scene position (drawn off the first vertex above): the grip yields near it exactly as it does near vertex handles.
                var radiusUp = (Vector3)(vertices[0] - vertices[count - 1]).normalized;
                var radiusRight = context.TransformedVector(new Vector3(radiusUp.y, -radiusUp.x, 0f));
                var radiusScene = context.ToScenePosition(Vector2.Lerp(vertices[0], vertices[count - 1], 0.75f)) + radiusRight * (geometry.radius * context.PlaneScale);

                if (EdgeGrip(context, k => vertices[k], count, closed: true, radiusScene, evtType, out var gripEdge, out var gripOffset, out var gripHovered))
                {
                    var gripJ = gripEdge == 0 ? count - 1 : gripEdge - 1;
                    vertices[gripEdge] += gripOffset;
                    vertices[gripJ] += gripOffset;
                    moved = true;
                }

                hovered |= gripHovered;
            }

            if (!moved)
                return false;

            // A vertex/edge move is only accepted if it stays a valid convex polygon with no lost vertices.
            // Otherwise draw the attempted shape in the delete color and discard it.
            geometry.vertices = vertices;
            var validated = geometry.Validate();
            if (validated.isValid && validated.count == count)
            {
                geometry = validated;
                return true;
            }

            DrawPolygonOutline(geometry, context, context.invalidEditColor, 3f);
            return false;
        }

        // Draws a closed outline through the polygon's vertices (invalid-edit feedback).
        private static void DrawPolygonOutline(PolygonGeometry geometry, in PhysicsSceneHandleContext context, Color color, float thickness)
        {
            var count = geometry.count;
            var points = new Vector3[count + 1];
            for (var i = 0; i < count; ++i)
                points[i] = context.ToScenePosition(geometry.vertices[i]);
            points[count] = points[0];

            using (new Handles.DrawingScope(color))
                Handles.DrawAAPolyLine(thickness, points);
        }
    }
}
