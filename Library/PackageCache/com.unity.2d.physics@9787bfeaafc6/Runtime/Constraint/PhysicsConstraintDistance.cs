using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Holds two bodies a set distance apart, for a rope, a chain link, or a spring when the definition gives it give.
    /// </summary>
    /// <remarks>
    /// The joint attaches at local anchor points on each body.
    /// When the definition's <see cref="PhysicsDistanceJointDefinition.autoDistance"/> is set, the rest distance is calculated automatically from the initial separation of the two anchors.
    /// </remarks>
    [AddComponentMenu("Physics 2D (Core)/Physics Constraint Distance", 40)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsConstraintDistance.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsConstraintDistance : PhysicsConstraint
    {
        /// <summary>
        /// Returns the live distance joint, or an invalid joint when none exists.
        /// </summary>
        /// <remarks>
        /// The same joint as <see cref="PhysicsConstraint.joint"/>, typed as the concrete joint.
        /// </remarks>
        /// <returns>The constraint's <see cref="PhysicsDistanceJoint"/>, or the default value when no joint exists.</returns>
        public PhysicsDistanceJoint GetJoint() => hasJoint ? (PhysicsDistanceJoint)joint : default;

        /// <summary>
        /// The local distance joint definition used when no definition asset is assigned.
        /// </summary>
        /// <remarks>
        /// The constraint replaces the body fields with the bodies of the resolved poses when it builds the joint, so setting them here has no effect.
        /// The constraint uses each local anchor as authored, unless that side's auto-anchor setting is on, in which case it calculates the anchor from where the bodies are when it builds the joint.
        /// Changing this does not update the running joint until you call <see cref="PhysicsConstraint.ApplyDefinition"/>.
        /// Read <see cref="activeDefinition"/> for the definition currently in effect.
        /// </remarks>
        public PhysicsDistanceJointDefinition definition
        {
            get => m_Definition;
            set => m_Definition = value;
        }

        /// <summary>
        /// An optional shared distance joint definition asset that overrides the local definition.
        /// </summary>
        /// <remarks>
        /// See <see cref="definition"/>. When assigned, this asset provides the definition; when empty, the local definition is used.
        /// If the assigned asset has been deleted, the constraint builds no joint rather than using the local definition in its place.
        /// Changing this does not update the running joint until you call <see cref="PhysicsConstraint.ApplyDefinition"/>.
        /// </remarks>
        public PhysicsConstraintDistanceDefinition definitionAsset
        {
            get => m_DefinitionAsset;
            set
            {
                m_DefinitionAsset = value;
                RefreshAssetSubscription();
            }
        }

        /// <summary>
        /// The distance joint definition currently in effect.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="definitionAsset"/> value when an asset is assigned, otherwise the local <see cref="definition"/>.
        /// It reflects the authored settings, not the live state of the joint; read the <see cref="PhysicsConstraint.joint"/> handle for live state.
        /// </remarks>
        public PhysicsDistanceJointDefinition activeDefinition => m_DefinitionAsset != null ? m_DefinitionAsset.value : m_Definition;

        // The definition a scene-tool edit writes into: the assigned shared asset's value, or the local definition when there is no asset.
        // An asset write reaches every constraint using it, so the tool asks for consent before the first shared edit.
        private ref PhysicsDistanceJointDefinition editTarget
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

#if UNITY_EDITOR
        internal override bool autoResolvesFromBodies => autoAnchorA || autoAnchorB || activeDefinition.autoDistance;
#endif

        // Rest-length accessor for the scene anchor tool's distance handle (read the active definition, write the edit target).
        // Only meaningful when autoDistance is off; the tool gates on that before writing.
        internal float localDistance { get => activeDefinition.distance; set => editTarget.distance = value; }

        // Limit accessors for the scene anchor tool's limit handles (read the active definition, write the edit target).
        // Only drawn when the definition's enableLimit is set; the tool reads definition.enableLimit to gate them.
        internal float localMinDistance { get => activeDefinition.minDistanceLimit; set => editTarget.minDistanceLimit = value; }

        internal float localMaxDistance { get => activeDefinition.maxDistanceLimit; set => editTarget.maxDistanceLimit = value; }

        /// <summary>
        /// The optional shared definition asset assigned to this constraint, or null when it has none.
        /// </summary>
        protected internal override PhysicsAssetBase definitionAssetBase => m_DefinitionAsset;

        // Resolve the definition: stamp the resolved bodies and configure the auto anchors and auto distance for the current mode.
        // Edit mode lets the engine resolve fresh at each build; play mode resolves once per body pair and reuses that result, so a rebuild never re-measures against bodies that have moved.
        private PhysicsDistanceJointDefinition ResolveDefinition(PhysicsBody bodyA, PhysicsBody bodyB)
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

            var distance = def.distance;
            ConfigureAutoDistance(bodyA, bodyB, ref distance, out var resolveAutoDistance);
            def.distance = distance;
            def.autoDistance = resolveAutoDistance;

            return def;
        }

        // Configure how a definition being built carries the auto-distance flag for the current mode, matching how the base class handles the auto anchors.
        // Edit mode returns the definition's flag so the engine measures fresh at each build, leaving the authored distance as the untouched input.
        // Play mode with a resolution cached for this body pair stamps that distance and returns the flag off, so a rebuild does not re-measure.
        // Play mode without one returns the definition's flag so the engine measures once, which CaptureResolvedDistance then stores.
        private void ConfigureAutoDistance(PhysicsBody bodyA, PhysicsBody bodyB, ref float distance, out bool resolveAutoDistance)
        {
            if (!Application.isPlaying)
            {
                resolveAutoDistance = activeDefinition.autoDistance;
                return;
            }

            if (m_HasResolvedDistance && m_ResolvedDistanceBodyA == bodyA && m_ResolvedDistanceBodyB == bodyB)
            {
                if (activeDefinition.autoDistance)
                    distance = m_ResolvedDistance;

                resolveAutoDistance = false;
                return;
            }

            resolveAutoDistance = activeDefinition.autoDistance;
        }

        // Capture the engine-measured rest distance from a freshly built joint so later play-mode rebuilds reuse it.
        // A no-op outside play mode, where the distance is measured fresh at every build.
        private void CaptureResolvedDistance(PhysicsBody bodyA, PhysicsBody bodyB, float resolvedDistance)
        {
            if (!Application.isPlaying)
                return;

            m_ResolvedDistance = resolvedDistance;
            m_ResolvedDistanceBodyA = bodyA;
            m_ResolvedDistanceBodyB = bodyB;
            m_HasResolvedDistance = true;
        }

        private protected override PhysicsJoint BuildJoint(PhysicsBody bodyA, PhysicsBody bodyB)
        {
            var distanceJoint = PhysicsDistanceJoint.Create(bodyA.world, ResolveDefinition(bodyA, bodyB));
            if (!distanceJoint.isValid)
                return distanceJoint;

            // Play mode: cache the engine-resolved anchors and rest distance so later rebuilds reuse them instead of re-resolving.
            if (activeDefinition.autoAnchorA || activeDefinition.autoAnchorB)
                CaptureResolvedAnchors(bodyA, bodyB, distanceJoint.localAnchorA, distanceJoint.localAnchorB);

            if (activeDefinition.autoDistance)
                CaptureResolvedDistance(bodyA, bodyB, distanceJoint.distance);

            // Edit mode: read the engine-measured rest distance back into the local definition so the inspector shows the calculated value.
            // Skipped when a shared asset drives the definition, which every component using it would otherwise rewrite.
            if (!Application.isPlaying && activeDefinition.autoDistance && !hasDefinitionAsset)
                m_Definition.distance = distanceJoint.distance;

            return distanceJoint;
        }

        private protected override void ApplyDefinitionToJoint()
        {
            // Bodies are fixed at creation; the write ignores them.
            // Auto anchors and auto distance are create-time only, so a definition write never re-resolves them.
            var distanceJoint = (PhysicsDistanceJoint)joint;
            var def = ResolveDefinition(distanceJoint.bodyA, distanceJoint.bodyB);

            // An auto rest distance keeps the live joint's resolved value, since the write stamps the distance and the authored value is ignored input.
            // Only a definition asset can differ here: a local auto distance is baked back into the definition at build (see BuildJoint).
            if (def.autoDistance)
                def.distance = distanceJoint.distance;

            distanceJoint.definition = def;
        }

        #region Internal

        [SerializeField] internal PhysicsDistanceJointDefinition m_Definition = PhysicsDistanceJointDefinition.defaultDefinition;
        [SerializeField] private PhysicsConstraintDistanceDefinition m_DefinitionAsset;

        // The engine-measured rest distance captured on the first play-mode build for a body pair, reused on later play-mode rebuilds.
        // This keeps an Apply in play mode from re-measuring against bodies that have since moved.
        // A live-session value, recaptured after a domain reload or a body-pair change.
        private float m_ResolvedDistance;
        private PhysicsBody m_ResolvedDistanceBodyA;
        private PhysicsBody m_ResolvedDistanceBodyB;
        private bool m_HasResolvedDistance;

        #endregion
    }
}
