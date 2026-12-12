using System;

using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// The base for a component that attaches something to an existing body, found from a nearby <see cref="PhysicsPose"/>, and follows that body as it comes and goes.
    /// Derive it only if you are creating physics objects yourself and want the pose found for you. To add physics shapes, derive <see cref="PhysicsArea"/> instead, which handles the geometry and the shapes as well.
    /// </summary>
    /// <remarks>
    /// The pose is found by searching this GameObject and its parents, or taken from a reference you assign. Nothing is built until a pose with a live body is there, and it is torn down again if that body goes away.
    /// A derived component is told to build in <see cref="OnCreatePhysics"/> and to tear down in <see cref="OnDestroyPhysics"/>, always as a pair, and asks for a rebuild through <see cref="Rebuild"/> or <see cref="RequestRebuild"/>.
    /// Whatever it creates belongs to it: this base never keeps track of it, so a derived component holds its own handles and destroys them itself.
    /// </remarks>
    [ExecuteAlways]
    public abstract class PhysicsPoseProvider : MonoBehaviour, IPhysicsRebuildable
    {
        /// <summary>
        /// How the owning pose is resolved.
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
            /// Uses <see cref="pose"/>.
            /// </remarks>
            Custom
        }

        /// <summary>
        /// Creates a pose-dependent component.
        /// </summary>
        /// <remarks>
        /// Derive from this class to build and own physics against a pose that something else supplies, such as shapes whose lifetime you manage yourself.
        /// Derive from <see cref="PhysicsArea"/> instead to author geometry, because an area turns one piece of geometry into shapes under one shape definition and rebuilds them all together.
        /// A derived class implements <see cref="OnCreatePhysics"/> and <see cref="OnDestroyPhysics"/>, and calls <see cref="Rebuild"/> when what it built is no longer current.
        /// </remarks>
        protected PhysicsPoseProvider() { }

        /// <summary>
        /// How the owning pose is found.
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
        /// The explicitly assigned owning pose.
        /// </summary>
        /// <remarks>
        /// Used only when <see cref="source"/> is <see cref="PoseSource.Custom"/>.
        /// Changing this needs a call to <see cref="Apply"/> to take effect.
        /// </remarks>
        public PhysicsPose pose
        {
            get => m_Pose;
            set => m_Pose = value;
        }

        /// <summary>
        /// The pose currently driving this component (the resolved Auto/Custom result), or null if none.
        /// </summary>
        public PhysicsPose resolvedPose => m_ResolvedPose;

        /// <summary>
        /// The body of the owning pose, or an invalid body when no pose is resolved or that pose has no body yet.
        /// </summary>
        /// <remarks>
        /// Valid from <see cref="OnCreatePhysics"/> through to <see cref="OnDestroyPhysics"/>, and invalid before the pose resolves or after teardown.
        /// A pose in composite mode never creates a body, so this stays invalid for one.
        /// See <see cref="PhysicsPose.body"/>.
        /// </remarks>
        protected PhysicsBody anchorBody => m_ResolvedPose != null ? m_ResolvedPose.body : default;

        /// <summary>
        /// Called to build this component's physics onto the body of the owning pose.
        /// </summary>
        /// <remarks>
        /// Create whatever physics objects the component needs here, such as shapes or joints. The body is guaranteed valid.
        /// Every call is paired with a later <see cref="OnDestroyPhysics"/>, and the base never tracks what was built, so the component keeps its own handles and destroys them itself.
        /// Called again after each <see cref="Rebuild"/>, and after an undo unless <see cref="NeedsUndoRebuild"/> returns false.
        /// </remarks>
        /// <param name="resolvedBody">Body of the owning pose to build onto.</param>
        protected abstract void OnCreatePhysics(PhysicsBody resolvedBody);

        /// <summary>
        /// Called to tear down whatever the matching build created.
        /// </summary>
        /// <remarks>
        /// The owning body might already be gone, because destroying a body cascades to its shapes and joints, so do not assume anything built is still valid.
        /// Drop the stored handles, or test each one with its own validity property before using it.
        /// See <see cref="OnCreatePhysics"/>.
        /// </remarks>
        protected abstract void OnDestroyPhysics();

        /// <summary>
        /// Called once when the component is enabled, before the first build.
        /// </summary>
        /// <remarks>
        /// Acquire resources that last for the whole enabled lifetime here, such as native containers or a registration for transform changes.
        /// Not called again on a rebuild or an undo, so anything an undo has to redo belongs in <see cref="OnBeforeCreatePhysics"/> instead.
        /// Paired with <see cref="OnProviderDisable"/>.
        /// </remarks>
        protected virtual void OnProviderEnable() { }

        /// <summary>
        /// Called once when the component is disabled, after its physics has been torn down.
        /// </summary>
        /// <remarks>
        /// Release whatever <see cref="OnProviderEnable"/> acquired. The physics is already gone by this point, so any storage backing it is safe to free.
        /// </remarks>
        protected virtual void OnProviderDisable() { }

        /// <summary>
        /// Called at the end of enabling, once the owning pose has resolved and the first build has run.
        /// </summary>
        /// <remarks>
        /// Use this for anything that only holds true after resolution, such as announcing the component to something that consumes it.
        /// </remarks>
        protected virtual void OnProviderEnableComplete() { }

        /// <summary>
        /// Called when the component is enabled and when an undo rebuilds it, before its physics is built.
        /// </summary>
        /// <remarks>
        /// Use this for state the build reads that an undo can change, such as a subscription to an asset the build reads.
        /// A call to <see cref="Rebuild"/>, such as when the owning pose's body changes, doesn't call this, so it doesn't run before every build.
        /// Paired with <see cref="OnAfterDestroyPhysics"/>. For resources that last the whole enabled lifetime use <see cref="OnProviderEnable"/> instead.
        /// </remarks>
        protected virtual void OnBeforeCreatePhysics() { }

        /// <summary>
        /// Called when the component is disabled and when an undo rebuilds it, after its physics has been torn down.
        /// </summary>
        /// <remarks>
        /// Runs after <see cref="OnDestroyPhysics"/>, so storage backing the destroyed physics is still valid here.
        /// A call to <see cref="Rebuild"/> doesn't call this, so it doesn't run after every teardown.
        /// Paired with <see cref="OnBeforeCreatePhysics"/>.
        /// </remarks>
        protected virtual void OnAfterDestroyPhysics() { }

        /// <summary>
        /// Whether an undo rebuilds this component.
        /// </summary>
        /// <remarks>
        /// Returns true by default, so an undo always rebuilds. Override it to return false when the component's physics cannot be affected by the undone change, which avoids a rebuild that would achieve nothing.
        /// </remarks>
        /// <returns>True to rebuild after an undo, false to leave the existing physics alone.</returns>
        protected virtual bool NeedsUndoRebuild() => true;

        // Swaps each of this component's references to a deleted object for the object an undo restored, returning true when any changed.
        // Covers the Custom pose; a derived component adds its own references and includes the base.
        // See PhysicsUndoReference for why a reference needs restoring.
        private protected virtual bool RestoreReferencesAfterUndo() => PhysicsUndoReference.TryRestore(ref m_Pose);

        /// <summary>
        /// The title of the inspector section holding this component's own fields.
        /// </summary>
        /// <remarks>
        /// Only used for a component with no inspector of its own, where the fields it declares are gathered into one section.
        /// Override it when a more specific word fits what those fields describe.
        /// Return raw English, because the inspector localizes it where it is shown.
        /// </remarks>
        protected internal virtual string propertiesSectionTitle => "Properties";

        /// <summary>
        /// Called when the component is reset, to restore its own serialized fields to their defaults.
        /// </summary>
        /// <remarks>
        /// The base restores its own fields and rebuilds around this call, so only the derived component's fields need handling here.
        /// </remarks>
        protected virtual void OnProviderReset() { }

        // Editor-add default.
        // Resets the base's own knowledge (discovers the owning pose for the default Auto source), lets the subclass reset via OnProviderReset, then rebuilds.
        private void Reset()
        {
            // Cheap same-GameObject / parent discovery of the owning pose.
            if (pose == null)
                pose = GetComponentInParent<PhysicsPose>();

            OnProviderReset();

            // Seed the project's component defaults before rebuilding, so the live physics reflects the seeded values.
            PhysicsComponentDefaultsHook.apply?.Invoke(this);

            // Unity reverts serialized fields before calling Reset but skips the OnValidate rebuild.
            // Rebuild here unconditionally so the live physics reflects the reset state.
            ResolveAndSubscribePose();
            Rebuild();
        }

        private void OnEnable()
        {
            // Pre-create the waiting-state handler: its first use is otherwise mid-teardown (a dying pose briefly puts its dependents into the waiting state),
            // which would put the one-time delegate creation into the destroy path instead of here.
            m_OnAnyPoseCreatedHandler ??= OnAnyPoseCreated;

            OnProviderEnable();
            OnBeforeCreatePhysics();

            // Resolve the pose (per Source), subscribe to it, and build unconditionally on enable.
            ResolveAndSubscribePose();
            Rebuild();

#if UNITY_EDITOR
            // Let an inspector re-evaluate: a failed build above raises no create/destroy event.
            EnabledChanged?.Invoke();
#endif

            OnProviderEnableComplete();
        }

        private void OnDisable()
        {
            DestroyPhysicsInternal();
            UnsubscribePose();
            SetWaitingForPose(false);
            // Keep m_ResolvedPose: re-enable re-resolves it, and Unity reads a destroyed pose back as null, so there is nothing to clear.
            OnAfterDestroyPhysics();
            OnProviderDisable();

#if UNITY_EDITOR
            // Disabled now: let an inspector re-evaluate (no create/destroy event fires when none existed).
            EnabledChanged?.Invoke();
#endif
        }

        // Undo restores the component as data but does not re-run OnEnable, so the live physics is gone.
        // Re-subscribe and rebuild, mirroring OnEnable after a teardown.
        // The once-per-enable resource setup (OnProviderEnable/Disable) is not re-run; it is unaffected by undo.
        // References to objects the undo restored are picked up first, and picking one up always rebuilds, since the physics was built without it.
        void IPhysicsRebuildable.RebuildAfterUndo()
        {
            var restored = RestoreReferencesAfterUndo();
            if (!isActiveAndEnabled || (!restored && !NeedsUndoRebuild()))
                return;

            var previousPose = m_ResolvedPose;

            DestroyPhysicsInternal();
            UnsubscribePose();
            OnAfterDestroyPhysics();

            OnBeforeCreatePhysics();
            ResolveAndSubscribePose();
            Rebuild();

            if (m_ResolvedPose != previousPose)
                OnResolvedPoseChanged(previousPose);

            OnRebuiltAfterUndo();
        }

        // Called at the end of an undo rebuild, for work an enable does that the rebuild does not repeat.
        private protected virtual void OnRebuiltAfterUndo() { }

        /// <summary>
        /// Re-resolves the owning pose, updates the subscription, and rebuilds only when the resolved body changed.
        /// </summary>
        /// <remarks>
        /// Resolved from <see cref="source"/>: for Auto, searches this GameObject and its parents; for Custom, uses the assigned <see cref="pose"/>.
        /// Runs on enable and on a source change; also exposed for the inspector's Refresh button and scripts.
        /// </remarks>
        public void Apply()
        {
            var previousPose = m_ResolvedPose;
            ResolveAndSubscribePose();

            // Rebuild only when there is no current physics or the resolved body no longer matches the built one.
            // When the body is unchanged, the existing physics (and every dependent) survives untouched.
            var body = anchorBody;
            if (!m_BuiltBody.isValid || m_BuiltBody != body)
                Rebuild();

            if (m_ResolvedPose != previousPose)
                OnResolvedPoseChanged(previousPose);
        }

        // Re-resolve the owning pose (per Source) and update the subscription, without rebuilding.
        private void ResolveAndSubscribePose()
        {
            var resolved = ResolvePose();

            // Keep the resolved pose in sync unconditionally.
            // The subscription is a separate concern; it is only updated when the pose changes.
            // Gating m_ResolvedPose on the subscription check was the undo bug.
            // After an undo, m_SubscribedPose can already equal the resolved pose, skipping the branch.
            // That leaves m_ResolvedPose stale, so the component reports "no pose" despite resolving one.
            m_ResolvedPose = resolved;

            if (m_SubscribedPose != resolved)
            {
                UnsubscribePose();
                SubscribePose();
            }

            // An unresolved Auto source waits for the next PhysicsPose to appear anywhere, instead of staying silently unresolved
            // until something explicitly calls Apply. Custom, or an Auto that already resolved, needs no such wait.
            SetWaitingForPose(source == PoseSource.Auto && resolved == null);
        }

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
        // ResolveAndSubscribePose unsubscribes automatically once this succeeds (see SetWaitingForPose).
        private void OnAnyPoseCreated(PhysicsPose createdPose)
        {
            if (this == null)
                return;

            Apply();
        }

        // Resolve the owning pose: the explicit reference for Custom, else searched upward (includeInactive: true).
        // The lookup falls back to the serialized pose field to handle a post-undo edge case.
        // Right after an undo, a just-restored pose is briefly absent from its GameObject's component list.
        // A serialized reference re-resolves with undo, so pose still points at it.
        // The successful lookup is cached back into pose to keep that fallback current.
        // The fallback only stands in for a pose still on this GameObject or a parent, so a component moved out of its pose's hierarchy resolves no pose.
        private PhysicsPose ResolvePose()
        {
            if (source == PoseSource.Custom)
                return pose;

            var found = GetComponentInParent<PhysicsPose>(includeInactive: true);
            if (found != null)
            {
                pose = found;
                return found;
            }

            return pose != null && transform.IsChildOf(pose.transform) ? pose : null;
        }

        /// <summary>
        /// Tears down this component's physics and builds it again.
        /// </summary>
        /// <remarks>
        /// Call this when what the component built is no longer current, for instance after a change to whatever it derives its physics from.
        /// Nothing is built when no pose is resolved or that pose has no valid body, so the call is safe at any time.
        /// The physics objects are destroyed and created before the call returns.
        /// </remarks>
        protected void Rebuild()
        {
            DestroyPhysicsInternal();

            var body = anchorBody;
            if (m_ResolvedPose == null || !body.isValid)
                return;

            OnCreatePhysics(body);
            m_BuiltBody = body;
        }

        // Tear down the subclass physics and forget the body it was built on.
        private void DestroyPhysicsInternal()
        {
            OnDestroyPhysics();
            m_BuiltBody = default;
        }

        /// <summary>
        /// Tears down this component's physics and builds it again, the same as <see cref="Rebuild"/>.
        /// </summary>
        /// <remarks>
        /// The physics objects are destroyed and created before the call returns.
        /// </remarks>
        protected void RequestRebuild() => Rebuild();

        private void SubscribePose()
        {
            if (m_ResolvedPose == null)
                return;

            m_ResolvedPose.BodyCreated += m_OnBodyCreatedHandler ??= OnBodyCreated;
            m_ResolvedPose.BodyDestroyed += m_OnBodyDestroyedHandler ??= OnBodyDestroyed;
            m_ResolvedPose.EnabledChanged += m_OnPoseEnabledChangedHandler ??= OnPoseEnabledChanged;
            m_SubscribedPose = m_ResolvedPose;
        }

        private void UnsubscribePose()
        {
            if (m_SubscribedPose == null)
                return;

            m_SubscribedPose.BodyCreated -= m_OnBodyCreatedHandler;
            m_SubscribedPose.BodyDestroyed -= m_OnBodyDestroyedHandler;
            m_SubscribedPose.EnabledChanged -= m_OnPoseEnabledChangedHandler;
            m_SubscribedPose = null;
        }

        // The owning body was (re)created: rebuild.
        // Guard against a destroyed-but-still-subscribed component during an undo/redo cascade.
        // Rebuild touches this Transform, which would throw once the component is destroyed.
        private void OnBodyCreated(PhysicsPose createdPose)
        {
            if (this == null)
                return;

            Rebuild();
        }

        // The owning body was destroyed: tear down.
        // The engine has already cascaded our attached physics away.
        // When our Auto pose is the one going away (disabled or destroyed), drop it and wait for a replacement.
        // GetComponentInParent still returns the pose mid-teardown, so a plain re-resolve would keep the dead pose and never enter the waiting state.
        // A Custom reference stays subscribed so its own pose re-enabling reconnects it.
        private void OnBodyDestroyed(PhysicsPose destroyedPose)
        {
            if (this == null)
                return;

            DestroyPhysicsInternal();

            if (source == PoseSource.Auto && destroyedPose == m_ResolvedPose && (destroyedPose == null || !destroyedPose.isActiveAndEnabled))
            {
                UnsubscribePose();
                m_ResolvedPose = null;
                SetWaitingForPose(true);
            }
        }

        // The resolved pose was enabled or disabled.
        // A pose in Composite Mode never has a body, so its enable raises no body event, and this is the only signal that it is back.
        // Guard against a destroyed-but-still-subscribed component during an undo/redo cascade.
        private void OnPoseEnabledChanged()
        {
            if (this == null)
                return;

            OnResolvedPoseEnabledChanged();
        }

        // Called when the resolved pose is enabled or disabled, after the pose has finished its own enable or disable.
        // Areas override this to announce themselves to the composite claiming the pose, since disabling only the pose leaves them enabled.
        internal virtual void OnResolvedPoseEnabledChanged() { }

        // Called when Apply or an undo rebuild resolves a different pose than before, after the physics has been rebuilt on it.
        // Not called on enable, which resolves the pose as part of the enable itself.
        // Areas override this to move between the composites claiming the previous and the new pose, since a composite only learns about its areas as they announce themselves.
        internal virtual void OnResolvedPoseChanged(PhysicsPose previousPose) { }

        #region Internal

