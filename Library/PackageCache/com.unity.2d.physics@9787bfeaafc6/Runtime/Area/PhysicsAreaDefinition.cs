using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// The settings a shape is created with, held as a shared asset, for the definition asset slot on any area component.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsShapeDefinition"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Area/Area Definition", fileName = "PhysicsAreaDefinition", order = 8)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsAreaDefinition.asset")]
    public sealed class PhysicsAreaDefinition : PhysicsAssetBase<PhysicsShapeDefinition>
    {
        private protected override PhysicsShapeDefinition defaultValue => PhysicsShapeDefinition.defaultDefinition;
    }
}
