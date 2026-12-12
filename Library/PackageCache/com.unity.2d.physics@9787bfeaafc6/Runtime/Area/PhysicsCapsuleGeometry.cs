using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// A <see cref="CapsuleGeometry"/> stored as a shared asset, for the geometry asset slot on <see cref="PhysicsAreaCapsule"/> or <see cref="PhysicsAreaPrimitive"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsGeometry{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Area/Capsule Geometry", fileName = "PhysicsCapsuleGeometry", order = 41)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsCapsuleGeometry.asset")]
    public sealed class PhysicsCapsuleGeometry : PhysicsGeometry<CapsuleGeometry>
    {
        private protected override CapsuleGeometry defaultValue => CapsuleGeometry.defaultGeometry;

        // A composite can build this filled shape kind.
        internal override bool isComposable => true;

        internal override bool TryGetShapeProxy(out PhysicsShape.ShapeProxy proxy)
        {
            if (value.isValid)
            {
                proxy = new PhysicsShape.ShapeProxy(value);
                return true;
            }

            proxy = default;
            return false;
        }
    }
}
