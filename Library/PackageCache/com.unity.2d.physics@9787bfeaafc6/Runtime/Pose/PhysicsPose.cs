using System;
using Unity.Scripting.LifecycleManagement;
using Unity.U2D.Physics.Assets;
using UnityEngine;
using UnityEngine.Events;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Makes a GameObject take part in the physics simulation, by giving it a physics body: the thing that carries mass and velocity and gets moved by forces and collisions.
    /// A body has no shape of its own, so a pose on its own takes no part in contacts. Add an area component such as <see cref="PhysicsAreaCircle"/> to the same GameObject to give it physics shapes.
    /// </summary>
    /// <remarks>
    /// The body is created from the settings in the local <see cref="definition"/>, or from a shared <see cref="definitionAsset"/> when one is assigned.
    /// Placement runs both ways: the Transform is the source of truth, so moving the GameObject moves the body to match, in edit mode and in Play mode. When the simulation moves the body, the Transform is updated to follow.
    /// Which world the body lives in comes from this component, either the default world that always exists, or a named <see cref="PhysicsSimulationWorld"/> asset. Bodies only interact with other bodies in the same world.
    /// </remarks>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    [DefaultExecutionOrder(PhysicsExecutionOrder.Pose)]
    [AddComponentMenu("Physics 2D (Core)/Physics Pose", 20)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsPose.asset")]
    [PhysicsCustomProperties]
    public sealed partial class PhysicsPose : PhysicsWorldProvider, PhysicsCallbacks.ITransformChangedCallback, PhysicsCallbacks.IBodyUpdateCallback, IPhysicsSelectable
    {
        /// <summary>
        /// How this pose's body callbacks are dispatched.
        /// </summary>
        public enum CallbackSourceType
        {
            /// <summary>
            /// No callbacks are dispatched from this pose.
            /// The body registers no callback target, so nothing is delivered.
            /// </summary>
            Off,

            /// <summary>
            /// Sends pose-centric callbacks to the explicitly assigned callback target.
            /// </summary>
            /// <remarks>
            /// The target object implements the relevant <see cref="PhysicsPoseCallbacks"/> interfaces, working with the resolved pose rather than the body.
            /// </remarks>
            Pose,

            /// <summary>
            /// Sends raw engine callbacks to the explicitly assigned callback target.
            /// </summary>
            /// <remarks>
            /// The target object implements the relevant <see cref="PhysicsCallbacks"/> interfaces itself, working with the body-level physics API.
            /// </remarks>
            Bodies,

            /// <summary>
            /// This component receives the callbacks and invokes its own pose-centric UnityEvents.
            /// Methods can be wired up in the inspector with no script of your own.
            /// </summary>
            Events
        }

        // A UnityEvent carrying a PhysicsPoseCallbacks.BodyUpdateEvent.
        [Serializable]
        internal sealed class BodyUpdateUnityEvent : UnityEvent<PhysicsPoseCallbacks.BodyUpdateEvent>
        {
        }

        // Changing this needs a call to ApplyDefinition() to take effect.
        internal PhysicsUserData userData { get => m_UserData; set => m_UserData = value; }

        /// <summary>
        /// How this pose's body callbacks are dispatched: raw engine callbacks to an explicit target (Bodies), pose-centric callbacks to an explicit target (Pose), or this component's own pose-centric UnityEvents (Events).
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
        /// Used when <see cref="callbackSource"/> is <see cref="CallbackSourceType.Bodies"/> or <see cref="CallbackSourceType.Pose"/>.
        /// Assigning a non-null value throws unless <see cref="callbackSource"/> is already <see cref="CallbackSourceType.Bodies"/> or <see cref="CallbackSourceType.Pose"/>, so set the source first; clearing to null is always allowed.
        /// Assigning any physics component throws, since those receive callbacks rather than handling them.
        /// Changing this does not take effect until you call <see cref="ApplyDefinition"/>.
        /// </remarks>
        /// <exception cref="InvalidOperationException">Thrown when assigning a non-null value while <see cref="callbackSource"/> uses neither <see cref="CallbackSourceType.Bodies"/> nor <see cref="CallbackSourceType.Pose"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when assigning a physics component.</exception>
        public MonoBehaviour callbackTarget
        {
            get => m_CallbackTarget;
            set
            {
                if (value != null)
                {
                    PhysicsSourceGuard.Require(callbackSource == CallbackSourceType.Bodies || callbackSource == CallbackSourceType.Pose, nameof(callbackTarget), nameof(callbackSource), $"{nameof(CallbackSourceType.Bodies)} or {nameof(CallbackSourceType.Pose)}");

                    if (PhysicsCallbackTarget.IsPackageComponent(value))
                        throw new ArgumentException($"Cannot set '{nameof(callbackTarget)}' to a {value.GetType().Name}: a physics component receives callbacks rather than handling them, so they would never reach your own code.", nameof(value));
                }

                m_CallbackTarget = value;
            }
        }

        // The body-update UnityEvent, invoked when this pose's body transform updates during simulation, or it sleeps (Events mode).
        // Wire a method up in the inspector; no listeners is a cheap no-op.
        // The event still only fires when the world has autoBodyUpdateCallbacks enabled (or callbacks are sent manually).
        [SerializeField] internal BodyUpdateUnityEvent onBodyUpdate = new();

        /// <summary>
        /// The default Transform-change filter: world and local position and rotation.
        /// </summary>
        /// <remarks>
        /// Assign it to <see cref="transformChangeReasons"/> to restore the default behaviour after changing the filter.
        /// </remarks>
        public const PhysicsWorld.TransformChangeReason defaultTransformChangeReasons =
            PhysicsWorld.TransformChangeReason.WorldPosition | PhysicsWorld.TransformChangeReason.WorldRotation |
            PhysicsWorld.TransformChangeReason.LocalPosition | PhysicsWorld.TransformChangeReason.LocalRotation;

        /// <summary>
        /// Whether this pose never creates a body and only supplies its areas' geometry to a Composite area's Pose layer.
        /// </summary>
        /// <remarks>
        /// This is read-only because it reports whether a <see cref="PhysicsAreaComposite"/> has claimed this pose.
        /// Assign the pose to a composite's Pose layer to put it into Composite Mode, and remove that layer to take it out again.
        /// If you destroy the composite, or its GameObject, this property reads false, but the pose has no body and its areas build no shapes until you disable and enable the pose again.
        /// To give the pose its body back straight away, call <see cref="PhysicsAreaComposite.RemoveLayer"/> for its layer before you destroy the composite.
        /// The composite doesn't release its poses when it's destroyed, so that unloading a scene doesn't build bodies for poses that are about to be destroyed as well.
        /// See <see cref="composite"/> and <see cref="PhysicsAreaComposite.AddPoseLayer"/>.
        /// </remarks>
        public bool compositeMode => m_Composite != null;

        /// <summary>
        /// The Composite area consuming this pose's areas, or null when no composite has claimed it.
        /// </summary>
        /// <remarks>
        /// A pose is claimed by at most one composite, and by one Pose layer within it.
        /// See <see cref="compositeMode"/> and <see cref="PhysicsAreaComposite.AddPoseLayer"/>.
        /// </remarks>
        public PhysicsAreaComposite composite => m_Composite;

        // Claim or release this pose, called only by the composite's Pose layer methods.
        // Claiming tears the body down (a Composite Mode pose never has one) and releasing lets the next build create it again.
        // A disabled pose only records the change: it has no body to tear down, and its own enable builds the body once it is no longer claimed.
        internal void SetComposite(PhysicsAreaComposite physicsAreaComposite)
        {
            if (m_Composite == physicsAreaComposite)
                return;

            m_Composite = physicsAreaComposite;

            // Keep the record OnValidate compares against current, so a later edit to this pose isn't mistaken for a change of claim and doesn't rebuild the body.
            m_SubscribedComposite = physicsAreaComposite;

            if (isActiveAndEnabled)
                Rebuild();
        }

        /// <summary>
        /// The live body this pose manages.
        /// </summary>
        /// <remarks>
        /// The handle is invalid while the pose is disabled, or when <see cref="compositeMode"/> is set.
        /// </remarks>
        public PhysicsBody body => m_Body;

        /// <summary>
        /// The local body definition used when no definition asset is assigned.
        /// </summary>
        /// <remarks>
        /// Changing this does not update the running body until you call <see cref="ApplyDefinition"/>.
        /// Read <see cref="activeDefinition"/> for the definition currently in effect.
        /// </remarks>
        public PhysicsBodyDefinition definition
        {
            get => m_Definition;
            set => m_Definition = value;
        }

        /// <summary>
        /// An optional shared body definition asset that overrides the local definition.
        /// </summary>
        /// <remarks>
        /// See <see cref="definition"/>. When assigned, this asset provides the definition; when empty, the local definition is used.
        /// If the assigned asset has been deleted, the pose builds no body rather than using the local definition in its place.
        /// Changing this does not update the running body until you call <see cref="ApplyDefinition"/>.
        /// </remarks>
        public PhysicsPoseDefinition definitionAsset
        {
            get => m_DefinitionAsset;
            set
            {
                m_DefinitionAsset = value;
                RefreshAssetSubscription();
            }
        }

        /// <summary>
        /// The body definition currently in effect.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="definitionAsset"/> value when an asset is assigned, otherwise the local <see cref="definition"/>.
        /// It reflects the authored settings, not the live state of the body; read the <see cref="body"/> handle for live state.
        /// </remarks>
        public PhysicsBodyDefinition activeDefinition => m_DefinitionAsset != null ? m_DefinitionAsset.value : m_Definition;

        // Whether the definition asset slot holds an asset that has since been deleted, which leaves the pose with no definition to build its body from.
        private bool definitionAssetMissing => PhysicsAssetBase.IsMissing(m_DefinitionAsset);

        /// <summary>
        /// The kinds of Transform change that make this pose update its body from the Transform.
        /// When the Transform changes for one of these reasons the body moves to match it, so removing a reason stops the body reacting to that kind of change.
        /// Set this to None and the body is placed when it is created but never follows the Transform afterwards, leaving the simulation as the only thing that moves it.
        /// </summary>
        /// <remarks>
        /// The default is <see cref="defaultTransformChangeReasons"/>, covering world and local position and rotation, which keeps the body matched to the Transform however it is moved.
        /// See <see cref="PhysicsWorld.TransformChangeReason"/> for every kind of change that can be filtered.
        /// A single change can carry several reasons at once, for example moving a Transform locally also changes where it is in the world; the body updates when any reason in the change matches this filter.
        /// This value is not saved with the scene: it resets to the default when the component reloads, so a script that needs a different filter should set it each time the component enables.
        /// </remarks>
        public PhysicsWorld.TransformChangeReason transformChangeReasons
        {
            get => m_TransformChangeReasons;
            set => m_TransformChangeReasons = value;
        }

        /// <summary>
        /// Raised after this pose's body is created; the body handle is valid.
        /// </summary>
        public event Action<PhysicsPose> BodyCreated;

        /// <summary>
        /// Raised after this pose's body is destroyed.
        /// </summary>
        /// <remarks>
        /// By contract the body handle is invalid when this fires: do not use it, just drop your references.
        /// Anything you attached to the body (shapes, joints) has already been destroyed by the engine cascade.
        /// </remarks>
        public event Action<PhysicsPose> BodyDestroyed;

        // Raised whenever ANY PhysicsPose becomes enabled, anywhere.
        // Fires from component enable, not body creation, so it still fires for a Composite Mode pose (which never gets a body).
        // Lets an Auto-source PhysicsPoseProvider/PhysicsConstraint that found no pose subscribe once and re-resolve the first time
        // one appears, instead of polling or re-scanning the hierarchy on every pose added anywhere.
        internal static event Action<PhysicsPose> PoseCreated
        {
            // Backed by a retained-capacity subscriber list rather than a multicast delegate.
            // A provider whose pose is going away subscribes here mid-teardown, so mass destruction would otherwise churn multicast list copies.
            add => s_PoseCreated.Add(value);
            remove => s_PoseCreated.Remove(value);
        }

        // The PoseCreated subscriber list.
        // NoAutoStaticsCleanup: the play-transition hook and OnCodeUnloading below own clearing it, matching the add/remove pairing of live components.
        [NoAutoStaticsCleanup]
        private static readonly PhysicsEventList<PhysicsPose> s_PoseCreated = new();

        // Drop waiting subscribers on every play-mode transition, the same reset the old auto-cleaned multicast field received.
        [OnEnteringPlayMode, OnExitingPlayMode]
        private static void OnPlayModeChanged() => s_PoseCreated.Clear();

        #region Overrides

        /// <summary>
        /// Starts watching this pose's Transform, so authoring and kinematic moves drive the body, and notifies waiting dependents that a pose now exists.
        /// </summary>
        /// <remarks>
        /// Active in both edit and play mode: a pose is a single shared value, exempt from the edit-mode-only rule most other watchers follow.
        /// </remarks>
        protected override void OnProviderEnable()
        {
            PhysicsWorld.RegisterTransformChange(transform, this);

            // A copy of a claimed pose made without its composite, by duplicating or instantiating it, still names that composite, but no layer refers to it.
            // The claim is dropped so the copy builds its own body, rather than staying claimed by a composite that never includes it.
            if (m_Composite != null && !m_Composite.HasPoseLayer(this))
            {
                m_Composite = null;

                // Only an authored scene records the dropped claim as an unsaved change; a play-mode scene is a throwaway copy.
#if UNITY_EDITOR
                if (!Application.isPlaying)
                    UnityEditor.EditorUtility.SetDirty(this);
#endif
            }

            // Re-sync the change-tracking baseline on every enable (including after a domain reload across Play mode).
            // Without this, a reload resets the non-serialized tracker to null while m_Composite keeps its serialized value.
            // The very next OnValidate change can then accidentally match and skip the needed Rebuild().
            m_SubscribedComposite = m_Composite;

#if UNITY_EDITOR
            if (Application.isPlaying)
                bodyUpdate = 0;
#endif

            // Let a waiting dependent (an Auto Area/Constraint that found no pose) re-resolve now that this one exists.
            s_PoseCreated.Invoke(this);
        }

        /// <summary>
        /// Stops watching this pose's Transform.
        /// </summary>
        protected override void OnProviderDisable()
        {
            PhysicsWorld.UnregisterTransformChange(transform, this);
        }

        /// <summary>
        /// Subscribes to this pose's configuration assets.
        /// </summary>
        protected override void OnBeforeCreatePhysics() => SubscribeAssets();

        /// <summary>
        /// Unsubscribes from this pose's configuration assets.
        /// </summary>
        protected override void OnAfterDestroyPhysics() => UnsubscribeAssets();

        /// <summary>
        /// Whether an undo rebuilds this pose.
        /// </summary>
        /// <remarks>
        /// Returns true only when the body is already invalid, because the undo handler runs on every undo/redo including ones unrelated to this component, and a still-valid body must not be torn down just because something else was undone.
        /// </remarks>
        /// <returns>True to rebuild after an undo, false to leave the existing body alone.</returns>
        protected override bool NeedsUndoRebuild() => !m_Body.isValid;

        // Restores the callback target and the claiming composite.
        // A restored composite has to be picked up here, because its own claim on enable compares equal to the deleted one and changes nothing.
        private protected override bool RestoreReferencesAfterUndo()
        {
            var restored = PhysicsUndoReference.TryRestore(ref m_CallbackTarget);
            if (PhysicsUndoReference.TryRestore(ref m_Composite))
            {
                m_SubscribedComposite = m_Composite;
                restored = true;
            }

            return restored;
        }

        /// <summary>
        /// Creates this pose's body in the resolved world.
        /// </summary>
        /// <remarks>
        /// Creates no body at all when <see cref="compositeMode"/> is true: with no body, every area on this pose builds no shape of its own, and only supplies its geometry to the claiming composite instead.
        /// </remarks>
        /// <param name="world">World to create the body in.</param>
        protected override void OnCreatePhysics(PhysicsWorld world)
        {
            // Composite Mode: never create a body.
            // This pose only supplies its areas' geometry to a PhysicsAreaComposite's Pose layer.
            // Suppression is structural: with no body, every area on this pose builds no shape of its own (see PhysicsArea.TryGetRelativeMatrix).
            if (compositeMode)
                return;

            // A deleted definition asset leaves no definition to build from, so no body is created rather than one from the local definition the asset was shadowing.
            // Deleting the asset from the project while the body exists disables and re-enables this pose (see PhysicsAssetDeletionWatcher), which lands here.
            if (definitionAssetMissing)
                return;

            var def = activeDefinition;
            SeedPose(ref def, world);

            m_Body = PhysicsBody.Create(world: world, definition: def);
            if (m_Body.isValid)
            {
                m_Body.transformObject = transform;
                m_Body.userData = userData;
                m_Body.callbackTarget = resolvedCallbackTarget;
                m_OwnerKey = m_Body.SetOwner(this);

                // No WritePose here: the body was just seeded from the Transform, so the Transform is already authoritative.
                // Writing it back is redundant and nudges the rotation by ~1e-7 each create (the round-trip is not idempotent).

                BodyCreated?.Invoke(this);

#if UNITY_EDITOR
                PhysicsSelectableBridge.Created(this);
#endif
            }
        }

        /// <summary>
        /// Destroys this pose's body.
        /// </summary>
        protected override void OnDestroyPhysics() => DestroyBody();

        private void DestroyBody()
        {
            if (!m_Body.isValid)
                return;

            // Destroy-first: tear the body down, then notify.
            // Destroying a body cascades all attached shapes and joints (engine policy).
            // Dependents (areas, constraints) find their handles already invalid and skip their own destroy calls.
            // This is faster than notify-first (one cascade versus N engine calls).
            // It is safe because handles can be touched when invalid (a warning, never a crash).
            m_Body.Destroy(m_OwnerKey);
            m_Body = default;
            m_OwnerKey = 0;

            BodyDestroyed?.Invoke(this);
        }

        /// <summary>
        /// Restores this pose's own definition to its default value.
        /// </summary>
        protected override void OnProviderReset()
        {
            m_Definition = PhysicsBodyDefinition.defaultDefinition;
        }

        /// <summary>
        /// Returns the underlying body's own string representation.
        /// </summary>
        /// <returns>A short string identifying the pose's body, for logging and debugging.</returns>
        public override string ToString() => m_Body.ToString();

        #endregion

        // Drop every subscriber before code unloads; a stale delegate would otherwise reference a dead domain.
        [OnCodeUnloading]
        private static void OnCodeUnloading() => s_PoseCreated.Clear();

#if UNITY_EDITOR
        private void OnValidate()
        {
            // Authoring only: skip component-driven changes during play, unless the user has opted into play-mode pose authoring.
            // The inspector is greyed out when that is off, but this is the check that actually holds: the Debug inspector, an undo, and anything writing the serialized fields from script all bypass the editor and still land here.
            if (!PhysicsAuthoringAllowance.Allows(PhysicsAuthoringAllowance.Targets.Pose) || !isActiveAndEnabled)
                return;

            // Re-subscribe if the definition asset reference changed.
            if (m_SubscribedDefinitionAsset != m_DefinitionAsset)
            {
                UnsubscribeAssets();
                SubscribeAssets();
            }

            // A Composite Mode change needs a full rebuild: it either tears the body down or creates one, Apply alone would not notice.
            // Only a claim written straight to the field lands here, such as from the Debug inspector.
            // SetComposite keeps the record current itself, and an undo disables and re-enables the pose, which reads the restored claim.
            if (m_SubscribedComposite != m_Composite)
            {
                m_SubscribedComposite = m_Composite;
                Rebuild();
            }

            // Re-resolve the simulation/world (rebuilding the body when the world changed), then push the current definition.
            // ApplyDefinition no-ops without a body and is harmless after a rebuild.
            // A pose left with no body, other than one claimed by a composite, rebuilds instead, since there is nothing in place to update.
            // This is how a fixed definition asset slot, such as a new asset assigned after a deleted one, builds the body without the pose being re-enabled.
            // Rebuild also reconciles the world and its ownership, which is everything Apply would have done.
            if (!m_Body.isValid && !compositeMode)
                Rebuild();
            else
                Apply();
            ApplyDefinition();
        }
#endif

        /// <summary>
        /// Re-applies the definition to the live body in place, keeping it (and any attached shapes) alive without recreating it.
        /// </summary>
        /// <remarks>
        /// Applies the resolved <see cref="activeDefinition"/>.
        /// The body pose is taken from the Transform.
        /// During play the body's current linear velocity, angular velocity and awake state are kept rather than replaced by the authored values, so an apply does not disturb the running simulation.
        /// A body definition writes the full state, so calling this overwrites anything else changed directly on the <see cref="body"/> handle since the last apply.
        /// Builds the body when none exists, such as after a new definition asset replaces one that was deleted.
        /// Has no effect while the pose is disabled.
        /// </remarks>
        public void ApplyDefinition()
        {
            // With no body to write to, build one, which creates it from the current definition.
            // A disabled pose builds nothing, since a body built now would never be destroyed: its OnDisable has already run.
            // A pose claimed by a composite never has a body, so there is nothing to build.
            if (!m_Body.isValid)
            {
                if (isActiveAndEnabled && !compositeMode)
                    Rebuild();

                return;
            }

            var def = activeDefinition;
            SeedPose(ref def, m_Body.world);
            SeedMotion(ref def);

            m_Body.definition = def;
            m_Body.userData = userData;
            m_Body.callbackTarget = resolvedCallbackTarget;
        }

        // Set the live body's 2D pose (position and rotation in the world plane) and write it to the Unity Transform.
        // The Transform is the authoring source of truth; this is the 2D entry point for scripts and tooling.
        // Writing the pose does not raise a transform-change callback.
        // Has no effect when no body currently exists.
        internal void SetPose(PhysicsTransform pose)
        {
            if (!m_Body.isValid)
                return;

            m_Body.transform = pose;
            m_Body.WritePose();
        }

        // The callback target to actually dispatch to, which is never one of the package's own components.
        private MonoBehaviour dispatchTarget => PhysicsCallbackTarget.Dispatchable(m_CallbackTarget);

        // The native body callback target set on the body.
        // Off registers no target at all, so the engine reports nothing for this body.
        // Outside the editor, Bodies mode routes raw engine callbacks straight to the explicit target with no indirection.
        // In the editor, this component always intercepts instead (even in Bodies mode), so every mode's dispatch can be counted for the Info foldout.
        // Pose and Events always route through this component, which wraps the pose and relays to the interface target or the UnityEvent.
        private object resolvedCallbackTarget
        {
            get
            {
                if (callbackSource == CallbackSourceType.Off)
                    return null;

#if UNITY_EDITOR
                return this;
#else
                return callbackSource == CallbackSourceType.Bodies ? dispatchTarget : this;
#endif
            }
        }

        // Seed a definition's pose from the GameObject Transform, mapped through the world plane.
        private void SeedPose(ref PhysicsBodyDefinition def, PhysicsWorld world)
        {
            var plane = world.transformPlane;
            var custom = world.transformPlaneCustom;
            def.position = PhysicsMath.ToPosition2D(transform.position, plane, custom);
            def.rotation = PhysicsRotate.FromRadians(PhysicsMath.ToRotation2D(transform.rotation, plane, custom));
        }

        // Seed a definition's motion state from the live body while playing, so writing the definition leaves the simulation running as it was.
        // A definition write covers every property at once, which would otherwise replace the body's current motion with the authored values.
        // Outside play there is no motion to keep, so the authored values are used as-is.
        private void SeedMotion(ref PhysicsBodyDefinition def)
        {
            if (!Application.isPlaying)
                return;

            def.linearVelocity = m_Body.linearVelocity;
            def.angularVelocity = m_Body.angularVelocity;
            def.awake = m_Body.awake;
        }

        private void SubscribeAssets()
        {
            if (m_DefinitionAsset == null)
                return;

            m_DefinitionAsset.Changed += m_OnAssetChangedHandler ??= OnAssetChanged;
            m_SubscribedDefinitionAsset = m_DefinitionAsset;
        }

        // Move the subscription to the definition asset now in the slot, for an assignment from a script, which never reaches OnValidate.
        // Only an enabled pose is subscribed; a disabled one subscribes when it is next enabled.
        private void RefreshAssetSubscription()
        {
            if (!isActiveAndEnabled || m_SubscribedDefinitionAsset == m_DefinitionAsset)
                return;

            UnsubscribeAssets();
            SubscribeAssets();
        }

        private void UnsubscribeAssets()
        {
            if (m_SubscribedDefinitionAsset == null)
                return;

            m_SubscribedDefinitionAsset.Changed -= m_OnAssetChangedHandler;
            m_SubscribedDefinitionAsset = null;
        }

        private void OnAssetChanged()
        {
#if UNITY_EDITOR
            // Guard against a destroyed-but-still-subscribed pose (e.g. an undo/redo cascade).
            // ApplyDefinition touches the Transform via SeedPose, which throws on a dead component.
            if (this == null)
                return;

            // A shared definition asset was edited; this only fires in the Editor (from the asset's OnValidate).
            // Push it to the live body in place, in both edit and play mode.
            ApplyDefinition();
#endif
        }

        void PhysicsCallbacks.ITransformChangedCallback.OnTransformChanged(PhysicsEvents.TransformChangeEvent transformChangeEvent)
        {
            if (!isActiveAndEnabled || !m_Body.isValid)
                return;

            // The body follows the Transform changes selected by the filter, in both edit mode and play; the Transform is the source of pose truth.
            if ((transformChangeEvent.changeReason & m_TransformChangeReasons) == 0)
                return;

            var world = m_Body.world;
            var plane = world.transformPlane;
            var custom = world.transformPlaneCustom;

            m_Body.transform = new PhysicsTransform
            {
                position = PhysicsMath.ToPosition2D(transform.position, plane, custom),
                rotation = PhysicsRotate.FromRadians(PhysicsMath.ToRotation2D(transform.rotation, plane, custom))
            };

#if UNITY_EDITOR
            // Edit mode only: let authoring tools react to the move without polling (e.g. a constraint refreshing an auto value).
            if (!Application.isPlaying)
                TransformChanged?.Invoke(this);
#endif
        }

        // Body-update callback the engine delivers to this component when callbackSource is Pose or Events (and, in the editor only, Bodies too).
        // It wraps this pose in the pose-centric event, then dispatches to the interface target (Pose) or this component's UnityEvent (Events).
        // Explicit interface implementation: this is plumbing, not part of the public surface.
        // Outside the editor, Bodies mode never reaches this (the engine calls the explicit target directly; see resolvedCallbackTarget).
        void PhysicsCallbacks.IBodyUpdateCallback.OnBodyUpdate2D(PhysicsEvents.BodyUpdateEvent bodyUpdateEvent)
        {
#if UNITY_EDITOR
            // Editor-only: forward the untouched engine event to the raw target so its dispatch can still be counted.
            if (callbackSource == CallbackSourceType.Bodies)
            {
                if (dispatchTarget is PhysicsCallbacks.IBodyUpdateCallback rawTarget)
                {
                    rawTarget.OnBodyUpdate2D(bodyUpdateEvent);
                    bodyUpdate++;
                }

                return;
            }
#endif

            var poseEvent = new PhysicsPoseCallbacks.BodyUpdateEvent(this, bodyUpdateEvent);
            if (callbackSource == CallbackSourceType.Pose)
            {
                if (dispatchTarget is PhysicsPoseCallbacks.IBodyUpdateCallback target)
                {
                    target.OnBodyUpdate2D(poseEvent);
#if UNITY_EDITOR
                    bodyUpdate++;
#endif
                }
            }
            else
            {
                onBodyUpdate.Invoke(poseEvent);
#if UNITY_EDITOR
                bodyUpdate++;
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
            if (m_Body.isValid)
                m_Body.selectedDrawing = true;
        }

        // Only this pose's own body is disabled, never every body in the world: another package or a user script can be drawing objects this pose does not own.
        void IPhysicsSelectable.Deselect()
        {
            if (m_Body.isValid)
                m_Body.selectedDrawing = false;
        }

        #region Internal

#if UNITY_EDITOR
        // Raised in edit mode after the body follows a Transform change, so authoring tools can react without polling.
        // Editor and edit-mode only: in play mode a dynamic body moves every simulation step, and no authoring consumer needs it.
        internal event Action<PhysicsPose> TransformChanged;

        // Editor-only running total, bumped only when a callback is actually dispatched to a valid receiver, never merely received from the engine.
        // Reset when this pose enables in Play mode (see OnProviderEnable), and read by the inspector's Info foldout.
        internal int bodyUpdate;
#endif

        private PhysicsBody m_Body;
        private int m_OwnerKey;
        private PhysicsPoseDefinition m_SubscribedDefinitionAsset;

        // The Transform-change filter behind transformChangeReasons; deliberately not serialized so it always starts at the default.
        private PhysicsWorld.TransformChangeReason m_TransformChangeReasons = defaultTransformChangeReasons;

        // Cached handler delegate, created once on first subscribe and reused for every subscribe/unsubscribe.
        // A method-group subscribe or unsubscribe allocates a fresh delegate per call; this field makes that a one-time cost per component.
        private Action m_OnAssetChangedHandler;
        private PhysicsAreaComposite m_SubscribedComposite;

        [SerializeField] internal PhysicsUserData m_UserData;
        [SerializeField] internal CallbackSourceType m_CallbackSource = CallbackSourceType.Off;
        [SerializeField] internal MonoBehaviour m_CallbackTarget;
        [SerializeField] internal PhysicsPoseDefinition m_DefinitionAsset;
        [SerializeField] internal PhysicsBodyDefinition m_Definition = PhysicsBodyDefinition.defaultDefinition;

        // The composite that has claimed this pose, written only through SetComposite.
        // Serialized so it survives a reload and is in place before any area enables and looks for it.
        [SerializeField] internal PhysicsAreaComposite m_Composite;

        #endregion
    }
}
