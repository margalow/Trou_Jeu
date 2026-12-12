using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// A <see cref="PhysicsAreaComposite.CompositeGeometry"/> stored as a shared asset, for the geometry asset slot on <see cref="PhysicsAreaComposite"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsGeometry{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Area/Composite Geometry", fileName = "PhysicsCompositeGeometry", order = 46)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsCompositeGeometry.asset")]
    public sealed class PhysicsCompositeGeometry : PhysicsGeometry<PhysicsAreaComposite.CompositeGeometry>
    {
        private protected override PhysicsAreaComposite.CompositeGeometry defaultValue => PhysicsAreaComposite.CompositeGeometry.defaultGeometry;

        // A composite is built from many layers, so it cannot be expressed as a single proxy.
        internal override bool TryGetShapeProxy(out PhysicsShape.ShapeProxy proxy)
        {
            proxy = default;
            return false;
        }
    }
}
