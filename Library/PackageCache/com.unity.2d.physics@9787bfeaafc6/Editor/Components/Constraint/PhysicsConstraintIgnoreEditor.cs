using UnityEditor;

namespace Unity.U2D.Physics.Editor
{
    // The ignore joint only disables collision between its two bodies.
    // It has no anchors, springs, limits, live constraint force/torque, or meaningful threshold callback.
    // Drop the Events foldout and the Info read-outs the shared editor adds.
    [CustomEditor(typeof(PhysicsConstraintIgnore))]
    [CanEditMultipleObjects]
    internal sealed class PhysicsConstraintIgnoreEditor : PhysicsConstraintEditor
    {
        protected override bool showEvents => false;
        protected override bool showInfo => false;
    }
}
