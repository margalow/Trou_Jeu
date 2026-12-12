using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Stops two bodies making contact with each other, while both carry on interacting with everything else.
    /// Use it to let two specific objects pass through one another without changing what either one makes contact with generally.
    /// </summary>
    /// <remarks>
    /// This stops contacts of every kind between the pair, so neither collision nor trigger overlap is reported between them. They are free to overlap and nothing happens.
    /// Because this is still a joint, it also ties the two bodies into the same simulation island: they fall asleep and wake up together, and are solved together, which is worth knowing if you were relying on one of them sleeping independently.
    /// It has no anchors, springs, or limits.
    /// </remarks>
    [AddComponentMenu("Physics 2D (Core)/Physics Constraint Ignore", 43)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsConstraintIgnore.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsConstraintIgnore : PhysicsConstraint
    {
        /// <summary>
        /// Returns the live ignore joint, or an invalid joint when none exists.
        /// </summary>
        /// <remarks>
        /// The same joint as <see cref="PhysicsConstraint.joint"/>, typed as the concrete joint.
        /// </remarks>
        /// <returns>The constraint's <see cref="PhysicsIgnoreJoint"/>, or the default value when no joint exists.</returns>
        public PhysicsIgnoreJoint GetJoint() => hasJoint ? (PhysicsIgnoreJoint)joint : default;

        /// <summary>
        /// The local ignore joint definition used when no definition asset is assigned.
        /// </summary>
        /// <remarks>
        /// The body fields in this definition are overwritten at build time from the resolved bodies; an ignore joint has no anchors, springs, or limits.
        /// Changing this does not update the running joint until you call <see cref="PhysicsConstraint.ApplyDefinition"/>.
        /// Read <see cref="activeDefinition"/> for the definition currently in effect.
        /// </remarks>
        public PhysicsIgnoreJointDefinition definition
        {
            get => m_Definition;
            set => m_Definition = value;
        }

        /// <summary>
        /// An optional shared ignore joint definition asset that overrides the local definition.
        /// </summary>
        /// <remarks>
        /// See <see cref="definition"/>. When assigned, this asset provides the definition; when empty, the local definition is used.
        /// If the assigned asset has been deleted, the constraint builds no joint rather than using the local definition in its place.
        /// Changing this does not update the running joint until you call <see cref="PhysicsConstraint.ApplyDefinition"/>.
        /// </remarks>
        public PhysicsConstraintIgnoreDefinition definitionAsset
        {
            get => m_DefinitionAsset;
            set
            {
                m_DefinitionAsset = value;
                RefreshAssetSubscription();
            }
        }

        /// <summary>
        /// The ignore joint definition currently in effect.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="definitionAsset"/> value when an asset is assigned, otherwise the local <see cref="definition"/>.
        /// It reflects the authored settings, not the live state of the joint; read the <see cref="PhysicsConstraint.joint"/> handle for live state.
        /// </remarks>
        public PhysicsIgnoreJointDefinition activeDefinition => m_DefinitionAsset != null ? m_DefinitionAsset.value : m_Definition;

        /// <summary>
        /// The optional shared definition asset assigned to this constraint, or null when it has none.
        /// </summary>
        protected internal override PhysicsAssetBase definitionAssetBase => m_DefinitionAsset;

        /// <summary>
        /// Always false: an ignore joint only stops contacts between two bodies and has no anchors, so the scene anchor tool draws nothing for it.
        /// </summary>
        public override bool hasAnchors => false;

        // Resolve the definition and stamp the resolved bodies onto it.
        // The ignore joint has no anchors, so (unlike the other constraints) there is nothing to auto-anchor.
        private PhysicsIgnoreJointDefinition ResolveDefinition(PhysicsBody bodyA, PhysicsBody bodyB)
        {
            var def = activeDefinition;
            def.bodyA = bodyA;
            def.bodyB = bodyB;
            return def;
        }

        private protected override PhysicsJoint BuildJoint(PhysicsBody bodyA, PhysicsBody bodyB)
            => PhysicsIgnoreJoint.Create(bodyA.world, ResolveDefinition(bodyA, bodyB));

        private protected override void ApplyDefinitionToJoint()
        {
            // Bodies are fixed at creation; the write ignores them.
            var ignoreJoint = (PhysicsIgnoreJoint)joint;
            ignoreJoint.definition = ResolveDefinition(ignoreJoint.bodyA, ignoreJoint.bodyB);
        }

        #region Internal

        [SerializeField] internal PhysicsIgnoreJointDefinition m_Definition = PhysicsIgnoreJointDefinition.defaultDefinition;
        [SerializeField] private PhysicsConstraintIgnoreDefinition m_DefinitionAsset;

        #endregion
    }
}
