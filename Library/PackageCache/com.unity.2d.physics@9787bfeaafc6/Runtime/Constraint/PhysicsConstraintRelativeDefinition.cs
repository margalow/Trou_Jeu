using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// The settings a relative joint is created with, held as a shared asset, for the definition asset slot on <see cref="PhysicsConstraintRelative"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsRelativeJointDefinition"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Constraint/Relative Definition", fileName = "PhysicsConstraintRelativeDefinition", order = 22)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsConstraintRelativeDefinition.asset")]
    public sealed class PhysicsConstraintRelativeDefinition : PhysicsAssetBase<PhysicsRelativeJointDefinition>
    {
        private protected override PhysicsRelativeJointDefinition defaultValue => PhysicsRelativeJointDefinition.defaultDefinition;
    }
}
