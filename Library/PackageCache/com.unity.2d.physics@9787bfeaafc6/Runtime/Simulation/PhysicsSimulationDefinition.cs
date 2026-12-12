using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// The settings a physics world is created with, held as a shared asset, for the definition asset slot on <see cref="PhysicsSimulation"/>.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsWorldDefinition"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Simulation/Simulation Definition", fileName = "PhysicsSimulationDefinition", order = 19)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsSimulationDefinition.asset")]
    public sealed class PhysicsSimulationDefinition : PhysicsAssetBase<PhysicsWorldDefinition>
    {
        private protected override PhysicsWorldDefinition defaultValue => PhysicsWorldDefinition.defaultDefinition;
    }
}
