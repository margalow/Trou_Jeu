using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Lets two bodies move along one shared axis and nothing else, for a piston, a lift, or a sliding platform.
    /// </summary>
    /// <remarks>
    /// The joint can optionally limit the translation range or apply a motor force along the axis.
    /// </remarks>
    [AddComponentMenu("Physics 2D (Core)/Physics Constraint Slider", 45)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsConstraintSlider.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsConstraintSlider : PhysicsConstraint
    {
        /// <summary>
        /// Returns the live slider joint, or an invalid joint when none exists.
        /// </summary>
        /// <remarks>
        /// The same joint as <see cref="PhysicsConstraint.joint"/>, typed as the concrete joint.
        /// </remarks>
        /// <returns>The constraint's <see cref="PhysicsSliderJoint"/>, or the default value when no joint exists.</returns>
        public PhysicsSliderJoint GetJoint() => hasJoint ? (PhysicsSliderJoint)joint : default;

        /// <summary>
        /// The local slider joint definition used when no definition asset is assigned.
        /// </summary>
        /// <remarks>
        /// The constraint replaces the body fields with the bodies of the resolved poses when it builds the joint, so setting them here has no effect.
        /// The constraint uses each local anchor as authored, unless that side's auto-anchor setting is on, in which case it calculates the anchor from where the bodies are when it builds the joint.
        /// Changing this does not update the running joint until you call <see cref="PhysicsConstraint.ApplyDefinition"/>.
        /// Read <see cref="activeDefinition"/> for the definition currently in effect.
        /// </remarks>
        public PhysicsSliderJointDefinition definition
        {
            get => m_Definition;
            set => m_Definition = value;
        }

        /// <summary>
        /// An optional shared slider joint definition asset that overrides the local definition.
        /// </summary>
        /// <remarks>
        /// See <see cref="definition"/>. When assigned, this asset provides the definition; when empty, the local definition is used.
        /// If the assigned asset has been deleted, the constraint builds no joint rather than using the local definition in its place.
        /// Changing this does not update the running joint until you call <see cref="PhysicsConstraint.ApplyDefinition"/>.
        /// </remarks>
        public PhysicsConstraintSliderDefinition definitionAsset
        {
            get => m_DefinitionAsset;
            set
            {
                m_DefinitionAsset = value;
                RefreshAssetSubscription();
            }
        }

        /// <summary>
        /// The slider joint definition currently in effect.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="definitionAsset"/> value when an asset is assigned, otherwise the local <see cref="definition"/>.
        /// It reflects the authored settings, not the live state of the joint; read the <see cref="PhysicsConstraint.joint"/> handle for live state.
        /// </remarks>
        public PhysicsSliderJointDefinition activeDefinition => m_DefinitionAsset != null ? m_DefinitionAsset.value : m_Definition;

        // The definition a scene-tool edit writes into: the assigned shared asset's value, or the local definition when there is no asset.
        // An asset write reaches every constraint using it, so the tool asks for consent before the first shared edit.
        private ref PhysicsSliderJointDefinition editTarget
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

        // Auto-axis flag for the scene anchor tool, read from the active definition.
        // The slider bakes the axis into both frame rotations, so both anchors show a derived axis while this is set.
        internal override bool autoAxis => activeDefinition.autoAxis;

        // Translation-limit accessors for the scene anchor tool's limit handles (read the active definition, write the edit target).
        // Only drawn when the definition's enableLimit is set; the tool reads definition.enableLimit to gate them.
        internal float localLowerTranslation { get => activeDefinition.lowerTranslationLimit; set => editTarget.lowerTranslationLimit = value; }

        internal float localUpperTranslation { get => activeDefinition.upperTranslationLimit; set => editTarget.upperTranslationLimit = value; }

        /// <summary>
        /// The optional shared definition asset assigned to this constraint, or null when it has none.
        /// </summary>
        protected internal override PhysicsAssetBase definitionAssetBase => m_DefinitionAsset;

        // Resolve the definition: stamp the resolved bodies and configure the auto anchors and auto axis for the current mode.
        // Edit mode lets the engine resolve fresh at create; play mode reuses the cached resolution so a rebuild never re-resolves against bodies that have moved.
        private PhysicsSliderJointDefinition ResolveDefinition(PhysicsBody bodyA, PhysicsBody bodyB)
        {
            var def = activeDefinition;
            def.bodyA = bodyA;
            def.bodyB = bodyB;

            var anchorA = def.localAnchorA;
            var anchorB = def.localAnchorB;
            ConfigureAutoAnchors(bodyA, bodyB, ref anchorA, ref anchorB, out var resolveAutoAnchorA, out var resolveAutoAnchorB);
            ConfigureAutoAxis(bodyA, bodyB, alignsFrameB: true, ref anchorA, ref anchorB, out var resolveAutoAxis);
            def.localAnchorA = anchorA;
            def.localAnchorB = anchorB;
            def.autoAnchorA = resolveAutoAnchorA;
            def.autoAnchorB = resolveAutoAnchorB;
            def.autoAxis = resolveAutoAxis;

            return def;
        }

        private protected override PhysicsJoint BuildJoint(PhysicsBody bodyA, PhysicsBody bodyB)
        {
            var sliderJoint = PhysicsSliderJoint.Create(bodyA.world, ResolveDefinition(bodyA, bodyB));
            if (!sliderJoint.isValid)
                return sliderJoint;

            // Play mode: cache the engine-resolved anchors so later rebuilds reuse them instead of re-resolving.
            if (activeDefinition.autoAnchorA || activeDefinition.autoAnchorB || activeDefinition.autoAxis)
                CaptureResolvedAnchors(bodyA, bodyB, sliderJoint.localAnchorA, sliderJoint.localAnchorB);

            // Edit mode: read the engine-derived frame rotations back into the local definition so the inspector shows the calculated axis.
            // Skipped when a shared asset drives the definition, which every component using it would otherwise rewrite.
            if (!Application.isPlaying && activeDefinition.autoAxis && !hasDefinitionAsset)
            {
                var anchorA = m_Definition.localAnchorA;
                var anchorB = m_Definition.localAnchorB;
                anchorA.rotation = sliderJoint.localAnchorA.rotation;
                anchorB.rotation = sliderJoint.localAnchorB.rotation;

                m_Definition.localAnchorA = anchorA;
                m_Definition.localAnchorB = anchorB;
            }

            return sliderJoint;
        }

        private protected override void ApplyDefinitionToJoint()
        {
            // Bodies are fixed at creation; the write ignores them.
            // Auto anchors are create-time only, so a definition write never re-resolves them.
            var sliderJoint = (PhysicsSliderJoint)joint;
            sliderJoint.definition = ResolveDefinition(sliderJoint.bodyA, sliderJoint.bodyB);
        }

        #region Internal

        [SerializeField] internal PhysicsSliderJointDefinition m_Definition = PhysicsSliderJointDefinition.defaultDefinition;
        [SerializeField] private PhysicsConstraintSliderDefinition m_DefinitionAsset;

        #endregion
    }
}
