using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// A <see cref="CircleGeometry"/> stored as a shared asset, for the geometry asset slot on <see cref="PhysicsAreaCircle"/> or <see cref="PhysicsAreaPrimitive"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsGeometry{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Area/Circle Geometry", fileName = "PhysicsCircleGeometry", order = 40)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsCircleGeometry.asset")]
    public sealed class PhysicsCircleGeometry : PhysicsGeometry<CircleGeometry>
    {
        private protected override CircleGeometry defaultValue => CircleGeometry.defaultGeometry;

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
