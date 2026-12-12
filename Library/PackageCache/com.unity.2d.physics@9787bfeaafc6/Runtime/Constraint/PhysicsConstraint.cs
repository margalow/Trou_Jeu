using System;
using Unity.U2D.Physics.Assets;
using UnityEngine;
using UnityEngine.Events;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// The base for every constraint component. A constraint joins two physics bodies so that one limits how the other can move, which is how you build a hinged door, a rope, a spring, or a vehicle wheel.
    /// Both bodies are needed: the first is usually found for you on this GameObject or a parent, but the second you always assign yourself, and nothing is created until both are present.
    /// </summary>
    /// <remarks>
    /// This is also the type to check or cast against when handling a joint threshold callback, so one piece of code handles any kind of constraint. Read <see cref="joint"/> for the live joint.
    /// The built-in constraints all derive from this: <see cref="PhysicsConstraintDistance"/>, <see cref="PhysicsConstraintFixed"/>, <see cref="PhysicsConstraintHinge"/>, <see cref="PhysicsConstraintIgnore"/>, <see cref="PhysicsConstraintRelative"/>, <see cref="PhysicsConstraintSlider"/>, and <see cref="PhysicsConstraintWheel"/>. The set is fixed, so you cannot add one of your own.
    /// </remarks>
    [ExecuteAlways]
    [DefaultExecutionOrder(PhysicsExecutionOrder.Constraint)]
    public abstract class PhysicsConstraint : MonoBehaviour, PhysicsCallbacks.IJointThresholdCallback, PhysicsCallbacks.ITransformChangedCallback, IPhysicsSelectable, IPhysicsRebuildable
    {
        /// <summary>
        /// How Pose A is found.
        /// </summary>
        public enum PoseSource
        {
            /// <summary>
            /// Searches this GameObject and its parents for a pose.
            /// </summary>
            /// <remarks>
            /// Searches for a <see cref="PhysicsPose"/>.
            /// </remarks>
            Auto,

            /// <summary>
            /// Uses the explicitly assigned pose.
            /// </summary>
            /// <remarks>
            /// Uses <see cref="poseA"/>.
            /// </remarks>
            Custom
        }

        /// <summary>
        /// How this constraint's joint callbacks are dispatched.
        /// </summary>
        public enum CallbackSourceType
        {
            /// <summary>
            /// No callbacks are dispatched from this constraint.
            /// </summary>
            /// <remarks>
            /// The joint registers no callback target, so nothing is delivered regardless of the joint's force and torque thresholds.
            /// </remarks>
            Off,

            /// <summary>
            /// Sends constraint-centric callbacks to the explicitly assigned callback target.
            /// </summary>
            /// <remarks>
            /// The target object implements the relevant <see cref="PhysicsConstraintCallbacks"/> interfaces, working with the resolved constraint rather than the joint.
            /// </remarks>
            Constraint,

            /// <summary>
            /// Sends raw engine callbacks to the explicitly assigned callback target.
            /// </summary>
            /// <remarks>
            /// The target object implements the relevant <see cref="PhysicsCallbacks"/> interfaces itself, working with the joint-level physics API.
            /// </remarks>
            Joints,

            /// <summary>
            /// This component receives the callbacks and invokes its own constraint-centric UnityEvents.
            /// </summary>
            /// <remarks>
            /// Methods can be wired up in the inspector with no script of your own.
            /// </remarks>
            Events
        }

        // A UnityEvent carrying a PhysicsConstraintCallbacks.JointThresholdEvent.
        [Serializable]
        internal sealed class JointThresholdUnityEvent : UnityEvent<PhysicsConstraintCallbacks.JointThresholdEvent>
        {
        }

        // Only this assembly can construct (and therefore derive) a constraint.
        // The concrete constraints are finite and provided here, so external assemblies have no accessible constructor to subclass.
        private protected PhysicsConstraint() { }

        /// <summary>
        /// How Pose A is found.
        /// </summary>
        /// <remarks>
        /// Searched in the hierarchy (Auto) or explicitly assigned (Custom).
        /// Changing this needs a call to <see cref="Apply"/> to take effect.
        /// </remarks>
        public PoseSource source
        {
            get => m_Source;
            set => m_Source = value;
        }

        /// <summary>
        /// The first constrained body's pose.
        /// </summary>
        /// <remarks>
        /// Resolved from the hierarchy when <see cref="source"/> is Auto, or used directly when Custom.
        /// Changing this needs a call to <see cref="Apply"/> to take effect.
        /// </remarks>
        public PhysicsPose poseA
        {
            get => m_PoseA;
            set => m_PoseA = value;
        }

        /// <summary>
        /// The second constrained body's pose.
        /// </summary>
        /// <remarks>
        /// Always assigned explicitly; there is no automatic way to find the far body.
        /// Changing this needs a call to <see cref="Apply"/> to take effect.
        /// </remarks>
        public PhysicsPose poseB
        {
            get => m_PoseB;
            set => m_PoseB = value;
        }

        // User data carried on the live joint.
        // Changing this needs a call to ApplyDefinition() to take effect.
        internal PhysicsUserData userData { get => m_UserData; set => m_UserData = value; }

        /// <summary>
        /// How this constraint's joint callbacks are dispatched: raw engine callbacks to an explicit target (Joints), constraint-centric callbacks to an explicit target (Constraint), or this component's own constraint-centric UnityEvents (Events).
        /// </summary>
        /// <remarks>
        /// Changing this does not take effect until you call <see cref="ApplyDefinition"/>.
        /// </remarks>
        public CallbackSourceType callbackSource
        {
            get => m_CallbackSource;
            set => m_CallbackSource = value;
        }

        /// <summary>
        /// The explicit callback receiver.
        /// </summary>
        /// <remarks>
        /// Used when <see cref="callbackSource"/> is <see cref="CallbackSourceType.Joints"/> or <see cref="CallbackSourceType.Constraint"/>.
        /// Assigning a non-null value throws unless <see cref="callbackSource"/> is already <see cref="CallbackSourceType.Joints"/> or <see cref="CallbackSourceType.Constraint"/>, so set the source first; clearing to null is always allowed.
        /// Assigning any physics component throws, since those receive callbacks rather than handling them.
        /// Changing this does not take effect until you call <see cref="ApplyDefinition"/>.
        /// </remarks>
        /// <exception cref="InvalidOperationException">Thrown when assigning a non-null value while <see cref="callbackSource"/> uses neither <see cref="CallbackSourceType.Joints"/> nor <see cref="CallbackSourceType.Constraint"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when assigning a physics component.</exception>
        public MonoBehaviour callbackTarget
        {
            get => m_CallbackTarget;
            set
            {
                if (value != null)
                {
                    PhysicsSourceGuard.Require(callbackSource == CallbackSourceType.Joints || callbackSource == CallbackSourceType.Constraint, nameof(callbackTarget), nameof(callbackSource), $"{nameof(CallbackSourceType.Joints)} or {nameof(CallbackSourceType.Constraint)}");

                    if (PhysicsCallbackTarget.IsPackageComponent(value))
                        throw new ArgumentException($"Cannot set '{nameof(callbackTarget)}' to a {value.GetType().Name}: a physics component receives callbacks rather than handling them, so they would never reach your own code.", nameof(value));
                }

                m_CallbackTarget = value;
            }
        }

        // The callback target to actually dispatch to, which is never one of the package's own components.
        private MonoBehaviour dispatchTarget => PhysicsCallbackTarget.Dispatchable(m_CallbackTarget);

        // The joint-threshold UnityEvent, invoked when this constraint's joint exceeds its force or torque threshold (Events mode).
        // Wire a method up in the inspector; no listeners is a cheap no-op.
        // The event still only fires when the joint's forceThreshold / torqueThreshold is exceeded.
        [SerializeField] internal JointThresholdUnityEvent onJointThreshold = new();

        private PhysicsJoint m_Joint;

        private int m_OwnerKey;

        private PhysicsPose m_ResolvedPoseA;

        private PhysicsPose m_ResolvedPoseB;

        private PhysicsPose m_SubscribedPoseA;
        private PhysicsPose m_SubscribedPoseB;
        private PhysicsAssetBase m_SubscribedDefinitionAsset;

        // Cached handler delegates, created once on first subscribe and reused for every subscribe/unsubscribe.
        // A method-group subscribe or unsubscribe allocates a fresh delegate per call; these fields make that a one-time cost per component.
        private Action<PhysicsPose> m_OnAnyPoseCreatedHandler;
        private Action<PhysicsPose> m_OnBodyCreatedHandler;
        private Action<PhysicsPose> m_OnBodyDestroyedHandler;
        private Action m_OnAssetChangedHandler;
#if UNITY_EDITOR
        private Action<PhysicsPose> m_OnPoseTransformChangedHandler;
#endif

        /// <summary>
        /// The live joint, or an invalid joint when none exists.
        /// </summary>
        /// <remarks>
        /// The concrete joint type converts implicitly, e.g. PhysicsDistanceJoint dj = constraint.joint;
        /// </remarks>
        public PhysicsJoint joint => m_Joint;

        /// <summary>
        /// Whether this constraint currently has a valid live joint.
        /// </summary>
        public bool hasJoint => m_Joint.isValid;

        /// <summary>
        /// The pose currently driving Pose A (the resolved Auto/Custom result), or null if none.
        /// </summary>
        public PhysicsPose resolvedPoseA => m_ResolvedPoseA;

        /// <summary>
        /// The pose currently driving Pose B, or null if none.
        /// </summary>
        public PhysicsPose resolvedPoseB => m_ResolvedPoseB;

        /// <summary>
        /// Raised after this constraint's joint is (re)created.
        /// </summary>
        public event Action<PhysicsConstraint> JointCreated;

        /// <summary>
        /// Raised when this constraint's joint is destroyed, whether the constraint destroys it or it goes with a connected pose's body.
        /// </summary>
        /// <remarks>
        /// When the constraint destroys the joint, such as on disable or a rebuild, this is raised just before, while the <see cref="joint"/> handle is still valid.
        /// When a connected pose's body is destroyed, such as by disabling or destroying that pose, the engine destroys the joint along with it first, so the handle is already invalid when this is raised.
        /// </remarks>
        public event Action<PhysicsConstraint> JointDestroyed;

        /// <summary>
        /// The optional shared definition asset assigned to this constraint, or null when it has none.
        /// </summary>
        /// <remarks>
        /// Each concrete constraint overrides this to expose its own asset slot. The base only subscribes to the asset's Changed event; a concrete constraint reads its value when building the joint.
        /// </remarks>
        protected internal virtual PhysicsAssetBase definitionAssetBase => null;

        // Serialized field names every concrete constraint declares (the local definition and its asset slot).
        // The shared editor binds them generically; nameof can't reach a per-concrete field, so these are the single source of truth for those two names.
        internal const string DefinitionFieldName = "m_Definition";
        internal const string DefinitionAssetFieldName = "m_DefinitionAsset";

        // Build the typed joint from the two resolved bodies, taking ownership-free; the base sets owner, user data and callback target afterwards.
        // The default is a no-op so not-yet-implemented constraints compile and simply create nothing (their inspector shows the not-implemented notice).
        private protected virtual PhysicsJoint BuildJoint(PhysicsBody bodyA, PhysicsBody bodyB) => default;

        // Re-apply the resolved definition onto the live joint in place (concrete writes joint.definition).
        // The default is a no-op (matches the no-op BuildJoint for unimplemented constraints).
        private protected virtual void ApplyDefinitionToJoint() { }

        /// <summary>
        /// Whether this constraint has editable local anchors.
        /// True for every joint except the ignore joint, which only stops contacts between two bodies and has no anchors.
        /// </summary>
        public virtual bool hasAnchors => true;

        // Whether a shared definition asset is currently driving this constraint.
        // The anchor scene tool asks the user to confirm before it edits one, since that write reaches every component using the asset.
        // Exposed for that tool.
        internal bool hasDefinitionAsset => definitionAssetBase != null;

        // Whether the definition asset slot holds an asset that has since been deleted, which leaves the constraint with no definition to build its joint from.
        private bool definitionAssetMissing => PhysicsAssetBase.IsMissing(definitionAssetBase);

        // The local anchor frames, read from the active definition and written back to it: the shared asset's value when one is assigned, otherwise the embedded definition.
        // Used by the anchor scene tool to place and commit handle drags; each concrete joint overrides these against its typed definition.
        // Changing an anchor needs a call to ApplyDefinition() (auto-anchored sides ignore it, being recomputed at build).
        // An asset write instead notifies the asset, which updates every constraint using it.
        internal virtual PhysicsTransform localAnchorA { get => default; set { } }
        internal virtual PhysicsTransform localAnchorB { get => default; set { } }

        // Whether each anchor side is auto-resolved at build, read from the active definition.
        // Used by the anchor scene tool to show that side's frame read-only; each concrete joint overrides these against its typed definition.
        internal virtual bool autoAnchorA => false;
        internal virtual bool autoAnchorB => false;

        // Whether the joint's slide axis is auto-derived at build from the anchor A to anchor B direction, read from the active definition.
        // Only the slider and wheel have an axis; every other joint stays false.
        // Used by the anchor scene tool to show the affected frame rotations as a read-only derived axis.
        internal virtual bool autoAxis => false;

#if UNITY_EDITOR
        // Whether any of this constraint's auto values (the anchors, the slider/wheel slide axis, and for the distance joint its rest distance) are resolved from the bodies' placement at build.
        // When true, a connected body moving in edit mode makes the baked value stale, so the constraint rebuilds to refresh it.
        internal virtual bool autoResolvesFromBodies => autoAnchorA || autoAnchorB || autoAxis;
#endif

        /// <summary>
        /// Re-applies the resolved definition to the live joint in place, without recreating it.
        /// </summary>
        /// <remarks>
        /// Bodies are fixed at creation and are never changed by this; use <see cref="Apply"/> to react to a pose change.
        /// Both bodies are woken, since a sleeping pair would otherwise ignore the change until something else woke them.
        /// Builds the joint when none exists, such as after a new definition asset replaces one that was deleted.
        /// Has no effect while the constraint is disabled.
        /// </remarks>
        public void ApplyDefinition()
        {
            // With no joint to write to, build one through Apply, which creates it from the current definition and builds nothing while this constraint is disabled.
            if (!m_Joint.isValid)
            {
                Apply();
                return;
            }

            ApplyDefinitionToJoint();
            m_Joint.userData = userData;
            m_Joint.callbackTarget = resolvedCallbackTarget;

            // A definition write is a run of property setters, none of which wake either body, so a settled pair would sleep through the change.
            // Only this in-place path needs it: creating a joint leaves a sleeping body asleep by design, and replacing a live one already wakes both as the old joint is destroyed.
            m_Joint.WakeBodies();
        }

        // The native joint callback target set on the joint.
        // Off registers no target at all, so the engine reports nothing for this joint.
        // Outside the editor, Joints mode routes raw engine callbacks straight to the explicit target with no indirection.
        // In the editor, this component always intercepts instead (even in Joints mode), so every mode's dispatch can be counted for the Info foldout.
        // Constraint and Events always route through this component, which wraps the constraint and relays to the interface target or the UnityEvent.
        private object resolvedCallbackTarget
        {
            get
            {
                if (callbackSource == CallbackSourceType.Off)
                    return null;

#if UNITY_EDITOR
                return this;
#else
                return callbackSource == CallbackSourceType.Joints ? dispatchTarget : this;
#endif
            }
        }

#if UNITY_EDITOR
        // Editor-only running total, bumped only when a callback is actually dispatched to a valid receiver, never merely received from the engine.
        // Reset when this constraint enables in Play mode (see OnEnable), and read by the inspector's Info foldout.
        internal int jointThreshold;
#endif

        // The engine-resolved anchors captured on the first play-mode build for a body pair, reused on later play-mode rebuilds.
        // This keeps an Apply in play mode from re-resolving the anchors against bodies that have since moved.
        // A live-session value, recaptured after a domain reload or a body-pair change.
        private PhysicsTransform m_ResolvedAnchorA;
        private PhysicsTransform m_ResolvedAnchorB;
        private PhysicsBody m_ResolvedAnchorBodyA;
        private PhysicsBody m_ResolvedAnchorBodyB;
        private bool m_HasResolvedAnchors;

        // Configure how a definition being built carries the auto-anchor flags for the current mode.
        // Edit mode returns the definition flags so the engine resolves fresh at each build, leaving the authored anchors as the untouched input.
        // Edit mode with a live joint is an in-place write: an auto side keeps the joint's resolved anchor, since the write stamps both anchors and the authored value is ignored input.
        // Play mode with a cached resolution for this body pair stamps the cached anchors and returns the flags off, so a rebuild does not re-resolve.
        // Play mode without a cache returns the definition flags so the engine resolves once, which CaptureResolvedAnchors then stores.
        private protected void ConfigureAutoAnchors(PhysicsBody bodyA, PhysicsBody bodyB, ref PhysicsTransform anchorA, ref PhysicsTransform anchorB, out bool resolveAutoAnchorA, out bool resolveAutoAnchorB)
        {
            if (!Application.isPlaying)
            {
                // A build always destroys the old joint first (see Rebuild), so a valid joint here means an in-place write, never a fresh resolve.
                // An auto side then keeps the joint's resolved anchor: the write stamps both anchors, and the authored value is ignored input.
                if (m_Joint.isValid)
                {
                    if (autoAnchorA)
                        anchorA = m_Joint.localAnchorA;
                    if (autoAnchorB)
                        anchorB = m_Joint.localAnchorB;
                }

                resolveAutoAnchorA = autoAnchorA;
                resolveAutoAnchorB = autoAnchorB;
                return;
            }

            var cacheValid = m_HasResolvedAnchors && m_ResolvedAnchorBodyA == bodyA && m_ResolvedAnchorBodyB == bodyB;
            if (cacheValid)
            {
                if (autoAnchorA)
                    anchorA = m_ResolvedAnchorA;
                if (autoAnchorB)
                    anchorB = m_ResolvedAnchorB;

                resolveAutoAnchorA = false;
                resolveAutoAnchorB = false;
                return;
            }

            resolveAutoAnchorA = autoAnchorA;
            resolveAutoAnchorB = autoAnchorB;
        }

        // Configure how a definition being built carries the auto-axis flag (slider/wheel), matching how ConfigureAutoAnchors handles the anchors.
        // Edit mode returns the flag so the engine derives the axis fresh at each build; an in-place write to a live joint keeps the joint's
        // resolved frame rotations, since the write stamps both frames and the authored rotations are ignored input.
        // Play mode with a cached resolution for this body pair stamps the cached rotations and returns the flag off, so a rebuild does not re-derive.
        // alignsFrameB says whether the joint bakes the axis into both frames (slider) or frame A alone (wheel), so a wheel's authored frame B rotation is never overwritten.
        // Call after ConfigureAutoAnchors, which owns the anchor positions this shares the resolution cache with.
        private protected void ConfigureAutoAxis(PhysicsBody bodyA, PhysicsBody bodyB, bool alignsFrameB, ref PhysicsTransform anchorA, ref PhysicsTransform anchorB, out bool resolveAutoAxis)
        {
            if (!autoAxis)
            {
                resolveAutoAxis = false;
                return;
            }

            if (!Application.isPlaying)
            {
                if (m_Joint.isValid)
                {
                    anchorA.rotation = m_Joint.localAnchorA.rotation;
                    if (alignsFrameB)
                        anchorB.rotation = m_Joint.localAnchorB.rotation;
                }

                resolveAutoAxis = true;
                return;
            }

            if (m_HasResolvedAnchors && m_ResolvedAnchorBodyA == bodyA && m_ResolvedAnchorBodyB == bodyB)
            {
                anchorA.rotation = m_ResolvedAnchorA.rotation;
                if (alignsFrameB)
                    anchorB.rotation = m_ResolvedAnchorB.rotation;

                resolveAutoAxis = false;
                return;
            }

            resolveAutoAxis = true;
        }

        // Capture the engine-resolved anchors from a freshly built joint so later play-mode rebuilds reuse them.
        // A no-op outside play mode, where anchors are always resolved fresh.
        private protected void CaptureResolvedAnchors(PhysicsBody bodyA, PhysicsBody bodyB, PhysicsTransform resolvedAnchorA, PhysicsTransform resolvedAnchorB)
        {
            if (!Application.isPlaying)
                return;

            m_ResolvedAnchorA = resolvedAnchorA;
            m_ResolvedAnchorB = resolvedAnchorB;
            m_ResolvedAnchorBodyA = bodyA;
            m_ResolvedAnchorBodyB = bodyB;
            m_HasResolvedAnchors = true;
        }

        private void OnEnable()
        {
            SubscribeAssets();

            // Watch this constraint's own Transform, so a parent change can re-resolve an Auto Pose A.
            PhysicsWorld.RegisterTransformChange(transform, this);

            // Resolve both poses (per source for A), subscribe to them, and build.
            Apply();

#if UNITY_EDITOR
            if (Application.isPlaying)
                jointThreshold = 0;

            // Let the inspector re-evaluate its warning: a failed build above raises no joint event.
            EnabledChanged?.Invoke();
#endif
        }

        private void OnDisable()
        {
            DestroyJoint();

            UnsubscribeAssets();
            UnsubscribePoses();
            SetWaitingForPose(false);
            PhysicsWorld.UnregisterTransformChange(transform, this);

#if UNITY_EDITOR
            // Disabled now: let the inspector re-evaluate and hide the warning (no joint event fires when none existed).
            EnabledChanged?.Invoke();
#endif
        }

        // Undo restores the component as data but does not re-run OnEnable, so the live joint is gone.
        // Re-subscribe and rebuild, mirroring OnEnable after a teardown.
        // References to objects the undo restored are picked up first, so the rebuild finds them.
        void IPhysicsRebuildable.RebuildAfterUndo()
        {
            PhysicsUndoReference.TryRestore(ref m_PoseA);
            PhysicsUndoReference.TryRestore(ref m_PoseB);
            PhysicsUndoReference.TryRestore(ref m_CallbackTarget);

            if (!isActiveAndEnabled)
                return;

            UnsubscribeAssets();
            UnsubscribePoses();
            DestroyJoint();

            SubscribeAssets();
            Apply();
        }

        // A parent change can move an Auto constraint into or out of a pose's hierarchy, so it looks for Pose A again.
        // A joint bakes both bodies when it is created, so it is recreated only when Pose A actually changed.
        void PhysicsCallbacks.ITransformChangedCallback.OnTransformChanged(PhysicsEvents.TransformChangeEvent transformChangeEvent)
        {
            if (!isActiveAndEnabled || source != PoseSource.Auto)
                return;

            if ((transformChangeEvent.changeReason & PhysicsWorld.TransformChangeReason.ParentHierarchy) == 0)
                return;

            if (ResolvePoseA() != m_ResolvedPoseA)
                Apply();
        }

        private void Reset()
        {
            // Cheap same-GameObject / parent discovery of poseA; poseB is always assigned by the user.
            if (poseA == null)
                poseA = GetComponentInParent<PhysicsPose>();

            PhysicsComponentDefaultsHook.apply?.Invoke(this);
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            // Authoring only: skip component-driven changes during play, unless the user has opted into play-mode constraint authoring.
            // The inspector is greyed out when that is off, but this is the check that actually holds: the Debug inspector, an undo, and anything writing the serialized fields from script all bypass the editor and still land here.
            if (!PhysicsAuthoringAllowance.Allows(PhysicsAuthoringAllowance.Targets.Constraint) || !isActiveAndEnabled)
                return;

            if (m_SubscribedDefinitionAsset != definitionAssetBase)
            {
                UnsubscribeAssets();
                SubscribeAssets();
            }

            // Re-resolve the poses (handles a source switch or a changed reference) and recreate the joint.
            Apply();
        }
#endif

        /// <summary>
        /// Re-resolves Pose A and Pose B, updates the pose subscriptions, and recreates the joint.
        /// </summary>
        /// <remarks>
        /// Pose A is resolved from <see cref="source"/>.
        /// Unlike an area's shapes, a joint bakes both bodies at creation and cannot have them reassigned, so any pose change is a destroy-and-recreate.
        /// Runs on enable and on a pose change; also exposed for the inspector's Refresh button and scripts.
        /// Has no effect while the constraint is disabled or its GameObject is inactive; enabling it resolves the poses and builds the joint.
        /// </remarks>
        public void Apply()
        {
            // A disabled constraint builds nothing: a joint built now would never be destroyed, since a component already disabled never runs OnDisable again, even when destroyed.
            if (!isActiveAndEnabled)
                return;

            var resolvedA = ResolvePoseA();
            var resolvedB = poseB;

            m_ResolvedPoseA = resolvedA;
            m_ResolvedPoseB = resolvedB;

            if (m_SubscribedPoseA != resolvedA || m_SubscribedPoseB != resolvedB)
            {
                UnsubscribePoses();
                SubscribePoses();
            }

            // An unresolved Auto Pose A waits for the next PhysicsPose to appear anywhere, instead of staying silently
            // unresolved until something explicitly calls Apply. Pose B has no Auto search, so it never waits.
            SetWaitingForPose(source == PoseSource.Auto && resolvedA == null);

            Rebuild();
        }

        // Resolve poseA: the explicit reference for Custom, else searched upward (includeInactive: true).
        // The lookup is cached back into poseA to survive undo.
        // A just-restored pose is briefly absent from its GameObject's component list, but a serialized reference re-resolves.
        // The fallback only stands in for a pose still on this GameObject or a parent, so a constraint moved out of its pose's hierarchy resolves no Pose A.
        private PhysicsPose ResolvePoseA()
        {
            if (source == PoseSource.Custom)
                return poseA;

            var pose = GetComponentInParent<PhysicsPose>(includeInactive: true);
            if (pose != null)
            {
                poseA = pose;
                return pose;
            }

            return poseA != null && transform.IsChildOf(poseA.transform) ? poseA : null;
        }

        // Whether this constraint is currently subscribed to PhysicsPose.PoseCreated, waiting for an Auto Pose A to appear.
        private bool m_WaitingForPose;

        private void SetWaitingForPose(bool waiting)
        {
            if (waiting == m_WaitingForPose)
                return;

            if (waiting)
                PhysicsPose.PoseCreated += m_OnAnyPoseCreatedHandler ??= OnAnyPoseCreated;
            else
                PhysicsPose.PoseCreated -= m_OnAnyPoseCreatedHandler;

            m_WaitingForPose = waiting;
        }

        // A pose became active somewhere; re-resolve now instead of waiting for the next explicit Refresh.
        // Apply unsubscribes automatically once this succeeds (see SetWaitingForPose).
        private void OnAnyPoseCreated(PhysicsPose createdPose)
        {
            if (this == null)
                return;

            Apply();
        }

        // Destroy any existing joint, then rebuild from the two resolved bodies when both are valid, in one world, and distinct.
        private void Rebuild()
        {
            DestroyJoint();

            // A deleted definition asset leaves no definition to build from, so no joint is created rather than one from the local definition the asset was shadowing.
            // Deleting the asset from the project while the joint exists disables and re-enables this constraint (see PhysicsAssetDeletionWatcher), which lands here.
            if (definitionAssetMissing)
                return;

            if (!TryResolveBodies(out var bodyA, out var bodyB))
                return;

            m_Joint = BuildJoint(bodyA, bodyB);
            if (!m_Joint.isValid)
                return;

            m_Joint.userData = userData;
            m_Joint.callbackTarget = resolvedCallbackTarget;
            m_OwnerKey = m_Joint.SetOwner(this);
            JointCreated?.Invoke(this);

#if UNITY_EDITOR
            PhysicsSelectableBridge.Created(this);
#endif
        }

        // Resolve the two bodies and validate they can be joined: both poses present with valid bodies, in the same world, and not the same body.
        // Returns false (silently) otherwise; the inspector works out and explains the specific cause.
        private bool TryResolveBodies(out PhysicsBody bodyA, out PhysicsBody bodyB)
        {
            bodyA = default;
            bodyB = default;

            if (m_ResolvedPoseA == null || m_ResolvedPoseB == null)
                return false;

            // The same pose on both ends is the common authoring mistake; reject it at the pose level so it is caught even before the bodies are valid.
            if (m_ResolvedPoseA == m_ResolvedPoseB)
                return false;

            bodyA = m_ResolvedPoseA.body;
            bodyB = m_ResolvedPoseB.body;
            if (!bodyA.isValid || !bodyB.isValid)
                return false;

            if (bodyA == bodyB)
                return false;

            if (bodyA.world != bodyB.world)
                return false;

            return true;
        }

        private void DestroyJoint()
        {
            // No joint was built, or the one built has already been reported destroyed.
            if (!m_Joint.isValid && m_OwnerKey == 0)
                return;

            JointDestroyed?.Invoke(this);

            // A joint destroyed along with a connected pose's body is already gone, so only the report and the stored handle are left to deal with.
            if (m_Joint.isValid)
                m_Joint.Destroy(m_OwnerKey);

            m_Joint = default;
            m_OwnerKey = 0;
        }

        // Whether this constraint is set to find Pose A itself but found none, which adding a PhysicsPose to this GameObject would fix.
        // The inspector shows a help box offering that fix rather than the plain warning it shows for every other cause.
        internal bool needsPoseOnThisGameObject => m_ResolvedPoseA == null && source == PoseSource.Auto;

        private void SubscribePoses()
        {
            if (m_ResolvedPoseA != null)
            {
                m_ResolvedPoseA.BodyCreated += m_OnBodyCreatedHandler ??= OnBodyCreated;
                m_ResolvedPoseA.BodyDestroyed += m_OnBodyDestroyedHandler ??= OnBodyDestroyed;
#if UNITY_EDITOR
                m_ResolvedPoseA.TransformChanged += m_OnPoseTransformChangedHandler ??= OnPoseTransformChanged;
#endif
                m_SubscribedPoseA = m_ResolvedPoseA;
            }

            // Avoid double-subscribing when both ends resolve to the same pose (it would fire twice).
            if (m_ResolvedPoseB != null && m_ResolvedPoseB != m_ResolvedPoseA)
            {
                m_ResolvedPoseB.BodyCreated += m_OnBodyCreatedHandler ??= OnBodyCreated;
                m_ResolvedPoseB.BodyDestroyed += m_OnBodyDestroyedHandler ??= OnBodyDestroyed;
#if UNITY_EDITOR
                m_ResolvedPoseB.TransformChanged += m_OnPoseTransformChangedHandler ??= OnPoseTransformChanged;
#endif
                m_SubscribedPoseB = m_ResolvedPoseB;
            }
        }

        private void UnsubscribePoses()
        {
            UnsubscribePoseA();

            if (m_SubscribedPoseB != null)
            {
                m_SubscribedPoseB.BodyCreated -= m_OnBodyCreatedHandler;
                m_SubscribedPoseB.BodyDestroyed -= m_OnBodyDestroyedHandler;
#if UNITY_EDITOR
                m_SubscribedPoseB.TransformChanged -= m_OnPoseTransformChangedHandler;
#endif
                m_SubscribedPoseB = null;
            }
        }

        // Stop listening to Pose A: its body events and, in the editor, its moves.
        // Shared by every place that drops Pose A, so no subscription is left behind to rebuild the joint later.
        private void UnsubscribePoseA()
        {
            if (m_SubscribedPoseA == null)
                return;

            m_SubscribedPoseA.BodyCreated -= m_OnBodyCreatedHandler;
            m_SubscribedPoseA.BodyDestroyed -= m_OnBodyDestroyedHandler;
#if UNITY_EDITOR
            m_SubscribedPoseA.TransformChanged -= m_OnPoseTransformChangedHandler;
#endif
            m_SubscribedPoseA = null;
        }

        // A constrained body was (re)created: the joint must be recreated, since its baked body handle is now stale.
        // Guard against a destroyed-but-still-subscribed constraint during an undo/redo cascade.
        private void OnBodyCreated(PhysicsPose pose)
        {
            if (this == null)
                return;

            Rebuild();
        }

        // The constrained body was destroyed: tear down the joint.
        // When our Auto Pose A is the one going away (disabled or destroyed), drop it and wait for a replacement.
        // GetComponentInParent still returns the pose mid-teardown, so a plain re-resolve would keep the dead pose and never enter the waiting state.
        // A Custom reference, or Pose B, stays subscribed so its own pose re-enabling reconnects it.
        private void OnBodyDestroyed(PhysicsPose pose)
        {
            if (this == null)
                return;

            DestroyJoint();

            if (source == PoseSource.Auto && pose == m_ResolvedPoseA && (pose == null || !pose.isActiveAndEnabled))
            {
                UnsubscribePoseA();
                m_ResolvedPoseA = null;
                SetWaitingForPose(true);
            }
        }

#if UNITY_EDITOR
        // A connected body moved in edit mode: rebuild to refresh any auto values derived from the bodies' placement.
        // Only when the constraint actually has such auto values, so a plain move with no auto settings does not churn the joint.
        // The pose raises TransformChanged in edit mode only, so this never runs during play.
        private void OnPoseTransformChanged(PhysicsPose pose)
        {
            if (this == null || !autoResolvesFromBodies)
                return;

            Rebuild();
        }
#endif

        private void SubscribeAssets()
        {
            var resolvedDefinitionAsset = definitionAssetBase;
            if (resolvedDefinitionAsset != null)
            {
                resolvedDefinitionAsset.Changed += m_OnAssetChangedHandler ??= OnAssetChanged;
                m_SubscribedDefinitionAsset = resolvedDefinitionAsset;
            }
        }

        // Move the subscription to the definition asset now in the slot, for an assignment from a script, which never reaches OnValidate.
        // Each concrete constraint calls this from its definition asset setter.
        // Only an enabled constraint is subscribed; a disabled one subscribes when it is next enabled.
        private protected void RefreshAssetSubscription()
        {
            if (!isActiveAndEnabled || m_SubscribedDefinitionAsset == definitionAssetBase)
                return;

            UnsubscribeAssets();
            SubscribeAssets();
        }

        private void UnsubscribeAssets()
        {
            if (m_SubscribedDefinitionAsset != null)
            {
                m_SubscribedDefinitionAsset.Changed -= m_OnAssetChangedHandler;
                m_SubscribedDefinitionAsset = null;
            }
        }

        private void OnAssetChanged()
        {
#if UNITY_EDITOR
            // Guard against a destroyed-but-still-subscribed constraint (e.g. an undo/redo cascade).
            if (this == null)
                return;

            // A shared definition asset was edited; this only fires in the Editor (from the asset's OnValidate).
            // In edit mode recreate the joint; in play mode push the change to the live joint in place (config only; bodies are unchanged).
            if (Application.isPlaying)
                ApplyDefinition();
            else
                Rebuild();
#endif
        }

        // Joint-threshold callback the engine delivers to this component when callbackSource is Constraint or Events (and, in the editor only, Joints too).
        // It wraps this constraint in the constraint-centric event, then dispatches to the interface target (Constraint) or this component's UnityEvent (Events).
        // Explicit interface implementation: this is plumbing, not part of the public surface.
        // Outside the editor, Joints mode never reaches this (the engine calls the explicit target directly; see resolvedCallbackTarget).
        void PhysicsCallbacks.IJointThresholdCallback.OnJointThreshold2D(PhysicsEvents.JointThresholdEvent thresholdEvent)
        {
#if UNITY_EDITOR
            // Editor-only: forward the untouched engine event to the raw target so its dispatch can still be counted.
            if (callbackSource == CallbackSourceType.Joints)
            {
                if (dispatchTarget is PhysicsCallbacks.IJointThresholdCallback rawTarget)
                {
                    rawTarget.OnJointThreshold2D(thresholdEvent);
                    jointThreshold++;
                }

                return;
            }
#endif

            var constraintEvent = new PhysicsConstraintCallbacks.JointThresholdEvent(this, thresholdEvent);
            if (callbackSource == CallbackSourceType.Constraint)
            {
                if (dispatchTarget is PhysicsConstraintCallbacks.IJointThresholdCallback target)
                {
                    target.OnJointThreshold2D(constraintEvent);
#if UNITY_EDITOR
                    jointThreshold++;
#endif
                }
            }
            else
            {
                onJointThreshold.Invoke(constraintEvent);
#if UNITY_EDITOR
                jointThreshold++;
#endif
            }
        }

        /// <summary>
        /// Whether this component's GameObject is currently selected in the Editor.
        /// </summary>
        /// <remarks>
        /// Use it during an incremental update to enable selected drawing on physics objects created outside a full rebuild, where the Editor cannot re-enable them itself.
        /// Always false in a player, which has no selection.
        /// </remarks>
        public bool isSelected
        {
            get
            {
#if UNITY_EDITOR
                return PhysicsSelectableBridge.IsSelected(transform);
#else
                return false;
#endif
            }
        }

        // Enabled unconditionally: the world draw options decide what is drawn, never whether the state is set.
        void IPhysicsSelectable.Select()
        {
            if (m_Joint.isValid)
                m_Joint.selectedDrawing = true;
        }

        // Only this constraint's own joint is disabled, never every joint in the world: another package or a user script can be drawing objects this constraint does not own.
        void IPhysicsSelectable.Deselect()
        {
            if (m_Joint.isValid)
                m_Joint.selectedDrawing = false;
        }

        /// <summary>
        /// Returns the underlying joint's own string representation.
        /// </summary>
        /// <returns>A short string identifying the constraint's joint, for logging and debugging.</returns>
        public override string ToString() => m_Joint.ToString();

        #region Internal

#if UNITY_EDITOR
        // Raised after OnEnable/OnDisable so the inspector can re-evaluate warnings that have no joint event.
        // Enabling a constraint whose poses are missing fails the build silently (no JointCreated/JointDestroyed).
        internal event Action EnabledChanged;
#endif

        [SerializeField] internal PoseSource m_Source = PoseSource.Auto;
        [SerializeField] internal PhysicsPose m_PoseA;
        [SerializeField] internal PhysicsPose m_PoseB;
        [SerializeField] internal PhysicsUserData m_UserData;
        [SerializeField] internal CallbackSourceType m_CallbackSource = CallbackSourceType.Off;
        [SerializeField] internal MonoBehaviour m_CallbackTarget;

        #endregion
    }
}