#if UNITY_EDITOR
        // Raised after OnEnable/OnDisable so an inspector can re-evaluate state that has no physics event.
        // Enabling a component whose pose has no body builds nothing silently (no create/destroy callback).
        internal event Action EnabledChanged;
#endif

        // The pose this component is subscribed to (its body create/destroy events); updated only when the resolved pose changes.
        private PhysicsPose m_SubscribedPose;
        private PhysicsPose m_ResolvedPose;

        // The body the current physics was built on (invalid when nothing is built).
        // Lets Apply keep the existing physics when the resolved body is unchanged.
        private PhysicsBody m_BuiltBody;

        // Cached handler delegates, created once on first subscribe and reused for every subscribe/unsubscribe.
        // A method-group subscribe or unsubscribe allocates a fresh delegate per call; these fields make that a one-time cost per component.
        private Action<PhysicsPose> m_OnAnyPoseCreatedHandler;
        private Action<PhysicsPose> m_OnBodyCreatedHandler;
        private Action<PhysicsPose> m_OnBodyDestroyedHandler;
        private Action m_OnPoseEnabledChangedHandler;

        // Whether this component is currently subscribed to PhysicsPose.PoseCreated, waiting for an Auto pose to appear.
        private bool m_WaitingForPose;

        [SerializeField] internal PoseSource m_Source = PoseSource.Auto;
        [SerializeField] internal PhysicsPose m_Pose;

        #endregion
    }
}
