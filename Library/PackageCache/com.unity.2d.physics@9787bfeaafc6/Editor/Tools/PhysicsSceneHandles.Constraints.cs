using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Constraint editing handles: scalar distance grips and angle-limit arcs.
    // A constraint local anchor draws the shared frame element instead (see PhysicsSceneHandles.Frame).
    internal static partial class PhysicsSceneHandles
    {
        /// <summary>
        /// A draggable endpoint handle for a scalar distance along an axis (e.g. a distance joint's rest length or a
        /// limit), placed at <paramref name="distance"/> along <paramref name="direction"/> from <paramref name="origin"/>.
        /// It is a 1D slider, so it moves only along that axis and off-axis cursor motion is ignored.
        /// <paramref name="origin"/> is a scene-space point and <paramref name="direction"/> a scene-space unit vector
        /// (the caller computes them, typically anchor A's scene position and the unit direction toward anchor B). With
        /// <paramref name="drawConnector"/> a thin line is drawn from <paramref name="origin"/> to the handle so the
        /// distance is visible; pass false when another visual (e.g. a limit band) already shows it.
        /// <paramref name="valueName"/> prefixes the coordinate label (when labels are on); <paramref name="labelAbove"/>
        /// places that label above the handle (true) or below it (false), so two grips that coincide do not stack their
        /// labels. <paramref name="clampNonNegative"/> clamps the read-back value at zero (a rest length/min distance);
        /// pass false for a signed value such as a translation limit, where the grip may sit either side of the origin.
        /// <paramref name="ownsLabel"/> false leaves the label to another handle showing the same value, so a pair of
        /// grips driving one value does not print it twice; such a grip still labels itself while hovered.
        /// Returns true when the value changed this frame, with the new value in <paramref name="newDistance"/>.
        /// </summary>
        public static bool DistanceHandle(in PhysicsSceneHandleContext context, Vector3 origin, Vector3 direction, float distance, Color color, out float newDistance, bool drawConnector = true, string valueName = "D", bool labelAbove = true, bool clampNonNegative = true, bool ownsLabel = true)
        {
            newDistance = distance;

            // distance is in body-local units; the Custom plane can scale it to scene distance.
            // Place and read back through the same planeScale the radius handles use (1 on the standard planes).
            var planeScale = context.PlaneScale;
            var handlePos = origin + direction * (distance * planeScale);
            var size = context.HandleSize(handlePos);
            var controlId = GUIUtility.GetControlID(FocusType.Passive);

            // The segment from the origin (anchor A) to the handle, when the caller wants it.
            if (drawConnector)
                using (new Handles.DrawingScope(color))
                    Handles.DrawAAPolyLine(2f, origin, handlePos);

            var hovered = IsHandleActive(controlId);
            Handles.color = hovered ? context.handleHoverColor : color;

            // Snap is 0 (free drag): a scalar distance has no meaning on the spatial move grid.
            // Value quantization is a separate, deliberate feature (the planned smart-snapping pass).
            EditorGUI.BeginChangeCheck();
            var moved = Handles.Slider(controlId, handlePos, direction, size * (hovered ? HoverSizeScale : 1f), Handles.SphereHandleCap, 0f);
            var changed = EditorGUI.EndChangeCheck();

            // Project the drag onto the (unit) direction so off-axis motion does not affect the value.
            // Clamp non-negative for a length (distance/min has a lower stable limit just above zero).
            // Leave signed for a translation limit, which may be negative.
            if (changed)
            {
                var projected = Vector3.Dot(moved - origin, direction) / planeScale;
                newDistance = clampNonNegative ? Mathf.Max(0f, projected) : projected;
            }

            if ((ownsLabel || hovered) && context.ShowLabel(hovered))
                using (new Handles.DrawingScope(Matrix4x4.TRS(handlePos, Quaternion.identity, Vector3.one)))
                    DrawLabel(context, LabelOffset(context, size, labelAbove), $"{valueName} = {distance.ToString(context.labelFloatFormat)}");

            return changed;
        }

        /// <summary>
        /// A lower/upper ANGLE limit gizmo (e.g. a hinge's angle limits), drawn in the shared frame-element language:
        /// a dashed zero-reference line at <paramref name="referenceAngle"/>, a solid ray to each limit (lower in
        /// <paramref name="lowerColor"/>, upper in <paramref name="upperColor"/>) ending in a standard grip dragged
        /// around the arc to set its angle, and the swept range filled between the rays at half the ray length.
        /// Angles are degrees relative to <paramref name="referenceAngle"/> (the 0 direction, the owning frame's
        /// body-local angle); positive sweeps counter-clockwise in the editing plane. <paramref name="radius"/>
        /// is the ray length in world units. Pass <paramref name="evtType"/> captured before any handle ran this frame.
        /// Returns true when an end changed this frame, with the swap-normalized new degrees in
        /// <paramref name="newLower"/>/<paramref name="newUpper"/> (each clamped to the joint's +/-178 degree domain).
        /// </summary>
        public static bool ArcLimitHandles(in PhysicsSceneHandleContext context, Vector3 center, float referenceAngle, float lower, float upper, float radius, Color lowerColor, Color upperColor, EventType evtType, out float newLower, out float newUpper)
        {
            newLower = lower;
            newUpper = upper;

            // The allowed range as the shared filled arc, pulled in from the grips so the rim never competes with them for a click.
            // Sampling in body-local angle keeps it correct on every transform plane (uses the same forward map the grips do).
            DrawAngleArc(context, center, referenceAngle + lower, referenceAngle + upper, radius * ArcRimRatio, highlighted: false);

            // Dashed zero-reference line: the direction the limit angles are measured from.
            using (new Handles.DrawingScope(context.zeroReferenceColor))
                Handles.DrawDottedLine(center, center + AngleDirection(context, referenceAngle) * radius, 4f);

            var changed = false;
            if (AngleGrip(context, center, referenceAngle, lower, radius, lowerColor, "Min", evtType, out var l))
            {
                newLower = l;
                changed = true;
            }

            if (AngleGrip(context, center, referenceAngle, upper, radius, upperColor, "Max", evtType, out var u))
            {
                newUpper = u;
                changed = true;
            }

            // Swap an inverted pair tool-side so the grips cross/swap colors.
            // This makes the local definition match the live joint, which the native engine also swaps.
            if (changed && newLower > newUpper)
                (newLower, newUpper) = (newUpper, newLower);

            return changed;
        }

        // The scene-space unit direction at a body-local angle (degrees), via the same forward map the move handles use.
        // Uses the same forward map so it round-trips with the body-local pointer-angle read (TryGetPointerAngleLocal).
        private static Vector3 AngleDirection(in PhysicsSceneHandleContext context, float localAngleDegrees) =>
            context.TransformedVector(PhysicsRotate.FromDegrees(localAngleDegrees).direction);

        // One draggable angle grip on the limit arc: a radial ray in the limit's own color, with a standard grip on the end dragged angularly about the center.
        // The ray carries which limit this is; the grip itself takes the idle handle color with the usual hover treatment, like every other handle.
        // The pointer's body-local angle sets the value (not a linear delta).
        // Returns true with the new angle (degrees, relative to referenceAngle, clamped to +/-178) when dragged this frame.
        private static bool AngleGrip(in PhysicsSceneHandleContext context, Vector3 center, float referenceAngle, float angle, float radius, Color rayColor, string valueName, EventType evtType, out float newAngle)
        {
            newAngle = angle;

            var dir = AngleDirection(context, referenceAngle + angle);
            var gripScene = center + dir * radius;
            var size = context.HandleSize(gripScene);
            var controlId = GUIUtility.GetControlID(FocusType.Passive);
            var evt = Event.current;
            var hovered = HandleUtility.nearestControl == controlId;
            var active = GUIUtility.hotControl == controlId;
            var changed = false;

            switch (evtType)
            {
                case EventType.Layout:
                case EventType.MouseMove:
                    HandleUtility.AddControl(controlId, HandleUtility.DistanceToCircle(gripScene, size * 0.5f));
                    break;

                case EventType.MouseDown:
                    if (hovered && evt.button == 0 && GUIUtility.hotControl == 0)
                    {
                        GUIUtility.hotControl = controlId;
                        evt.Use();
                    }

                    break;

                case EventType.MouseDrag:
                    if (active)
                    {
                        // The grip rides the pointer's angle about the center, measured in body-local space so it follows the cursor on every plane.
                        // The angle is then expressed relative to the reference 0 and clamped.
                        if (TryGetPointerAngleLocal(context, center, context.HandleDirection, out var pointerRadians))
                        {
                            newAngle = Mathf.Clamp(Mathf.DeltaAngle(0f, PhysicsMath.ToDegrees(pointerRadians) - referenceAngle), -178f, 178f);
                            changed = true;
                        }

                        evt.Use();
                    }

                    break;

                case EventType.MouseUp:
                    if (active && evt.button == 0)
                    {
                        GUIUtility.hotControl = 0;
                        evt.Use();
                    }

                    break;
            }

            using (new Handles.DrawingScope(rayColor))
                Handles.DrawAAPolyLine(2f, center, gripScene);

            // Only drawn during an actual repaint: forcing EventType.Repaint into the cap on every event issues draws outside the render pass, which corrupts rendering on Metal.
            if (Event.current.type == EventType.Repaint)
                using (new Handles.DrawingScope(hovered || active ? context.handleHoverColor : context.handleIdleColor))
                    Handles.SphereHandleCap(controlId, gripScene, Quaternion.identity, size * (hovered || active ? HoverSizeScale : 1f), EventType.Repaint);

            if (context.ShowLabel(hovered || active))
                using (new Handles.DrawingScope(Matrix4x4.TRS(gripScene, Quaternion.identity, Vector3.one)))
                    DrawLabel(context, LabelOffset(context, size), $"{valueName} = {angle.ToString(context.labelFloatFormat)}°");

            return changed;
        }

        // The pointer's angle about worldCenter in the editing plane, expressed in body-local space.
        // A rotation applied to body-local geometry then follows the cursor regardless of the transform plane's handedness.
        // A plane swizzle that flips handedness flips both the pointer angle and the rendered rotation together, so they cancel.
        // Found by intersecting the mouse ray with the plane through worldCenter, then reusing the same world-to-body-local conversion the move handles use.
        // Returns false when the ray is parallel to the plane or the pointer sits on the center (no defined angle).
        private static bool TryGetPointerAngleLocal(in PhysicsSceneHandleContext context, Vector3 worldCenter, Vector3 planeNormal, out float angle)
        {
            angle = 0f;

            if (!TryIntersectMousePlane(worldCenter, planeNormal, out var hit))
                return false;

            var local = context.body.rotation.InverseRotateVector(context.ToPlaneDelta(hit - worldCenter));
            if (local.sqrMagnitude < 1e-10f)
                return false;

            angle = PhysicsMath.Atan2(local.y, local.x);
            return true;
        }
    }
}
