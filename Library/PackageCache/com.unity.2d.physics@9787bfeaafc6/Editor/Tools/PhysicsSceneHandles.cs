using System;
using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    /// <summary>
    /// Reusable scene-view editing handles for the physics components.
    /// One method per geometry type (circle, capsule, segment, polygon, contour) plus constraint handles (anchor frame, distance).
    /// Each method draws the handles for one element in world space and reports what the user changed.
    /// Methods are component-agnostic: custom components can reuse them from their own <c>EditorTool</c>.
    /// The caller owns reading the current value, checking <c>isValid</c>, converting back to local space via <c>InverseTransform</c>, and persisting it.
    /// </summary>
    internal static partial class PhysicsSceneHandles
    {
        // The reveal key for the editing gizmos: holding Shift (or Cmd) shows each center's move/rotate frame and arms vertex delete.
        // Read straight from the current event rather than registered as a keyboard shortcut, so it needs no key of its own and cannot shadow one of Unity's tool keys.
        // Ctrl is not excluded here, so Unity's Ctrl grid snap still works while dragging a revealed gizmo.
        internal static bool centerRevealArmed
        {
            get
            {
                var evt = Event.current;
                return evt != null && (evt.shift || evt.command);
            }
        }

        // The vertex index a MouseDown grabbed during the current Contour/Path call, or negative for none.
        // The caller resets it before the call and reads it after, recording the grab as the inspector-selected vertex so the inspector row follows the scene.
        internal static int grabbedVertex
        {
            get => s_GrabbedVertex;
            set => s_GrabbedVertex = value;
        }

        // Whether a handle should read as active: either the pointer is over it (the nearest control), or it is the control currently being dragged (the hot control).
        // Holding the active state for the whole drag, not just while the pointer stays over the handle, stops the shape and handle color flickering as the pointer drifts on and off during a drag.
        private static bool IsHandleActive(int controlId) => HandleUtility.nearestControl == controlId || GUIUtility.hotControl == controlId;

        // Draws a Slider2D with hover feedback: when its control is active (hovered or being dragged), the cap is tinted the context handle-hover color and enlarged.
        // Pass hoverTint false to keep the given color on hover (still enlarging): a delete-armed handle stays its delete color, since the hover tint reads as an ordinary move in tight spaces.
        // The caller reserves the controlId (so it can also hit-test or re-grab it) and brackets the call with EditorGUI.BeginChangeCheck/EndChangeCheck.
        // Snap is the editor's move snap, matching the previous direct Slider2D calls.
        private static Vector3 HoverSlider2D(in PhysicsSceneHandleContext context, int controlId, Vector3 basePosition, Vector3 normal, Vector3 right, Vector3 up, float size, Color normalColor, Handles.CapFunction cap, bool hoverTint = true)
        {
            var hovered = IsHandleActive(controlId);
            Handles.color = hovered && hoverTint ? context.handleHoverColor : normalColor;
            return Handles.Slider2D(controlId, basePosition, normal, right, up, size * (hovered ? HoverSizeScale : 1f), cap, EditorSnapSettings.move);
        }

        // Whether a scene-space point is within the current scene-view camera frustum (plus a margin).
        // Used to skip the per-vertex handle work for off-screen vertices on dense contours, so cost scales with what is visible, not the total vertex count.
        // The caller must still reserve the same control ids whether or not a vertex is culled, so the id layout stays stable across frames.
        // Only the Slider2D draw/interaction is skipped for off-screen vertices.
        // Returns true (no culling) when there is no current camera, so non-scene-view contexts are unaffected.
        private static bool IsWithinView(Vector3 scenePosition)
        {
            var camera = Camera.current;
            if (camera == null)
                return true;

            var viewport = camera.WorldToViewportPoint(scenePosition);
            return viewport.z > 0f &&
                   viewport.x >= -ViewCullMargin && viewport.x <= 1f + ViewCullMargin &&
                   viewport.y >= -ViewCullMargin && viewport.y <= 1f + ViewCullMargin;
        }

        // Draws a coordinate/value label at a local offset within the current Handles drawing scope.
        private static void DrawLabel(in PhysicsSceneHandleContext context, Vector3 offset, string text)
            => Handles.Label(offset, text, LabelStyle(context));

        // The unit direction a handle's label is offset along: the view's up, so the label sits above the handle on screen at any body rotation or camera roll.
        // Pass above=false to place below instead (e.g. anchor B, so coincident A/B labels do not stack).
        // Falls back to the plane's up when no camera is rendering (a non-scene-view context).
        internal static Vector3 LabelUp(in PhysicsSceneHandleContext context, bool above = true)
        {
            var up = Camera.current != null ? Camera.current.transform.up : context.TransformedVector(Vector3.up);
            return above ? up : -up;
        }

        // The standard label offset from a handle of the given size: the screen-space up, far enough out that the label's plate clears the handle at its hover size.
        internal static Vector3 LabelOffset(in PhysicsSceneHandleContext context, float size, bool above = true) =>
            LabelUp(context, above) * (size * LabelOffsetScale);

        // The style every scene label is drawn with, rebuilt only when the label colors change.
        // The background is a single-pixel texture stretched behind the text, so a label stays readable over whatever it sits on.
        // A fully transparent background color leaves the texture off entirely, which also removes the padding so an unbacked label sits exactly where it used to.
        internal static GUIStyle LabelStyle(in PhysicsSceneHandleContext context)
        {
            s_LabelStyle ??= new GUIStyle(EditorStyles.label);
            s_LabelStyle.normal.textColor = context.labelColor;

            var background = context.labelBackgroundColor;
            if (background.a <= 0f)
            {
                s_LabelStyle.normal.background = null;
                s_LabelStyle.padding = new RectOffset();
                s_LabelStyle.alignment = TextAnchor.UpperLeft;
                return s_LabelStyle;
            }

            if (s_LabelBackground == null || s_LabelBackgroundColor != background)
            {
                // HideAndDontSave: this texture belongs to the editor drawing code, not to a scene or an asset, so it must not be saved or unloaded with one.
                s_LabelBackground ??= new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                s_LabelBackground.SetPixel(0, 0, background);
                s_LabelBackground.Apply();
                s_LabelBackgroundColor = background;
            }

            s_LabelStyle.normal.background = s_LabelBackground;
            s_LabelStyle.padding = new RectOffset(4, 4, 1, 1);

            // Handles.Label sizes the plate to the widest label it has drawn, so a short one would otherwise sit against the left edge of it.
            s_LabelStyle.alignment = TextAnchor.MiddleCenter;
            return s_LabelStyle;
        }

        // The shared "move all" center gizmo: the same frame element the pose and anchor tools use, shown only while the reveal key is held.
        // The cube translates the geometry (moveOffset, body-local); the grip on the angle line rotates it about the center (rotation, radians, body-local, always reported as a delta).
        // A Transformation edit target has a stored angle, so the grip rests at it and shows it, like an anchor; a Geometry target has none, so its gesture is relative and resets when the drag ends.
        // Without the reveal key nothing draws except the caller's identity label (centerLabelPrefix) where the center sits, so a selected layer stays identifiable at rest.
        // A drag survives the reveal key being released: the gizmo stays until the mouse is released.
        // Exactly one of moveOffset / rotation is non-zero on any given frame.
        // Pass evtType captured before any handle ran this frame; allowRotation false (a circle, which has no orientation) shows just the move cube.
        // Returns true when the gizmo was dragged this frame; hovered is set while either of its handles is hovered or held.
        private static bool CenterHandle(in PhysicsSceneHandleContext context, Vector2 center, EventType evtType, out Vector2 moveOffset, out float rotation, out bool hovered, bool allowRotation = true)
        {
            moveOffset = Vector2.zero;
            rotation = 0f;
            hovered = false;

            // A stable identity for this center across frames (the control-id sequence is deterministic per GUI pass), owning the drag and swept-angle state.
            var gizmoId = GUIUtility.GetControlID(CenterGizmoHint, FocusType.Passive);

            // While this gizmo owns a ROTATION drag its anchor stays at the drag-start value: the write moves the shape, and an anchor riding the moving shape would feed back into the angle being measured about it.
            // A move drag keeps the live anchor: its slider must redraw at the moving position or each frame re-reports the whole cursor distance and the position runs away.
            // The anchor is display and measurement only; it never affects what a drag writes.
            if (s_CenterDragOwnerId == gizmoId && s_CenterFrozenActive)
                center = s_CenterFrozenCenter;

            if (!centerRevealArmed && s_CenterDragOwnerId != gizmoId)
            {
                // Reserve the hidden gizmo's control ids so the id layout is identical whether it shows or not; a reveal mid-drag then never shifts another handle's id.
                GUIUtility.GetControlID(FocusType.Passive);
                if (allowRotation)
                    GUIUtility.GetControlID(FocusType.Passive);

                DrawCenterIdentityLabel(context, center);
                return false;
            }

            var changed = false;
            if (allowRotation)
            {
                var bodyDegrees = context.body.rotation.degrees;
                var editTransformation = context.centerEditTarget == PhysicsGeometryEditTarget.Transformation;

                // A Transformation edit shows the stored angle absolutely, the way an anchor does: the zero reference is the transformation's base frame and the grip rests at the authored rotation.
                // A Geometry edit has no stored angle, so the gesture is relative: zero is the body's right and the grip rides the amount swept, resetting when the drag ends.
                float zeroDegrees;
                float currentDegrees;
                float shownDegrees;
                if (editTransformation)
                {
                    var baseMatrix = context.transformationBaseMatrix;
                    zeroDegrees = bodyDegrees + PhysicsMath.ToDegrees(PhysicsMath.Atan2(baseMatrix.m10, baseMatrix.m00));
                    currentDegrees = zeroDegrees + context.transformationDegrees;
                    shownDegrees = context.labelSpace == PhysicsSceneLabelSpace.World ? currentDegrees : context.transformationDegrees;
                }
                else
                {
                    var sweptDegrees = s_CenterSweptOwnerId == gizmoId ? s_CenterSweptDegrees : 0f;
                    zeroDegrees = bodyDegrees;
                    currentDegrees = bodyDegrees + sweptDegrees;
                    shownDegrees = sweptDegrees;
                }

                changed = FrameElement(context, center, zeroDegrees, currentDegrees, shownDegrees, context.centerColor, evtType,
                    out var planeMoveDelta, out var newPlaneDegrees, out var rotated, out var moveInteracted, out var angleInteracted);
                hovered = moveInteracted || angleInteracted;

                if (rotated)
                {
                    var deltaDegrees = Mathf.DeltaAngle(currentDegrees, newPlaneDegrees);
                    rotation = PhysicsMath.ToRadians(deltaDegrees);

                    if (!editTransformation)
                    {
                        s_CenterSweptOwnerId = gizmoId;
                        s_CenterSweptDegrees = currentDegrees - bodyDegrees + deltaDegrees;
                    }
                }
                else if (changed)
                {
                    moveOffset = context.body.rotation.InverseRotateVector(planeMoveDelta);
                }

                // The cube's own label: the center's coordinates, shown the way the pose and anchor frames show theirs.
                if (context.ShowLabel(moveInteracted))
                {
                    var origin = context.ToScenePosition(center);
                    var size = context.HandleSize(origin);

                    using (new Handles.DrawingScope(Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one)))
                        DrawLabel(context, LabelOffset(context, size), context.PointLabel(center));
                }
            }
            else
            {
                var origin = context.ToScenePosition(center);
                var size = context.HandleSize(origin);
                var controlId = GUIUtility.GetControlID(FocusType.Passive);
                hovered = IsHandleActive(controlId);

                using (new Handles.DrawingScope(Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one)))
                {
                    EditorGUI.BeginChangeCheck();
                    var move = HoverSlider2D(context, controlId, Vector3.zero, context.HandleDirection, context.TransformedVector(Vector3.right), context.TransformedVector(Vector3.up), size, context.centerColor, Handles.CubeHandleCap);
                    if (EditorGUI.EndChangeCheck())
                    {
                        moveOffset = context.body.rotation.InverseRotateVector(context.ToPlaneDelta(move));
                        changed = true;
                    }

                    if (context.ShowLabel(hovered))
                        DrawLabel(context, LabelOffset(context, size), context.PointLabel(center));
                }
            }

            // An actual drag claims the gizmo, keeping it visible if the reveal key lifts mid-gesture; the claim and the swept angle clear once nothing is hot.
            // A rotation drag's first claiming frame captures the anchor, which was computed from the pre-edit geometry, so the whole drag measures against where the shape started.
            if (changed && GUIUtility.hotControl != 0)
            {
                if (s_CenterDragOwnerId != gizmoId)
                {
                    s_CenterFrozenActive = rotation != 0f;
                    s_CenterFrozenCenter = center;
                }

                s_CenterDragOwnerId = gizmoId;
            }
            else if (GUIUtility.hotControl == 0)
            {
                if (s_CenterDragOwnerId == gizmoId)
                    s_CenterDragOwnerId = 0;

                if (s_CenterSweptOwnerId == gizmoId)
                {
                    s_CenterSweptOwnerId = 0;
                    s_CenterSweptDegrees = 0f;
                }
            }

            return changed;
        }

        // The passive identity label shown where the hidden center sits while the reveal key is up: the layer's number (and winding) for a composite layer or a contour.
        // It stands in for the center handle at rest, so a selected layer stays identifiable without the gizmo's visual weight; a shape with no layer identity (an empty prefix) shows nothing.
        private static void DrawCenterIdentityLabel(in PhysicsSceneHandleContext context, Vector2 center)
        {
            if (string.IsNullOrEmpty(context.centerLabelPrefix) || Event.current.type != EventType.Repaint)
                return;

            var origin = context.ToScenePosition(center);

            using (new Handles.DrawingScope(Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one)))
                DrawLabel(context, Vector3.zero, context.centerLabelPrefix);
        }

        // The floating edge grip: one per shape, riding the closest point on the edge nearest the cursor and dragging that edge in or out along its normal.
        // It materializes only within the floating-handle range (shared with the add-vertex handle) and hides over the endpoints, so at rest a shape shows just its vertex handles.
        // While dragged it locks to its grabbed spot: the edge is re-found by its (moving) endpoint values, so a polygon Validate() reorder cannot lose it,
        // and the position along the edge is held so the grip never slides sideways as the cursor moves diagonally.
        // The grip always sits on the sharp authored edge; a rounded polygon draws those edges while editing, so the grip rides a visible line, not the inflated surface.
        // Reports the winning edge's end-vertex index and the body-local offset to apply to both of its endpoints; the caller owns applying it.
        // Pass evtType captured before any handle ran this frame.
        // Returns true when dragged this frame; edgeIndex is -1 whenever the grip is not showing.
        private static bool EdgeGrip(in PhysicsSceneHandleContext context, Func<int, Vector2> vertexAt, int count,
            bool closed, Vector3? avoidScenePoint, EventType evtType,
            out int edgeIndex, out Vector2 moveOffset, out bool hovered)
        {
            moveOffset = Vector2.zero;
            edgeIndex = -1;
            hovered = false;

            // The control id is reserved before any early return so the id layout stays identical whether the grip shows or not.
            var controlId = GUIUtility.GetControlID(FocusType.Passive);

            if (count < 2)
                return false;

            if (evtType == EventType.MouseUp)
                s_EdgeGripActive = false;

            // A shape small enough for a polygon scans its own edges (a polygon's vertices can also reorder under Validate(), which only the scan re-finds).
            // Anything larger has edge shapes in the edit world, so the winning edge arrives pre-resolved on the context from the tool's cursor query.
            var scanLocally = count <= PhysicsConstants.MaxPolygonVertices;

            var edgeT = 0.5f;
            if (s_EdgeGripActive)
            {
                // Mid-drag: the grip's own control is the hot one (one grip id per shape, stable across frames), so every other shape's grip stays hidden.
                if (GUIUtility.hotControl != controlId)
                    return false;

                if (scanLocally)
                {
                    // Re-find the grabbed edge by its stored endpoint values: the nearest midpoint covers a polygon Validate() reorder,
                    // and a rejected commit (where the vertices reverted while the lock kept the attempted values) still lands on the same edge.
                    var targetMid = (s_EdgeGripVertex1 + s_EdgeGripVertex2) * 0.5f;
                    var bestSqr = float.MaxValue;

                    for (var i = closed ? 0 : 1; i < count; i++)
                    {
                        var j = i == 0 ? count - 1 : i - 1;
                        var midSqr = ((vertexAt(i) + vertexAt(j)) * 0.5f - targetMid).sqrMagnitude;
                        if (midSqr >= bestSqr)
                            continue;

                        bestSqr = midSqr;
                        edgeIndex = i;
                    }
                }
                else
                {
                    // A large shape never reorders mid-drag (structural edits end the drag), so the grabbed edge index stays valid as-is.
                    edgeIndex = s_EdgeGripIndex >= (closed ? 0 : 1) && s_EdgeGripIndex < count ? s_EdgeGripIndex : -1;
                }

                if (edgeIndex < 0)
                    return false;

                edgeT = s_EdgeGripT;
            }
            else
            {
                // Another control's drag hides the grip; a press on the grip itself (hot but not yet locked) keeps it under the cursor.
                if (GUIUtility.hotControl != 0 && GUIUtility.hotControl != controlId)
                    return false;

                if (!TryGetCursorForGrip(context, out var cursorLocal, out var range))
                    return false;

                Vector2 closestPoint;
                Vector2 start;
                Vector2 end;
                float distanceSqr;

                if (scanLocally)
                {
                    distanceSqr = ClosestEdgeScan(vertexAt, count, cursorLocal, closed, out edgeIndex, out closestPoint, out start, out end);
                }
                else
                {
                    // The query's winner projects exactly onto its one edge; no other edge is ever touched.
                    edgeIndex = context.gripEdgeVertex;
                    if (edgeIndex < (closed ? 0 : 1) || edgeIndex >= count)
                    {
                        edgeIndex = -1;
                        return false;
                    }

                    start = vertexAt(edgeIndex == 0 ? count - 1 : edgeIndex - 1);
                    end = vertexAt(edgeIndex);

                    var edge = end - start;
                    var lengthSqr = edge.sqrMagnitude;
                    if (lengthSqr < 1e-12f)
                    {
                        edgeIndex = -1;
                        return false;
                    }

                    var t = Mathf.Clamp01(Vector2.Dot(cursorLocal - start, edge) / lengthSqr);
                    closestPoint = start + edge * t;
                    distanceSqr = (cursorLocal - closestPoint).sqrMagnitude;
                }

                if (edgeIndex < 0 || distanceSqr > range * range || NearEndpointOnScreen(context, closestPoint, start, end) || NearScenePointOnScreen(context, closestPoint, avoidScenePoint))
                {
                    edgeIndex = -1;
                    return false;
                }

                var edgeVector = end - start;
                edgeT = Mathf.Clamp01(Vector2.Dot(closestPoint - start, edgeVector) / edgeVector.sqrMagnitude);
            }

            var endIndex = edgeIndex;
            var startIndex = endIndex == 0 ? count - 1 : endIndex - 1;
            var startVertex = vertexAt(startIndex);
            var endVertex = vertexAt(endIndex);

            // Basis oriented to the edge: the grip's rectangle lies along it and the drag projects onto its normal.
            var axisAlong = (Vector3)(endVertex - startVertex).normalized;
            var axisNormal = new Vector3(axisAlong.y, -axisAlong.x, 0f);
            var edgeRight = context.TransformedVector(axisNormal);
            var edgeUp = context.TransformedVector(axisAlong);
            var direction = context.HandleDirection;

            var gripLocal = Vector2.Lerp(startVertex, endVertex, edgeT);
            var origin = context.ToScenePosition(gripLocal);
            var size = context.HandleSize(origin);
            s_EdgeAlong = edgeUp;
            s_EdgeAcross = edgeRight;

            var changed = false;
            using (new Handles.DrawingScope(Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one)))
            {
                EditorGUI.BeginChangeCheck();
                var move = HoverSlider2D(context, controlId, Vector3.zero, direction, edgeRight, edgeUp, size, context.handleIdleColor, EdgeRectangleCap);
                hovered = IsHandleActive(controlId);
                if (EditorGUI.EndChangeCheck())
                {
                    // Project onto the edge normal so the side moves in/out only (off-axis cursor motion is ignored).
                    var projected = Vector3.Dot(edgeRight, move) * edgeRight;
                    moveOffset = context.body.rotation.InverseRotateVector(context.ToPlaneDelta(projected));
                    changed = moveOffset != Vector2.zero;

                    // Lock onto the edge: a small shape stores its post-move endpoint values for the mid-drag re-find, a large one just its index.
                    if (changed)
                    {
                        s_EdgeGripActive = true;
                        s_EdgeGripVertex1 = endVertex + moveOffset;
                        s_EdgeGripVertex2 = startVertex + moveOffset;
                        s_EdgeGripIndex = endIndex;
                        s_EdgeGripT = edgeT;
                    }
                }
            }

            return changed;
        }

        // A plain point/endpoint move handle with the shared hover treatment and coordinate label.
        // Outputs the point's body-local translation in moveOffset.
        // Returns true if dragged this frame; hovered is set when this handle is the nearest or held control.
        private static bool PointHandle(in PhysicsSceneHandleContext context, Vector2 point, Vector3 right, Vector3 up, Vector3 direction, Color color, Handles.CapFunction cap, out Vector2 moveOffset, out bool hovered)
        {
            moveOffset = Vector2.zero;

            var origin = context.ToScenePosition(point);
            var size = context.HandleSize(origin);
            var controlId = GUIUtility.GetControlID(FocusType.Passive);
            hovered = IsHandleActive(controlId);

            var changed = false;
            using (new Handles.DrawingScope(Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one)))
            {
                EditorGUI.BeginChangeCheck();
                var move = HoverSlider2D(context, controlId, Vector3.zero, direction, right, up, size, color, cap);
                if (EditorGUI.EndChangeCheck())
                {
                    moveOffset = context.body.rotation.InverseRotateVector(context.ToPlaneDelta(move));
                    changed = true;
                }

                if (context.ShowLabel(hovered))
                    DrawLabel(context, LabelOffset(context, size), context.PointLabel(point));
            }

            return changed;
        }

        /// <summary>
        /// Intersect the mouse ray with the editing plane (the plane through <paramref name="planePoint"/> with
        /// normal <paramref name="planeNormal"/>) and return the world hit point. Returns false when the ray is
        /// parallel to the plane.
        /// </summary>
        public static bool TryIntersectMousePlane(Vector3 planePoint, Vector3 planeNormal, out Vector3 hit)
        {
            hit = default;

            var ray = HandleUtility.GUIPointToWorldRay(Event.current.mousePosition);
            var denominator = Vector3.Dot(ray.direction, planeNormal);
            if (Mathf.Abs(denominator) < 1e-6f)
                return false;

            var distance = Vector3.Dot(planePoint - ray.origin, planeNormal) / denominator;
            hit = ray.origin + ray.direction * distance;
            return true;
        }

        /// <summary>
        /// Convert a world point on the editing plane to the component's body-local 2D space.
        /// Uses the same world-to-body-local conversion the move handles use, so it round-trips with the scene-position conversion.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsSceneHandleContext.ToScenePosition"/>.
        /// </remarks>
        public static Vector2 SceneToBodyLocal(in PhysicsSceneHandleContext context, Vector3 scenePoint) =>
            context.body.rotation.InverseRotateVector(context.ToPlaneDelta(scenePoint - context.ToScenePosition(Vector2.zero)));

        // Scan an outline for the edge nearest the point: reports the closest point on that edge, its two endpoints, and the vertex index a new vertex would take.
        // A closed outline includes the wrap-around edge (last -> first), whose insertion index is zero, matching how the vertex handles number their edges.
        // Returns the squared distance from the point to the winning edge.
        // Shared by the floating edge grip here and the tool's add-vertex handle; internal for the editor tests.
        internal static float ClosestEdgeScan(Func<int, Vector2> vertexAt, int count, Vector2 point, bool closed, out int insertIndex, out Vector2 closestPoint, out Vector2 edgeStart, out Vector2 edgeEnd)
        {
            insertIndex = -1;
            closestPoint = edgeStart = edgeEnd = default;

            var bestSqr = float.MaxValue;
            var first = closed ? 0 : 1;

            for (var i = first; i < count; i++)
            {
                var start = vertexAt(i == 0 ? count - 1 : i - 1);
                var end = vertexAt(i);

                var edge = end - start;
                var lengthSqr = edge.sqrMagnitude;
                if (lengthSqr < 1e-12f)
                    continue;

                var t = Mathf.Clamp01(Vector2.Dot(point - start, edge) / lengthSqr);
                var projected = start + edge * t;

                var distanceSqr = (point - projected).sqrMagnitude;
                if (distanceSqr >= bestSqr)
                    continue;

                bestSqr = distanceSqr;
                insertIndex = i;
                closestPoint = projected;
                edgeStart = start;
                edgeEnd = end;
            }

            return bestSqr;
        }

        // The cursor's body-local position on the editing plane and the floating-handle range at it, shared by the cursor-local edge grips.
        // Returns false when the mouse ray misses the editing plane (a grazing view), where cursor-local handles have no meaningful spot to ride.
        private static bool TryGetCursorForGrip(in PhysicsSceneHandleContext context, out Vector2 cursorLocal, out float range)
        {
            cursorLocal = default;
            range = 0f;

            if (!TryIntersectMousePlane(context.ToScenePosition(Vector2.zero), context.HandleDirection, out var hit))
                return false;

            cursorLocal = SceneToBodyLocal(context, hit);
            range = HandleUtility.GetHandleSize(hit) * (context.handleEdgeRange <= 0f ? PhysicsGeometryToolPreferences.DefaultHandleEdgeRange : context.handleEdgeRange);
            return true;
        }

        // Whether a spot on an edge sits on top of either endpoint's own handle on screen, where a floating grip would just cover the vertex handle.
        private static bool NearEndpointOnScreen(in PhysicsSceneHandleContext context, Vector2 point, Vector2 edgeStart, Vector2 edgeEnd)
        {
            var pointGui = HandleUtility.WorldToGUIPoint(context.ToScenePosition(point));
            var startGui = HandleUtility.WorldToGUIPoint(context.ToScenePosition(edgeStart));
            var endGui = HandleUtility.WorldToGUIPoint(context.ToScenePosition(edgeEnd));
            var nearSqr = EdgeGripNearVertexPixels * EdgeGripNearVertexPixels;

            return (pointGui - startGui).sqrMagnitude < nearSqr || (pointGui - endGui).sqrMagnitude < nearSqr;
        }

        // Whether a spot on an edge sits on top of another fixed handle on screen (the polygon's radius grab), where the floating grip would cover it.
        private static bool NearScenePointOnScreen(in PhysicsSceneHandleContext context, Vector2 point, Vector3? avoidScenePoint)
        {
            if (avoidScenePoint == null)
                return false;

            var pointGui = HandleUtility.WorldToGUIPoint(context.ToScenePosition(point));
            var avoidGui = HandleUtility.WorldToGUIPoint(avoidScenePoint.Value);

            return (pointGui - avoidGui).sqrMagnitude < EdgeGripNearVertexPixels * EdgeGripNearVertexPixels;
        }

        // Adds a rotate-arrow cursor rect over the center handle.
        // The pixel radius is derived from the world handle size projected to GUI space so it tracks zoom, with a floor so it stays usable when zoomed far out.
        private static void AddRotateCursorRect(Vector3 worldCenter, Vector3 right, float worldSize)
        {
            var guiCenter = HandleUtility.WorldToGUIPoint(worldCenter);
            var guiEdge = HandleUtility.WorldToGUIPoint(worldCenter + right * worldSize);
            var radius = Mathf.Max(14f, (guiEdge - guiCenter).magnitude * 1.5f);
            EditorGUIUtility.AddCursorRect(new Rect(guiCenter.x - radius, guiCenter.y - radius, radius * 2f, radius * 2f), MouseCursor.RotateArrow);
        }

        // Rotates a body-local point about a body-local pivot using the supplied cosine/sine of the angle.
        private static Vector2 RotatePoint(Vector2 point, Vector2 pivot, float cos, float sin)
        {
            var d = point - pivot;
            return pivot + new Vector2(d.x * cos - d.y * sin, d.x * sin + d.y * cos);
        }

        #region Internal

        // Base scale applied to the raw handle-util size for a comfortable grab size (matches the reference tooling).
        // The user's Handle Size setting multiplies this; see context.HandleSize.
        internal const float HandleSizeScale = 0.075f;

        // Keeps a polygon vertex drag on the same vertex across frames even as Validate() may reorder them.
        // Re-grabs the hot control by matching the stored vertex position.
        [AutoStaticsCleanup] private static bool s_HotVertexActive;
        [AutoStaticsCleanup] private static Vector2 s_HotVertex;

        // Reused label style; its text color is set per draw from the context.
        [AutoStaticsCleanup] private static GUIStyle s_LabelStyle;

        // The label's background plate and the color it was filled with, rebuilt only when that color changes.
        [AutoStaticsCleanup] private static Texture2D s_LabelBackground;
        [AutoStaticsCleanup] private static Color s_LabelBackgroundColor;

        // Enlarges the handle under the cursor (in addition to the hover tint) so it is unmistakable.
        private const float HoverSizeScale = 1.3f;

        // How much larger the inspector-selected vertex draws than its neighbors, so the vertex an inspector tweak will change is unmistakable in the scene.
        private const float SelectedVertexSizeScale = 1.5f;

        // The vertex grab reported by the current Contour/Path call; see grabbedVertex.
        [AutoStaticsCleanup] private static int s_GrabbedVertex;

        // How far a label sits from its handle, as a multiple of the handle size (see LabelOffset).
        private const float LabelOffsetScale = 2.75f;

        // Control-id hint for the center gizmo's per-call identity marker (see CenterHandle).
        private static readonly int CenterGizmoHint = "PhysicsCenterGizmo".GetHashCode();

        // Center-gizmo gesture state, keyed by the gizmo identity marker so only one center's gizmo carries it at a time.
        // Field s_CenterDragOwnerId is the gizmo whose handle is mid-drag, which keeps it visible if the reveal key lifts before the mouse does.
        // Field s_CenterSweptOwnerId / s_CenterSweptDegrees is the relative rotate gesture: the angle swept since the grip drag began, shown as the grip label and arc.
        [AutoStaticsCleanup] private static int s_CenterDragOwnerId;
        [AutoStaticsCleanup] private static int s_CenterSweptOwnerId;
        [AutoStaticsCleanup] private static float s_CenterSweptDegrees;

        // The gizmo anchor captured when a rotation drag claims it (applied while s_CenterDragOwnerId holds that gizmo and s_CenterFrozenActive is set),
        // so the angle is measured about where the shape started rather than about a point its own writes are moving.
        [AutoStaticsCleanup] private static Vector2 s_CenterFrozenCenter;
        [AutoStaticsCleanup] private static bool s_CenterFrozenActive;

        // Above this total vertex count (across the whole contour group) per-vertex handles are replaced by a single cursor-local handle per contour.
        // Drawing a handle for every vertex costs O(total) in IMGUI control setup every frame (the measured bottleneck), independent of how many are on screen.
        internal const int DenseContourVertexThreshold = 400;

        // Default cap on the active contour's handles in dense mode, used when the context's MaxHandles is unset.
        // The live value comes from the "Max Handles" tool setting (PhysicsSceneHandleContext.maxHandles).
        internal const int DenseActiveHandleCap = 256;

        // Dense editing shows handles only for a bounded contiguous window of vertices centered on the vertex nearest the cursor (see RecomputeActiveHandleIndices).
        // The subset is recomputed while idle and frozen during a drag so the grabbed control id stays stable.
        // The cap is the "Max Handles" tool setting (DenseActiveHandleCap is the default).
        [AutoStaticsCleanup] private static readonly List<int> s_ActiveHandleIndices = new();

        // What one handle event changed on a vertex list, so a caller can validate (and patch shapes) incrementally instead of re-checking every edge.
        // A rigid change (the whole shape translated or rotated about its centroid) preserves every pairwise distance, so nothing needs re-validating.
        internal struct VertexEdit
        {
            public static VertexEdit None => new() { vertex = -1 };

            public int vertex; // The moved vertex, or -1 when nothing moved (or the change was rigid).
            public bool pair; // True when the edge grip also moved the vertex before 'vertex' (its edge partner).
            public bool rigid; // True for a whole-shape translate or rotate.
        }

        // What the current handle window was computed from; a recompute with matching inputs reuses the window instead of rebuilding it.
        private struct ActiveHandleWindowSource
        {
            public bool Matches(in ActiveHandleWindowSource other) =>
                body == other.body && shapeIndex == other.shapeIndex && count == other.count && cap == other.cap && selectedVertex == other.selectedVertex && centerVertex == other.centerVertex;

            public PhysicsBody body;
            public int shapeIndex;
            public int count;
            public int cap;
            public int selectedVertex;
            public int centerVertex;
        }

        [AutoStaticsCleanup] private static ActiveHandleWindowSource s_ActiveHandleWindowSource;

        // How far an edge handle's box is stretched along the edge, as a multiple of the vertex cube's size.
        // Above one so the edge grip reads as a rectangle running along the edge rather than a square.
        private const float EdgeCapAlongScale = 1.8f;

        // The thickness of an edge handle's box across the edge, as a multiple of the vertex cube's size.
        // Near one so the handle stays about as thick as a vertex cube while being longer along the edge.
        private const float EdgeCapAcrossScale = 0.9f;

        // The current edge handle's scene-space axes (along the edge and the in-plane perpendicular), passed to EdgeRectangleCap.
        // A Handles.CapFunction takes no extra args, so a static hand-off is used; immediate-mode drawing is single-threaded, making this safe.
        // Set immediately before each edge HoverSlider2D call so the rectangle lies along the edge in the editing plane.
        [AutoStaticsCleanup] private static Vector3 s_EdgeAlong;
        [AutoStaticsCleanup] private static Vector3 s_EdgeAcross;

        // The floating edge grip's drag lock: the grabbed edge's endpoint values, its end-vertex index, and the grip's position along it (0..1).
        // A small shape re-finds by the endpoint values, so a polygon Validate() reorder mid-drag cannot lose it; a large shape (which never reorders mid-drag) reuses the index directly.
        // One grip can be hot at a time, so a single shared lock serves every shape.
        [AutoStaticsCleanup] private static bool s_EdgeGripActive;
        [AutoStaticsCleanup] private static Vector2 s_EdgeGripVertex1;
        [AutoStaticsCleanup] private static Vector2 s_EdgeGripVertex2;
        [AutoStaticsCleanup] private static int s_EdgeGripIndex;
        [AutoStaticsCleanup] private static float s_EdgeGripT;

        // The screen distance (pixels) from an edge endpoint within which the floating edge grip hides rather than covering the vertex handle there.
        private const float EdgeGripNearVertexPixels = 24f;

        // Margin around the viewport (as a fraction) so handles just off-screen still draw, avoiding pop-in at the edges.
        private const float ViewCullMargin = 0.08f;

        #endregion
    }
}
