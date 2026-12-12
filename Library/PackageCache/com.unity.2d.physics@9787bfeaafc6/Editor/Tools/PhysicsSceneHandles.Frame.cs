using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // The shared frame element: one visual language for editing any position-plus-rotation (a body pose, a constraint local anchor).
    // A cube at the position, a dashed zero-reference line, a solid line out to the current angle with a grip on the end, and a swept arc filled between the two lines.
    internal static partial class PhysicsSceneHandles
    {
        /// <summary>
        /// The shared editing element for a position-plus-rotation frame: a cube at <paramref name="position"/> that
        /// translates it, a dashed zero-reference line at <paramref name="zeroPlaneDegrees"/>, a solid line out to
        /// <paramref name="currentPlaneDegrees"/> ending in a grip that is dragged around the position to set the angle,
        /// and a filled arc between the two lines showing the swept rotation. Angles are absolute in the editing plane;
        /// the caller converts to and from its own frame (a body pose passes plane angles directly, an anchor offsets by
        /// its body's rotation). A drag reports either <paramref name="planeMoveDelta"/> (a plane-space translation) or
        /// <paramref name="newPlaneDegrees"/> with <paramref name="rotated"/> set (an absolute plane angle), never both
        /// in one frame. <paramref name="shownDegrees"/> is the value printed in the grip's label, since the caller's
        /// authored value differs from the plane angle. Pass <paramref name="evtType"/> captured before any handle ran
        /// this frame. The centre's own label is the caller's to draw, using <paramref name="moveInteracted"/>;
        /// <paramref name="labelAbove"/>/<paramref name="labelPrefix"/> place and prefix the grip label so two
        /// coincident elements keep their labels apart. Pass <paramref name="rotatable"/> false to draw the position
        /// editing alone with no rotation element at all, for a frame whose rotation the joint derives or never reads.
        /// Returns true when the frame changed this frame.
        /// </summary>
        public static bool FrameElement(in PhysicsSceneHandleContext context, Vector2 position, float zeroPlaneDegrees, float currentPlaneDegrees, float shownDegrees, Color centerColor, EventType evtType,
            out Vector2 planeMoveDelta, out float newPlaneDegrees, out bool rotated, out bool moveInteracted, out bool angleInteracted, bool labelAbove = true, string labelPrefix = "", bool rotatable = true)
        {
            planeMoveDelta = Vector2.zero;
            newPlaneDegrees = currentPlaneDegrees;
            rotated = false;

            var origin = context.ToScenePosition(position);
            var size = context.HandleSize(origin);
            var normal = context.HandleDirection;
            var right = context.TransformedVector(Vector3.right);
            var up = context.TransformedVector(Vector3.up);
            var radius = EditingGizmoSize(context, origin);
            var bodyDegrees = context.body.rotation.degrees;

            var zeroDirection = PlaneAngleDirection(context, zeroPlaneDegrees);
            var currentDirection = PlaneAngleDirection(context, currentPlaneDegrees);
            var gripScene = origin + currentDirection * ClearedGripRadius(context, origin, currentDirection, radius);

            var moveControlId = GUIUtility.GetControlID(FocusType.Passive);
            var angleControlId = GUIUtility.GetControlID(FocusType.Passive);

            // The grip is not a slider: it rides the pointer's angle about the centre, so it runs its own control directly.
            // The angle is measured in the fixed plane and set as an absolute, so editing the frame never feeds back on itself as the value changes mid-drag.
            var evt = Event.current;
            var angleHovered = rotatable && HandleUtility.nearestControl == angleControlId;
            var angleDragging = rotatable && GUIUtility.hotControl == angleControlId;

            if (rotatable)
            {
                switch (evtType)
                {
                    case EventType.Layout:
                    case EventType.MouseMove:
                        HandleUtility.AddControl(angleControlId, HandleUtility.DistanceToCircle(gripScene, size * 0.5f));
                        break;

                    case EventType.MouseDown:
                        if (angleHovered && evt.button == 0 && GUIUtility.hotControl == 0)
                        {
                            GUIUtility.hotControl = angleControlId;
                            evt.Use();
                        }

                        break;

                    case EventType.MouseDrag:
                        if (angleDragging)
                        {
                            if (TryGetPointerAnglePlane(context, origin, normal, out var pointerRadians))
                            {
                                // Quantized relative to the zero reference, so the CALLER'S value (a pose rotation, an anchor angle, a transformation angle) lands on clean steps whatever frame it is measured in.
                                // Zero or less (the "Off" preset) skips quantizing entirely, so the drag reads at full precision.
                                var relativeDegrees = PhysicsMath.ToDegrees(pointerRadians) - zeroPlaneDegrees;
                                var quantizeDegrees = context.angleQuantizeDegrees;
                                newPlaneDegrees = quantizeDegrees > 0f
                                    ? zeroPlaneDegrees + Mathf.Round(relativeDegrees / quantizeDegrees) * quantizeDegrees
                                    : zeroPlaneDegrees + relativeDegrees;
                                rotated = true;
                            }

                            evt.Use();
                        }

                        break;

                    case EventType.MouseUp:
                        if (angleDragging && evt.button == 0)
                        {
                            GUIUtility.hotControl = 0;
                            evt.Use();
                        }

                        break;
                }

                angleDragging = GUIUtility.hotControl == angleControlId;
            }

            moveInteracted = IsHandleActive(moveControlId);
            angleInteracted = rotatable && IsHandleActive(angleControlId);

            // Rotate cursor over the grip, while hovering it or mid-drag.
            if (angleHovered || angleDragging)
                AddRotateCursorRect(gripScene, right, size);

            if (rotatable)
            {
                // The swept arc between the zero reference and the current angle, pulled in from the grips so the rim never competes with them for a click.
                // It takes the hover color while the angle is being dragged, as the live drag feedback.
                var sweep = Mathf.DeltaAngle(zeroPlaneDegrees, currentPlaneDegrees);
                if (Mathf.Abs(sweep) > ArcMinSweepDegrees)
                    DrawAngleArc(context, origin, zeroPlaneDegrees - bodyDegrees, zeroPlaneDegrees - bodyDegrees + sweep, radius * ArcRimRatio, angleDragging);

                // Dashed zero-reference line: a construction line with nothing to grab.
                using (new Handles.DrawingScope(context.zeroReferenceColor))
                    Handles.DrawDottedLine(origin, origin + zeroDirection * radius, 4f);

                // Solid line out to the current angle's grip.
                using (new Handles.DrawingScope(context.currentAngleColor))
                    Handles.DrawAAPolyLine(2f, origin, gripScene);
            }

            // The centre cube: a plain drag translates the frame in the editing plane.
            var moved = false;
            using (new Handles.DrawingScope(Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one)))
            {
                EditorGUI.BeginChangeCheck();
                var move = HoverSlider2D(context, moveControlId, Vector3.zero, normal, right, up, size, centerColor, Handles.CubeHandleCap);
                if (EditorGUI.EndChangeCheck())
                {
                    planeMoveDelta = context.ToPlaneDelta(move);
                    moved = true;
                }
            }

            if (rotatable)
            {
                // The angle grip: a standard handle in the idle color with the usual hover treatment.
                // Only drawn during an actual repaint: forcing EventType.Repaint into the cap on every event (Layout, MouseMove) issues draws outside the render pass, which corrupts rendering on Metal.
                if (Event.current.type == EventType.Repaint)
                    using (new Handles.DrawingScope(angleInteracted ? context.handleHoverColor : context.handleIdleColor))
                        Handles.SphereHandleCap(angleControlId, gripScene, Quaternion.identity, size * (angleInteracted ? HoverSizeScale : 1f), EventType.Repaint);

                if (context.ShowLabel(angleInteracted))
                    using (new Handles.DrawingScope(Matrix4x4.TRS(gripScene, Quaternion.identity, Vector3.one)))
                        DrawLabel(context, LabelOffset(context, size, labelAbove), $"{labelPrefix}{shownDegrees.ToString(context.labelFloatFormat)}°");
            }

            return moved || rotated;
        }

        /// <summary>
        /// The angle-line length (and grip radius, and limit band depth) for a frame element or limit gizmo at a scene position.
        /// A zoom-stable screen length multiplied by the user's Editing Gizmo Scale setting, shared by the pose, the anchors, and the limits so they all read the same size on screen.
        /// </summary>
        public static float EditingGizmoSize(in PhysicsSceneHandleContext context, Vector3 position) =>
            HandleUtility.GetHandleSize(position) * EditingGizmoScreenScale * (context.editingGizmoScale <= 0f ? 1f : context.editingGizmoScale);

        // The filled swept-angle arc: a sector fanned from the center out to the rim radius, with the rim drawn over the fill.
        // Drawing the rim onto already-filled pixels makes it read stronger than the fill without needing a second color.
        // Angles are body-local degrees; highlighted swaps the base color for the hover color (live drag feedback), keeping the fill's authored alpha.
        private static void DrawAngleArc(in PhysicsSceneHandleContext context, Vector3 center, float fromLocalDegrees, float toLocalDegrees, float rimRadius, bool highlighted)
        {
            var baseColor = highlighted ? context.handleHoverColor : context.editFillColor;
            var fillColor = new Color(baseColor.r, baseColor.g, baseColor.b, context.editFillColor.a);
            var rimColor = new Color(baseColor.r, baseColor.g, baseColor.b, 1f);

            const int segments = 32;
            using (new Handles.DrawingScope(fillColor))
            {
                var previous = center + AngleDirection(context, fromLocalDegrees) * rimRadius;

                for (var i = 1; i <= segments; i++)
                {
                    var next = center + AngleDirection(context, Mathf.Lerp(fromLocalDegrees, toLocalDegrees, i / (float)segments)) * rimRadius;
                    Handles.DrawAAConvexPolygon(center, previous, next);
                    previous = next;
                }
            }

            using (new Handles.DrawingScope(rimColor))
            {
                var points = new Vector3[segments + 1];

                for (var i = 0; i <= segments; i++)
                    points[i] = center + AngleDirection(context, Mathf.Lerp(fromLocalDegrees, toLocalDegrees, i / (float)segments)) * rimRadius;
                Handles.DrawAAPolyLine(2f, points);
            }
        }

        // Slide the angle grip along its arm so it never rests inside the add-vertex band around an editable outline: while the reveal key is down that band belongs to add and delete.
        // Inward candidates stay above the swept arc's rim; the first clear candidate wins, and a fully congested arm keeps the full radius (the add handle still beats the grip for the click by control distance).
        private static float ClearedGripRadius(in PhysicsSceneHandleContext context, Vector3 origin, Vector3 direction, float radius)
        {
            if (context.outlineDistance == null)
                return radius;

            foreach (var scale in GripAvoidScales)
            {
                var candidate = origin + direction * (radius * scale);
                var band = HandleUtility.GetHandleSize(candidate) * (context.handleEdgeRange <= 0f ? PhysicsGeometryToolPreferences.DefaultHandleEdgeRange : context.handleEdgeRange);

                if (context.outlineDistance(candidate) > band)
                    return radius * scale;
            }

            return radius;
        }

        // The scene-space unit direction at a fixed-plane angle (degrees), independent of the body's rotation.
        // Composes through the same forward map the handles use, so it round-trips with the plane pointer-angle read (TryGetPointerAnglePlane).
        private static Vector3 PlaneAngleDirection(in PhysicsSceneHandleContext context, float planeAngleDegrees) =>
            AngleDirection(context, planeAngleDegrees - context.body.rotation.degrees);

        // The pointer's angle about worldCenter in the fixed editing plane, the plane-space counterpart of TryGetPointerAngleLocal (which measures in the body frame).
        // Returns false when the ray is parallel to the plane or the pointer sits on the center.
        private static bool TryGetPointerAnglePlane(in PhysicsSceneHandleContext context, Vector3 worldCenter, Vector3 planeNormal, out float angle)
        {
            angle = 0f;

            if (!TryIntersectMousePlane(worldCenter, planeNormal, out var hit))
                return false;

            var planeDelta = context.ToPlaneDelta(hit - worldCenter);
            if (planeDelta.sqrMagnitude < 1e-10f)
                return false;

            angle = PhysicsMath.Atan2(planeDelta.y, planeDelta.x);
            return true;
        }

        #region Internal

        // Zoom-stable screen factor for the angle lines of the frame element and the limit gizmos; the Editing Gizmo Scale setting multiplies it.
        private const float EditingGizmoScreenScale = 1.25f;

        // The arc rim sits at this fraction of the angle-line length, so the rim never competes with the grips out at the full radius.
        private const float ArcRimRatio = 0.5f;

        // Below this sweep (degrees) the arc is skipped: the zero and current lines coincide and the fill would be degenerate.
        private const float ArcMinSweepDegrees = 0.05f;

// NoAutoStaticsCleanup: an immutable candidate table, so it never needs resetting.
        // The grip radii tried when clearing the outline band, as fractions of the full arm: the full length first, then inward (staying above the arc rim at 0.5), then outward.
        [NoAutoStaticsCleanup]
        private static readonly float[] GripAvoidScales = { 1f, 0.72f, 1.35f, 0.58f };

        #endregion
    }
}
