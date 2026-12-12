using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// The settings a fixed joint is created with, held as a shared asset, for the definition asset slot on <see cref="PhysicsConstraintFixed"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsFixedJointDefinition"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Constraint/Fixed Definition", fileName = "PhysicsConstraintFixedDefinition", order = 19)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsConstraintFixedDefinition.asset")]
    public sealed class PhysicsConstraintFixedDefinition : PhysicsAssetBase<PhysicsFixedJointDefinition>
    {
        private protected override PhysicsFixedJointDefinition defaultValue => PhysicsFixedJointDefinition.defaultDefinition;
    }
}
