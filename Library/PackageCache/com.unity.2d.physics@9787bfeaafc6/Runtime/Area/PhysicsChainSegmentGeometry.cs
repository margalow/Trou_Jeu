using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// A <see cref="ChainSegmentGeometry"/> stored as a shared asset, for the geometry asset slot on <see cref="PhysicsAreaPrimitive"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsGeometry{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Area/Chain Segment Geometry", fileName = "PhysicsChainSegmentGeometry", order = 44)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsChainSegmentGeometry.asset")]
    public sealed class PhysicsChainSegmentGeometry : PhysicsGeometry<ChainSegmentGeometry>
    {
        private protected override ChainSegmentGeometry defaultValue => ChainSegmentGeometry.defaultGeometry;

        // A chain segment is a valid proxy but the composer ignores non-filled geometry; provided for completeness.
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
