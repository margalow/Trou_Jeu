using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// The settings a hinge joint is created with, held as a shared asset, for the definition asset slot on <see cref="PhysicsConstraintHinge"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsHingeJointDefinition"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Constraint/Hinge Definition", fileName = "PhysicsConstraintHingeDefinition", order = 20)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsConstraintHingeDefinition.asset")]
    public sealed class PhysicsConstraintHingeDefinition : PhysicsAssetBase<PhysicsHingeJointDefinition>
    {
        private protected override PhysicsHingeJointDefinition defaultValue => PhysicsHingeJointDefinition.defaultDefinition;
    }
}
