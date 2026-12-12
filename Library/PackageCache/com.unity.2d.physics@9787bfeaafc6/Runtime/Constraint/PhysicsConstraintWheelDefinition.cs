using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// The settings a wheel joint is created with, held as a shared asset, for the definition asset slot on <see cref="PhysicsConstraintWheel"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsWheelJointDefinition"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Constraint/Wheel Definition", fileName = "PhysicsConstraintWheelDefinition", order = 24)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsConstraintWheelDefinition.asset")]
    public sealed class PhysicsConstraintWheelDefinition : PhysicsAssetBase<PhysicsWheelJointDefinition>
    {
        private protected override PhysicsWheelJointDefinition defaultValue => PhysicsWheelJointDefinition.defaultDefinition;
    }
}
