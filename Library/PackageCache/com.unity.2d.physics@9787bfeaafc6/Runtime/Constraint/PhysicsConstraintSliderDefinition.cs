using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// The settings a slider joint is created with, held as a shared asset, for the definition asset slot on <see cref="PhysicsConstraintSlider"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsSliderJointDefinition"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Constraint/Slider Definition", fileName = "PhysicsConstraintSliderDefinition", order = 23)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsConstraintSliderDefinition.asset")]
    public sealed class PhysicsConstraintSliderDefinition : PhysicsAssetBase<PhysicsSliderJointDefinition>
    {
        private protected override PhysicsSliderJointDefinition defaultValue => PhysicsSliderJointDefinition.defaultDefinition;
    }
}
