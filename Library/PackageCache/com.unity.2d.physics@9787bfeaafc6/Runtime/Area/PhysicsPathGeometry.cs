using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// A <see cref="PathGeometry"/> stored as a shared asset, for the geometry asset slot on <see cref="PhysicsAreaPath"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsGeometry{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Area/Path Geometry", fileName = "PhysicsPathGeometry", order = 45)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsPathGeometry.asset")]
    public sealed class PhysicsPathGeometry : PhysicsGeometry<PathGeometry>
    {
        private protected override PathGeometry defaultValue => PathGeometry.defaultGeometry;

        // A path is many one-sided segments, so it cannot be expressed as a single shape proxy; the composer ignores non-filled geometry anyway.
        internal override bool TryGetShapeProxy(out PhysicsShape.ShapeProxy proxy)
        {
            proxy = default;
            return false;
        }
    }
}
