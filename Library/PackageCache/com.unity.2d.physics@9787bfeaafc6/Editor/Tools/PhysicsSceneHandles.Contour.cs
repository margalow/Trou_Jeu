using System.Collections.Generic;

using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Contour-group and path editing handles: per-vertex and dense handle sets, and outlines.
    internal static partial class PhysicsSceneHandles
    {
        // Recompute the active shape's visible handle subset: every vertex when at or under the cap, otherwise a contiguous cap-sized window.
        // This only ever runs for a selected contour (the caller loops selected layers only), so the window never goes empty: it centers on the
        // cursor when the tool's cursor overlap query over the invisible vertex shapes finds it nearby, or falls back to the start of the vertex
        // list otherwise, so a selected contour keeps its full (up to the cap) set of handles wherever the cursor is.
        // Recomputed while idle and frozen during a drag (see DenseActiveHandles) so the grabbed handle keeps its control id.
        private static void RecomputeActiveHandleIndices(List<Vector2> vertices, in PhysicsSceneHandleContext context, int cap, bool closed, int shapeIndex)
        {
            var count = vertices.Count;

            // At or under the cap, every vertex keeps its handle.
            if (count <= cap)
            {
                s_ActiveHandleWindowSource = default;
                s_ActiveHandleIndices.Clear();

                for (var i = 0; i < count; i++)
                    s_ActiveHandleIndices.Add(i);
                return;
            }

            var center = context.windowCenterVertex >= 0 && context.windowCenterVertex < count ? context.windowCenterVertex : 0;

            // Rebuild only when an input changed; an idle repaint with the cursor still reuses the window as-is.
            var source = new ActiveHandleWindowSource
            {
                body = context.body,
                shapeIndex = shapeIndex,
                count = count,
                cap = cap,
                selectedVertex = context.selectedVertex,
                centerVertex = center
            };
            if (source.Matches(s_ActiveHandleWindowSource))
                return;
            s_ActiveHandleWindowSource = source;

            s_ActiveHandleIndices.Clear();
            BuildActiveHandleWindow(count, cap, center, closed, s_ActiveHandleIndices);

            // The inspector-selected vertex always keeps its handle, even when it fell outside the fallback window, so the inspector's one-to-one scene handle cannot vanish with the subset.
            if (context.selectedVertex >= 0 && context.selectedVertex < count && !s_ActiveHandleIndices.Contains(context.selectedVertex))
                s_ActiveHandleIndices.Add(context.selectedVertex);
        }

        // Fill results with a cap-sized contiguous run of vertex indices centered on the given vertex.
        // A closed shape wraps the run past either end; an open one slides it inward so it never leaves the vertex range.
        // Internal for the editor tests, which pin the wrap and clamp behavior directly.
        internal static void BuildActiveHandleWindow(int count, int cap, int center, bool closed, List<int> results)
        {
            results.Clear();

            if (count <= 0 || cap <= 0)
                return;

            if (cap >= count)
            {
                for (var i = 0; i < count; i++)
                    results.Add(i);
                return;
            }

            var start = center - cap / 2;
            if (!closed)
                start = Mathf.Clamp(start, 0, count - cap);

            for (var s = 0; s < cap; s++)
                results.Add(closed ? (start + s + count) % count : start + s);
        }

        // Dense editing: draw move/delete handles for the active shape's visible subset instead of one handle per vertex.
        // The visible subset is the contiguous window centered on the vertex nearest the cursor (see RecomputeActiveHandleIndices).
        // Each is an independent move handle; a delete-armed (reveal key) click deletes its vertex (structural, committed at once).
        // The subset is frozen while a handle is held so the grabbed control id is stable.
        // The deferred commit (see HandleContour) keeps the drag itself cheap.
        // Returns whether a vertex moved; hovered accumulates whether any of the subset's handles is the hovered or held control.
        private static bool DenseActiveHandles(List<Vector2> vertices, in PhysicsSceneHandleContext context, Vector3 direction, Vector3 right, Vector3 up, EventType evtType, bool removeMode, bool closed, int shapeIndex, ref bool hovered, ref VertexEdit vertexEdit, out bool structureChanged)
        {
            structureChanged = false;

            var count = vertices.Count;
            if (count == 0)
                return false;

            // Recompute the visible subset only when idle.
            // Freeze it during a drag so the grabbed handle's control id does not shift as the cursor moves (which would break the drag).
            if (GUIUtility.hotControl == 0)
                RecomputeActiveHandleIndices(vertices, context, context.maxHandles > 0 ? context.maxHandles : DenseActiveHandleCap, closed, shapeIndex);

            var moved = false;
            for (var s = 0; s < s_ActiveHandleIndices.Count; s++)
            {
                var i = s_ActiveHandleIndices[s];
                if (i >= count)
                    continue;

                var origin = context.ToScenePosition(vertices[i]);
                var size = context.HandleSize(origin);
                var controlId = GUIUtility.GetControlID(FocusType.Passive);

                // The inspector-selected vertex draws larger, so it is clear which vertex an inspector tweak will change.
                if (i == context.selectedVertex)
                    size *= SelectedVertexSizeScale;

                using (new Handles.DrawingScope(Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one)))
                {
                    EditorGUI.BeginChangeCheck();
                    var move = HoverSlider2D(context, controlId, Vector3.zero, direction, right, up, size, removeMode ? context.deleteColor : context.handleIdleColor, Handles.CubeHandleCap, hoverTint: !removeMode);
                    var dragged = EditorGUI.EndChangeCheck();

                    hovered |= IsHandleActive(controlId);

                    // A delete-armed click removes this vertex; structural, so the caller commits at once.
                    if (removeMode && evtType == EventType.MouseDown && GUIUtility.hotControl == controlId)
                    {
                        vertices.RemoveAt(i);
                        structureChanged = true;
                        return true;
                    }

                    // A grab (not a delete) is reported for the caller to record as the inspector-selected vertex.
                    if (evtType == EventType.MouseDown && GUIUtility.hotControl == controlId)
                        grabbedVertex = i;

                    // A plain drag moves the vertex; a delete-armed handle never drags (its click is the delete above).
                    if (dragged && !removeMode)
                    {
                        vertices[i] += context.body.rotation.InverseRotateVector(context.ToPlaneDelta(move));
                        vertexEdit = new VertexEdit { vertex = i };
                        moved = true;
                    }

                    if (context.ShowLabel(IsHandleActive(controlId)))
                        DrawLabel(context, LabelOffset(context, size), context.PointLabel(vertices[i]));
                }
            }

            return moved;
        }

        /// <summary>
        /// Contour handles for one contour of a contour group: a per-vertex move
        /// handle, a floating edge grip riding the edge nearest the cursor (drag it to move that whole side in or out),
        /// the closed authored outline, and the centroid move/rotate gizmo shown while the reveal key (Shift)
        /// is held. The reveal key also arms delete: clicking a vertex removes it (only
        /// when <paramref name="allowRemove"/> and more than three vertices remain). While the reveal key is up
        /// the centroid instead shows a passive identity label (the contour's number and winding); the winding
        /// itself is flipped from the contour's inspector card. The supplied
        /// list is in body-local
        /// space and mutated in place; the caller transforms it back and commits. Returns true if the
        /// vertices changed; <paramref name="hovered"/> is true while any of this contour's handles is the
        /// hovered or held control, so the caller can highlight the shape the same way the primitive handle
        /// methods report it; <paramref name="structureChanged"/> is true when a vertex was
        /// removed (the caller should commit and re-run next frame).
        /// <para>
        /// When <paramref name="dense"/> is set the per-vertex handles are replaced by the bounded
        /// dense-active-contour handle set, and only the <paramref name="active"/> contour shows
        /// handles at all (every other contour is outline-only).
        /// </para>
        /// <para>
        /// When the context asks for a Transformation edit the centroid move and the whole-contour rotate report through
        /// <paramref name="motion"/> instead of moving the vertices, for the caller to fold into that contour's own placement.
        /// </para>
        /// </summary>
        /// <remarks>
        /// See <see cref="ContourGroupGeometry"/>, <see cref="ContourGeometry.transformation"/>, and <see cref="DenseActiveHandles"/>.
        /// </remarks>
        public static bool Contour(List<Vector2> vertices, in PhysicsSceneHandleContext context, bool allowRemove, int index, bool dense, bool active, out bool hovered, out VertexEdit vertexEdit, out bool structureChanged, out PhysicsCenterMotion motion)
        {
            hovered = false;
            vertexEdit = VertexEdit.None;
            structureChanged = false;
            motion = default;

            var count = vertices.Count;
            var direction = context.HandleDirection;
            var right = context.TransformedVector(Vector3.right);
            var up = context.TransformedVector(Vector3.up);

            var evt = Event.current;
            var evtType = evt.type;

            // The reveal key arms delete on the vertex handles (delete needs a spare vertex) and hides the edge grip so the add-vertex handle can take the click.
            // Ctrl is excluded so it stays clear of Unity's snap modifier.
            var revealHeld = centerRevealArmed && !evt.control;
            var removeMode = revealHeld && allowRemove && count > 3;

            // Contour centroid: the pivot the center gizmo moves and rotates about.
            // Rotation about the centroid leaves it invariant, so it is stable for the whole drag.
            // The tool supplies the cached value while idle; a live drag computes it from the mutating copy.
            var centroid = context.cachedCentroid ?? ComputeCentroid(vertices);

            // Show the authored closed outline while editing, from the cached transformed points when the tool supplies them.
            if (context.outlinePoints != null)
                DrawOutlinePoints(context.outlinePoints, context.handleIdleColor, 2f);
            else
                DrawContourOutline(vertices, context, context.handleIdleColor, 2f);

            var moved = false;

            // Dense contours: only the active contour (nearest the cursor or being dragged) shows handles, for a bounded subset.
            // Every other contour is outline-only, so cost does not scale with the total vertex count.
            if (dense)
            {
                if (active)
                    moved |= DenseActiveHandles(vertices, context, direction, right, up, evtType, removeMode, closed: true, shapeIndex: index, ref hovered, ref vertexEdit, out structureChanged);
            }
            else
                for (var i = 0; i < count; i++)
                {
                    // Cull the per-vertex handle work to the scene view: a dense contour (thousands of vertices) otherwise
                    // runs a Slider2D per vertex every repaint regardless of zoom, which is the dominant cost.
                    // Control ids are still reserved for every vertex so the id layout stays stable across frames;
                    // only the Slider2D draw/interaction is skipped for off-screen vertices.
                    var vertexScene = context.ToScenePosition(vertices[i]);
                    var visible = IsWithinView(vertexScene);

                    // Vertex handle (also the delete target in remove mode).
                    var size = context.HandleSize(vertexScene);
                    var controlId = GUIUtility.GetControlID(FocusType.Passive);

                    // The inspector-selected vertex draws larger, so it is clear which vertex an inspector tweak will change.
                    if (i == context.selectedVertex)
                        size *= SelectedVertexSizeScale;

                    // Draw/interact only when on-screen.
                    if (visible)
                    {
                        using (new Handles.DrawingScope(Matrix4x4.TRS(vertexScene, Quaternion.identity, Vector3.one)))
                        {
                            EditorGUI.BeginChangeCheck();
                            var move = HoverSlider2D(context, controlId, Vector3.zero, direction, right, up, size, removeMode ? context.deleteColor : context.handleIdleColor, Handles.CubeHandleCap, hoverTint: !removeMode);
                            var dragged = EditorGUI.EndChangeCheck();

                            hovered |= IsHandleActive(controlId);

                            // A plain drag moves the vertex; a delete-armed handle never drags (its click is the delete below).
                            if (dragged && !removeMode)
                            {
                                vertices[i] += context.body.rotation.InverseRotateVector(context.ToPlaneDelta(move));
                                vertexEdit = new VertexEdit { vertex = i };
                                moved = true;
                            }

                            if (removeMode && evtType == EventType.MouseDown && GUIUtility.hotControl == controlId)
                            {
                                vertices.RemoveAt(i);
                                structureChanged = true;
                                return true;
                            }

                            // A grab (not a delete) is reported for the caller to record as the inspector-selected vertex.
                            if (evtType == EventType.MouseDown && GUIUtility.hotControl == controlId)
                                grabbedVertex = i;

                            if (context.ShowLabel(IsHandleActive(controlId)))
                                DrawLabel(context, LabelOffset(context, size), context.PointLabel(vertices[i]));
                        }
                    }
                }

            // The floating edge grip: rides the closest point on the edge nearest the cursor and drags that whole side in or out; there is no rectangle per edge.
            // Dense contours get it too (on the active contour), where per-edge handles were never affordable.
            // It hides while the reveal key is held, whatever the vertex count, so the add-vertex handle underneath is always clickable.
            if (!revealHeld && count >= 2 && (!dense || active))
            {
                if (EdgeGrip(context, k => vertices[k], count, closed: true, avoidScenePoint: null, evtType, out var gripEdge, out var gripOffset, out var gripHovered))
                {
                    var gripJ = gripEdge == 0 ? count - 1 : gripEdge - 1;
                    vertices[gripEdge] += gripOffset;
                    vertices[gripJ] += gripOffset;
                    vertexEdit = new VertexEdit { vertex = gripEdge, pair = true };
                    moved = true;
                }

                hovered |= gripHovered;
            }

            // Centroid move/rotate gizmo (reveal-key gated inside; the identity label stands in when hidden).
            // In dense mode only the active contour gets the centroid gizmo so non-active contours stay outline-only.
            if (count > 0 && (!dense || active))
            {
                // The passive identity label carries the contour's number only, matching the composite layer label; winding already reads from the contour's color.
                var centerContext = context;
                // Display indices are 1-based, matching the inspector's contour cards.
                centerContext.centerLabelPrefix = $"#{index + 1}";
                if (CenterHandle(centerContext, centroid, evtType, out var moveOffset, out var rotation, out var centroidHovered))
                {
                    if (context.centerEditTarget == PhysicsGeometryEditTarget.Transformation)
                    {
                        // The vertices stay as authored; the caller folds this into the contour's own placement.
                        motion.changed = true;
                        motion.offset = moveOffset;
                        motion.rotation = rotation;
                    }
                    else
                    {
                        if (rotation != 0f)
                        {
                            PhysicsMath.CosSin(rotation, out var cos, out var sin);
                            for (var i = 0; i < count; i++)
                                vertices[i] = RotatePoint(vertices[i], centroid, cos, sin);
                        }
                        else
                        {
                            for (var i = 0; i < count; i++)
                                vertices[i] += moveOffset;
                        }

                        vertexEdit = new VertexEdit { vertex = -1, rigid = true };
                        moved = true;
                    }
                }

                hovered |= centroidHovered;
            }

            return moved;
        }

        /// <summary>
        /// Handles for editing an open path (a polyline): a per-vertex move handle, a floating edge grip riding the interior edge nearest the cursor, and the open authored outline.
        /// There is no centroid move/rotate gizmo: a path's placement is edited through its Transformation in the inspector, which is where its own rotation and offset are stored.
        /// The reveal key (Shift) arms delete: clicking a vertex removes it (only when <paramref name="allowRemove"/> and more than two remain).
        /// The winding (which side collides) is flipped from the inspector's badge; the drawn segments already show their collision normals, so the chosen side stays visible here.
        /// The supplied list is in body-local space and mutated in place; the caller transforms it back and commits.
        /// Past the Max Handles cap the per-vertex handles are replaced by the bounded dense-active handle window, the same subset a dense contour shows.
        /// </summary>
        /// <param name="vertices">The path vertices in body-local space, mutated in place by move/remove edits.</param>
        /// <param name="context">The scene-handle drawing context.</param>
        /// <param name="allowRemove">Whether a vertex may be removed (the caller keeps at least two).</param>
        /// <param name="hovered">True while any of this path's handles is the hovered or held control, so the caller can highlight the shape the same way the primitive handle methods report it.</param>
        /// <param name="vertexEdit">What this event changed, so the caller can validate and patch shapes incrementally.</param>
        /// <param name="structureChanged">True when a vertex was removed (the caller should commit and re-run next frame).</param>
        /// <returns>True when the vertices changed.</returns>
        public static bool Path(List<Vector2> vertices, in PhysicsSceneHandleContext context, bool allowRemove, out bool hovered, out VertexEdit vertexEdit, out bool structureChanged)
        {
            hovered = false;
            vertexEdit = VertexEdit.None;
            structureChanged = false;

            var count = vertices.Count;
            var direction = context.HandleDirection;
            var right = context.TransformedVector(Vector3.right);
            var up = context.TransformedVector(Vector3.up);

            var evt = Event.current;
            var evtType = evt.type;

            // The reveal key arms delete on the vertex handles (delete needs a spare vertex) and hides the edge grip so the add-vertex handle can take the click.
            // Ctrl is excluded so it stays clear of Unity's snap modifier.
            var revealHeld = centerRevealArmed && !evt.control;
            var removeMode = revealHeld && allowRemove && count > 2;

            // The authored open outline (no closing edge back to the first vertex), from the cached transformed points when the tool supplies them.
            if (context.outlinePoints != null)
                DrawOutlinePoints(context.outlinePoints, context.handleIdleColor, 2f);
            else
                DrawPathOutline(vertices, context, context.handleIdleColor, 2f);

            var moved = false;

            // Past the cap ("Max Handles"), per-vertex handles are replaced by the bounded cursor-local window, so cost never scales with the vertex count.
            if (count > (context.maxHandles > 0 ? context.maxHandles : DenseActiveHandleCap))
                moved |= DenseActiveHandles(vertices, context, direction, right, up, evtType, removeMode, closed: false, shapeIndex: 0, ref hovered, ref vertexEdit, out structureChanged);
            else
                for (var i = 0; i < count; i++)
                {
                    var vertexScene = context.ToScenePosition(vertices[i]);
                    var visible = IsWithinView(vertexScene);

                    // Vertex move handle (also the delete target in remove mode).
                    // The control id is reserved for every vertex so the id layout stays stable across frames; only the draw/interact is culled to on-screen vertices.
                    var controlId = GUIUtility.GetControlID(FocusType.Passive);
                    if (visible)
                    {
                        var size = context.HandleSize(vertexScene);

                        // The inspector-selected vertex draws larger, so it is clear which vertex an inspector tweak will change.
                        if (i == context.selectedVertex)
                            size *= SelectedVertexSizeScale;

                        using (new Handles.DrawingScope(Matrix4x4.TRS(vertexScene, Quaternion.identity, Vector3.one)))
                        {
                            EditorGUI.BeginChangeCheck();
                            var move = HoverSlider2D(context, controlId, Vector3.zero, direction, right, up, size, removeMode ? context.deleteColor : context.handleIdleColor, Handles.CubeHandleCap, hoverTint: !removeMode);
                            var dragged = EditorGUI.EndChangeCheck();

                            hovered |= IsHandleActive(controlId);

                            if (removeMode && evtType == EventType.MouseDown && GUIUtility.hotControl == controlId)
                            {
                                vertices.RemoveAt(i);
                                structureChanged = true;
                                return true;
                            }

                            // A grab (not a delete) is reported for the caller to record as the inspector-selected vertex.
                            if (evtType == EventType.MouseDown && GUIUtility.hotControl == controlId)
                                grabbedVertex = i;

                            // A plain drag moves the vertex; a delete-armed handle never drags (its click is the delete above).
                            if (dragged && !removeMode)
                            {
                                vertices[i] += context.body.rotation.InverseRotateVector(context.ToPlaneDelta(move));
                                vertexEdit = new VertexEdit { vertex = i };
                                moved = true;
                            }

                            if (context.ShowLabel(IsHandleActive(controlId)))
                                DrawLabel(context, LabelOffset(context, size), context.PointLabel(vertices[i]));
                        }
                    }
                }

            // The floating edge grip: rides the closest point on the interior edge nearest the cursor and drags that whole side in or out; there is no rectangle per edge.
            // It hides while the reveal key is held, whatever the vertex count, so the add-vertex handle underneath is always clickable.
            if (!revealHeld && count >= 2)
            {
                if (EdgeGrip(context, k => vertices[k], count, closed: false, avoidScenePoint: null, evtType, out var gripEdge, out var gripOffset, out var gripHovered))
                {
                    vertices[gripEdge] += gripOffset;
                    vertices[gripEdge - 1] += gripOffset;
                    vertexEdit = new VertexEdit { vertex = gripEdge, pair = true };
                    moved = true;
                }

                hovered |= gripHovered;
            }

            return moved;
        }

        // Draw a cached scene-space outline: the points are already transformed (and, for a closed contour, already wrapped).
        private static void DrawOutlinePoints(Vector3[] points, Color color, float thickness)
        {
            if (points.Length < 2)
                return;

            using (new Handles.DrawingScope(color))
                Handles.DrawAAPolyLine(thickness, points);
        }

        // The arithmetic mean of the body-local vertices: the pivot the center gizmo moves and rotates about.
        private static Vector2 ComputeCentroid(List<Vector2> vertices)
        {
            var count = vertices.Count;
            if (count == 0)
                return Vector2.zero;

            var centroid = Vector2.zero;
            for (var c = 0; c < count; c++)
                centroid += vertices[c];

            return centroid / count;
        }

        /// <summary>
        /// Draws an open outline through a path's body-local vertices, in the given color and thickness.
        /// Unlike the closed-contour outline draw, this does not close the loop back to the first vertex.
        /// </summary>
        /// <remarks>
        /// See <see cref="DrawContourOutline"/>.
        /// </remarks>
        public static void DrawPathOutline(List<Vector2> vertices, in PhysicsSceneHandleContext context, Color color, float thickness)
        {
            var count = vertices.Count;
            if (count < 2)
                return;

            var points = new Vector3[count];
            for (var i = 0; i < count; i++)
                points[i] = context.ToScenePosition(vertices[i]);

            using (new Handles.DrawingScope(color))
                Handles.DrawAAPolyLine(thickness, points);
        }

        /// <summary>
        /// Draws a closed outline through a contour's body-local vertices, in the given color and thickness.
        /// </summary>
        public static void DrawContourOutline(List<Vector2> vertices, in PhysicsSceneHandleContext context, Color color, float thickness)
        {
            var count = vertices.Count;
            if (count < 2)
                return;

            var points = new Vector3[count + 1];
            for (var i = 0; i < count; i++)
                points[i] = context.ToScenePosition(vertices[i]);
            points[count] = points[0];

            using (new Handles.DrawingScope(color))
                Handles.DrawAAPolyLine(thickness, points);
        }

        // Draws an edge handle as the vertex cube stretched into a rectangle along the edge.
        // Reusing CubeHandleCap makes the edge grip render identically to the vertex handles (solid, drawn on top, same idle/hover color), while the non-uniform scale gives it an edge-aligned rectangular shape.
        // The edge axes are handed off via the statics s_EdgeAlong / s_EdgeAcross, set immediately before the slider call, because a Handles.CapFunction takes no extra arguments.
        private static void EdgeRectangleCap(int controlId, Vector3 position, Quaternion rotation, float size, EventType eventType)
        {
            var along = s_EdgeAlong.normalized;
            var across = s_EdgeAcross.normalized;
            var normal = Vector3.Cross(along, across).normalized;

            // A basis that maps the unit cube's X to the (stretched) edge direction and Y across it, so the cube becomes an edge-aligned rectangle.
            var basis = new Matrix4x4();
            basis.SetColumn(0, along * EdgeCapAlongScale);
            basis.SetColumn(1, across * EdgeCapAcrossScale);
            basis.SetColumn(2, normal);
            basis.SetColumn(3, new Vector4(position.x, position.y, position.z, 1f));

            using (new Handles.DrawingScope(Handles.matrix * basis))
                Handles.CubeHandleCap(controlId, Vector3.zero, Quaternion.identity, size, eventType);
        }
    }
}
