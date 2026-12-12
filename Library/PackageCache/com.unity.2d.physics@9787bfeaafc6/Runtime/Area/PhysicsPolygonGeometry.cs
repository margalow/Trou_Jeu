using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// A <see cref="PolygonGeometry"/> stored as a shared asset, for the geometry asset slot on <see cref="PhysicsAreaPolygon"/> or <see cref="PhysicsAreaPrimitive"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsGeometry{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Area/Polygon Geometry", fileName = "PhysicsPolygonGeometry", order = 42)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsPolygonGeometry.asset")]
    public sealed class PhysicsPolygonGeometry : PhysicsGeometry<PolygonGeometry>
    {
        private protected override PolygonGeometry defaultValue => PolygonGeometry.defaultGeometry;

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
