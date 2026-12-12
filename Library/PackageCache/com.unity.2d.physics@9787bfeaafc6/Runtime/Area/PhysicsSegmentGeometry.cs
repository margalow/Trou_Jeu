using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// A <see cref="SegmentGeometry"/> stored as a shared asset, for the geometry asset slot on <see cref="PhysicsAreaSegment"/> or <see cref="PhysicsAreaPrimitive"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsGeometry{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Area/Segment Geometry", fileName = "PhysicsSegmentGeometry", order = 43)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsSegmentGeometry.asset")]
    public sealed class PhysicsSegmentGeometry : PhysicsGeometry<SegmentGeometry>
    {
        private protected override SegmentGeometry defaultValue => SegmentGeometry.defaultGeometry;

        // A segment is a valid proxy but the composer ignores non-filled geometry; provided for completeness.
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
