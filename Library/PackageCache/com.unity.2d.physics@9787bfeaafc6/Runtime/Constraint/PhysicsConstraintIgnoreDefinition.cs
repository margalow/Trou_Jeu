using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// The settings an ignore joint is created with, held as a shared asset, for the definition asset slot on <see cref="PhysicsConstraintIgnore"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsIgnoreJointDefinition"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Constraint/Ignore Definition", fileName = "PhysicsConstraintIgnoreDefinition", order = 21)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsConstraintIgnoreDefinition.asset")]
    public sealed class PhysicsConstraintIgnoreDefinition : PhysicsAssetBase<PhysicsIgnoreJointDefinition>
    {
        private protected override PhysicsIgnoreJointDefinition defaultValue => PhysicsIgnoreJointDefinition.defaultDefinition;
    }
}
