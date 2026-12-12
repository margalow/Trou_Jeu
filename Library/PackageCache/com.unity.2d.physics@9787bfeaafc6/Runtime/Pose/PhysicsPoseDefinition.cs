using System.Collections.Generic;
using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// The settings a physics body is created with, held as a shared asset, for the definition asset slot on <see cref="PhysicsPose"/>.
    /// </summary>
    /// <remarks>
    /// The position and rotation in the definition are ignored: a pose always places its body from the GameObject Transform, so those are hidden when you edit the asset.
    /// See <see cref="PhysicsBodyDefinition"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Pose/Pose Definition", fileName = "PhysicsPoseDefinition", order = 9)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsPoseDefinition.asset")]
    public sealed class PhysicsPoseDefinition : PhysicsAssetBase<PhysicsBodyDefinition>
    {
        private protected override PhysicsBodyDefinition defaultValue => PhysicsBodyDefinition.defaultDefinition;

        // The body definition's position/rotation are hidden in authoring UI.
        // A PhysicsPose always places its body from the Unity Transform, never from the definition.
        // These are the engine's serialized backing-field names, private in PhysicsCore2D, so nameof cannot reach them.
        // Their names also do not match a public type, so the m_ + nameof(type) trick cannot recover them; string literals are required.
        // Shared by this asset's editor and the component editor.
        internal static readonly string[] HiddenDefinitionFields = { "m_Position", "m_Rotation" };

        // Additionally hidden on a pose component inspector while the Editor is playing: the live body owns this state.
        // A definition write keeps the body's current values for these rather than the authored ones, so an authored value would be a control that does nothing.
        // Their live values are surfaced read-only under the pose's Info foldout instead.
        internal static readonly string[] HiddenPlayModeDefinitionFields = { "m_Position", "m_Rotation", "m_LinearVelocity", "m_AngularVelocity", "m_Awake" };

        internal override IReadOnlyList<string> hiddenValueFields => HiddenDefinitionFields;
    }
}
