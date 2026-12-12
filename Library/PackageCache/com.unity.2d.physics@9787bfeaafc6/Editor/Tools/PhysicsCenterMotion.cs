using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // A whole-shape move or rotate a center handle reported rather than writing into the geometry.
    // The handles fill one of these when the edit target is Transformation; the tool then folds it into the area's (or composite layer's) compound transformation.
    // Both the offset and the pivot are in body-local space, the space the handles work in.
    // Exactly one of the offset and the rotation is set on any given frame, matching the center handle itself.
    internal struct PhysicsCenterMotion
    {
        // Fold a reported motion into a compound transformation and return the result.
        // Only the placement changes; the compound's scale and scale-radius are carried through untouched.
        internal static PhysicsCompoundTransform Apply(PhysicsCompoundTransform transformation, in PhysicsCenterMotion motion, Matrix4x4 baseMatrix)
        {
            transformation.transform = Apply(transformation.transform, motion, baseMatrix);

            return transformation;
        }

        // Fold a reported motion into a rigid placement and return the result.
        // baseMatrix maps the placement's own output space into the body-local space the motion arrives in, so its inverse brings the motion back.
        // The placement is authoring data, so this behaves exactly like typing into its inspector fields: a rotate writes only the rotation and a move writes only the position, never both.
        internal static PhysicsTransform Apply(PhysicsTransform placement, in PhysicsCenterMotion motion, Matrix4x4 baseMatrix)
        {
            if (!motion.changed)
                return placement;

            if (motion.rotation != 0f)
                placement.rotation = PhysicsRotate.FromRadians(motion.rotation).MultiplyRotation(placement.rotation);
            else
                placement.position += (Vector2)baseMatrix.inverse.MultiplyVector(motion.offset);

            return placement;
        }

        // Whether the center handle was dragged this frame; nothing is written when false.
        public bool changed;

        // The translation, in body-local space.
        public Vector2 offset;

        // The rotation in radians.
        public float rotation;
    }
}
