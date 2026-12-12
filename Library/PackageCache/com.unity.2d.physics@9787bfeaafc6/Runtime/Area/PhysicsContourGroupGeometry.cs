using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// A <see cref="ContourGroupGeometry"/> stored as a shared asset, for the geometry asset slot on <see cref="PhysicsAreaContour"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsGeometry{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Area/Contour Group Geometry", fileName = "PhysicsContourGroupGeometry", order = 45)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsContourGroupGeometry.asset")]
    public sealed class PhysicsContourGroupGeometry : PhysicsGeometry<ContourGroupGeometry>
    {
        private protected override ContourGroupGeometry defaultValue => ContourGroupGeometry.defaultGeometry;

        // A contour group holds many contours, so it cannot be expressed as a single proxy.
        internal override bool TryGetShapeProxy(out PhysicsShape.ShapeProxy proxy)
        {
            proxy = default;
            return false;
        }
    }
}
