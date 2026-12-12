using UnityEngine;

namespace Unity.U2D.Physics
{
    // Decides whether a component may receive callbacks from a pose, area or constraint.
    // Every component family in this package implements the raw callback interfaces itself, so targeting one routes callbacks back into the package instead of out to user code.
    // Targeting the component doing the dispatching recurses outright; targeting another one silently hands it events it was never meant to handle.
    // Both are rejected, and a type check is used rather than a namespace test so a type deriving from one of ours is caught too.
    internal static class PhysicsCallbackTarget
    {
        // Whether this component belongs to one of the package's component families and so must never be a callback target.
        public static bool IsPackageComponent(MonoBehaviour component)
            => component is PhysicsPose or PhysicsArea or PhysicsConstraint or PhysicsSimulation;

        // The target to dispatch to: the assigned one, or null when it is one of ours or has been destroyed.
        // The property setters reject one of ours, but the inspector writes the serialized field directly, so this is what actually holds at dispatch time.
        // A destroyed target still exists as a C# object, so without the null check its handler would keep running on a dead component.
        public static MonoBehaviour Dispatchable(MonoBehaviour assigned)
            => assigned == null || IsPackageComponent(assigned) ? null : assigned;
    }
}
