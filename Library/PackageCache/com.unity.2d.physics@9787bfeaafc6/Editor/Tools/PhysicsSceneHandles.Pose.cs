using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Body-pose handles: move and rotate a body's own plane-space transform, measured in the fixed world plane.
    internal static partial class PhysicsSceneHandles
    {
        /// <summary>
        /// Handles for a body's own pose (its plane-space position and rotation), rather than geometry inside the body.
        /// Draws the shared frame element: the cube at the pivot translates the body in the world plane, and the grip on
        /// the solid angle line turns it, with the dashed zero reference at the plane's zero and the swept arc between them.
        /// The rotation is measured in the fixed world plane, not the body's own frame: editing the pose turns the body
        /// frame every frame, so a body-frame measurement would feed back and diverge. A drag reports either the
        /// plane-space translation delta or, with <paramref name="rotated"/> set, the new absolute plane rotation in
        /// degrees for the caller to apply to the pose. <paramref name="centerColor"/> colors the pivot cube;
        /// <paramref name="hovered"/> is set when either handle is the nearest control; pass <paramref name="evtType"/>
        /// captured before any slider ran this frame.
        /// </summary>
        public static bool BodyPose(in PhysicsSceneHandleContext context, Color centerColor, EventType evtType, out Vector2 moveDelta, out float newRotationDegrees, out bool rotated, out bool hovered)
        {
            var bodyPose = context.body.transform;
            var currentDegrees = bodyPose.rotation.degrees;

            var changed = FrameElement(context, Vector2.zero, 0f, currentDegrees, currentDegrees, centerColor, evtType,
                out moveDelta, out newRotationDegrees, out rotated, out var moveInteracted, out var angleInteracted);
            hovered = moveInteracted || angleInteracted;

            // The pivot's label reads the body's absolute world-plane position, updating live during a drag.
            if (context.ShowLabel(moveInteracted))
            {
                var origin = context.ToScenePosition(Vector2.zero);
                var size = context.HandleSize(origin);

                using (new Handles.DrawingScope(Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one)))
                    DrawLabel(context, LabelOffset(context, size), bodyPose.position.ToString(context.labelFloatFormat));
            }

            return changed;
        }
    }
}
