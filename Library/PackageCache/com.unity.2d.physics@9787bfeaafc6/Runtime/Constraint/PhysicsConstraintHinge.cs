using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Pins two bodies at a shared point and lets them rotate about it, for a door, a lever, a pendulum, or a wheel axle.
    /// </summary>
    /// <remarks>
    /// The joint can optionally limit the rotation angle or apply a motor force.
    /// </remarks>
    [AddComponentMenu("Physics 2D (Core)/Physics Constraint Hinge", 42)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsConstraintHinge.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsConstraintHinge : PhysicsConstraint
    {
        /// <summary>
        /// Returns the live hinge joint, or an invalid joint when none exists.
        /// </summary>
        /// <remarks>
        /// The same joint as <see cref="PhysicsConstraint.joint"/>, typed as the concrete joint.
        /// </remarks>
        /// <returns>The constraint's <see cref="PhysicsHingeJoint"/>, or the default value when no joint exists.</returns>
        public PhysicsHingeJoint GetJoint() => hasJoint ? (PhysicsHingeJoint)joint : default;

        /// <summary>
        /// The local hinge joint definition used when no definition asset is assigned.
        /// </summary>
        /// <remarks>
        /// The constraint replaces the body fields with the bodies of the resolved poses when it builds the joint, so setting them here has no effect.
        /// The constraint uses each local anchor as authored, unless that side's auto-anchor setting is on, in which case it calculates the anchor from where the bodies are when it builds the joint.
        /// Changing this does not update the running joint until you call <see cref="PhysicsConstraint.ApplyDefinition"/>.
        /// Read <see cref="activeDefinition"/> for the definition currently in effect.
        /// </remarks>
        public PhysicsHingeJointDefinition definition
        {
            get => m_Definition;
            set => m_Definition = value;
        }

        /// <summary>
        /// An optional shared hinge joint definition asset that overrides the local definition.
        /// </summary>
        /// <remarks>
        /// See <see cref="definition"/>. When assigned, this asset provides the definition; when empty, the local definition is used.
        /// If the assigned asset has been deleted, the constraint builds no joint rather than using the local definition in its place.
        /// Changing this does not update the running joint until you call <see cref="PhysicsConstraint.ApplyDefinition"/>.
        /// </remarks>
        public PhysicsConstraintHingeDefinition definitionAsset
        {
            get => m_DefinitionAsset;
            set
            {
                m_DefinitionAsset = value;
                RefreshAssetSubscription();
            }
        }

        /// <summary>
        /// The hinge joint definition currently in effect.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="definitionAsset"/> value when an asset is assigned, otherwise the local <see cref="definition"/>.
        /// It reflects the authored settings, not the live state of the joint; read the <see cref="PhysicsConstraint.joint"/> handle for live state.
        /// </remarks>
        public PhysicsHingeJointDefinition activeDefinition => m_DefinitionAsset != null ? m_DefinitionAsset.value : m_Definition;

        // The definition a scene-tool edit writes into: the assigned shared asset's value, or the local definition when there is no asset.
        // An asset write reaches every constraint using it, so the tool asks for consent before the first shared edit.
        private ref PhysicsHingeJointDefinition editTarget
        {
            get
            {
                if (m_DefinitionAsset != null)
                    return ref m_DefinitionAsset.value;

                return ref m_Definition;
            }
        }

        // Local anchor accessors for the scene anchor tool (read the active definition, write the edit target).
        internal override PhysicsTransform localAnchorA { get => activeDefinition.localAnchorA; set => editTarget.localAnchorA = value; }

        internal override PhysicsTransform localAnchorB { get => activeDefinition.localAnchorB; set => editTarget.localAnchorB = value; }

        // Auto-anchor flags for the scene anchor tool, read from the active definition.
        internal override bool autoAnchorA => activeDefinition.autoAnchorA;

        internal override bool autoAnchorB => activeDefinition.autoAnchorB;

        // Angle-limit accessors (degrees) for the scene anchor tool's limit arc (read the active definition, write the edit target).
        // Only drawn when the definition's enableLimit is set; the tool reads definition.enableLimit to gate them.
        internal float localLowerAngle { get => activeDefinition.lowerAngleLimit; set => editTarget.lowerAngleLimit = value; }

        internal float localUpperAngle { get => activeDefinition.upperAngleLimit; set => editTarget.upperAngleLimit = value; }

        /// <summary>
        /// The optional shared definition asset assigned to this constraint, or null when it has none.
        /// </summary>
        protected internal override PhysicsAssetBase definitionAssetBase => m_DefinitionAsset;

        // Resolve the definition: stamp the resolved bodies and configure the auto anchors for the current mode.
        // Edit mode lets the engine resolve the anchors fresh at create; play mode reuses the cached anchors so a rebuild never re-resolves against bodies that have moved.
        private PhysicsHingeJointDefinition ResolveDefinition(PhysicsBody bodyA, PhysicsBody bodyB)
        {
            var def = activeDefinition;
            def.bodyA = bodyA;
            def.bodyB = bodyB;

            var anchorA = def.localAnchorA;
            var anchorB = def.localAnchorB;
            ConfigureAutoAnchors(bodyA, bodyB, ref anchorA, ref anchorB, out var resolveAutoAnchorA, out var resolveAutoAnchorB);
            def.localAnchorA = anchorA;
            def.localAnchorB = anchorB;
            def.autoAnchorA = resolveAutoAnchorA;
            def.autoAnchorB = resolveAutoAnchorB;

            return def;
        }

        private protected override PhysicsJoint BuildJoint(PhysicsBody bodyA, PhysicsBody bodyB)
        {
            var hingeJoint = PhysicsHingeJoint.Create(bodyA.world, ResolveDefinition(bodyA, bodyB));

            // Play mode: cache the engine-resolved anchors so later rebuilds reuse them instead of re-resolving.
            if (hingeJoint.isValid && (activeDefinition.autoAnchorA || activeDefinition.autoAnchorB))
                CaptureResolvedAnchors(bodyA, bodyB, hingeJoint.localAnchorA, hingeJoint.localAnchorB);

            return hingeJoint;
        }

        private protected override void ApplyDefinitionToJoint()
        {
            // Bodies are fixed at creation; the write ignores them.
            // Auto anchors are create-time only, so a definition write never re-resolves them.
            var hingeJoint = (PhysicsHingeJoint)joint;
            hingeJoint.definition = ResolveDefinition(hingeJoint.bodyA, hingeJoint.bodyB);
        }

        #region Internal

        [SerializeField] internal PhysicsHingeJointDefinition m_Definition = PhysicsHingeJointDefinition.defaultDefinition;
        [SerializeField] private PhysicsConstraintHingeDefinition m_DefinitionAsset;

        #endregion
    }
}
