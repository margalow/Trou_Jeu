using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// The settings a distance joint is created with, held as a shared asset, for the definition asset slot on <see cref="PhysicsConstraintDistance"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsDistanceJointDefinition"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Constraint/Distance Definition", fileName = "PhysicsConstraintDistanceDefinition", order = 18)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsConstraintDistanceDefinition.asset")]
    public sealed class PhysicsConstraintDistanceDefinition : PhysicsAssetBase<PhysicsDistanceJointDefinition>
    {
        private protected override PhysicsDistanceJointDefinition defaultValue => PhysicsDistanceJointDefinition.defaultDefinition;
    }
}
