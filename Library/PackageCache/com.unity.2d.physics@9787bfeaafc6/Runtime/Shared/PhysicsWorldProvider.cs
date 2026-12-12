using System;

using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// The base for a component that creates something in a physics world and keeps it alive, which in practice means a body. <see cref="PhysicsPose"/> is the built-in one.
    /// Derive it only if you are creating physics objects yourself. To give a GameObject a body, use <see cref="PhysicsPose"/> instead, and to add shapes to an existing body use <see cref="PhysicsArea"/>.
    /// </summary>
    /// <remarks>
    /// Which world it works in comes from <see cref="source"/>: either the default world that always exists, or a named <see cref="PhysicsSimulationWorld"/> asset. With a named asset this component keeps that world alive, creating it when needed and letting it go when disabled.
    /// A derived component is told to build in <see cref="OnCreatePhysics"/> and to tear down in <see cref="OnDestroyPhysics"/>, always as a pair, and asks for a rebuild through <see cref="Rebuild"/> or <see cref="RequestRebuild"/>.
    /// Whatever it creates belongs to it: this base never keeps track of it, so a derived component holds its own handles and destroys them itself.
    /// </remarks>
    [ExecuteAlways]
    public abstract class PhysicsWorldProvider : MonoBehaviour, IPhysicsRebuildable
    {
        /// <summary>
        /// How this component chooses the world its physics is built in.
        /// </summary>
        /// <remarks>
        /// See <see cref="simulationWorld"/>.
        /// </remarks>
        public enum SimulationSource
        {
            /// <summary>
            /// The default world.
            /// </summary>
            DefaultWorld,

            /// <summary>
            /// The world identified by an assigned Simulation World asset.
            /// </summary>
            /// <remarks>
            /// The component owns this world: it is created on demand and released on disable.
            /// See <see cref="simulationWorld"/>.
            /// </remarks>
            SimulationWorld
        }

        /// <summary>
        /// How this component chooses its world: the default world, or a Simulation World asset.
        /// </summary>
        /// <remarks>
        /// Changing this does not take effect until you call <see cref="Apply"/>.
        /// </remarks>
        public SimulationSource source
        {
            get => m_Source;
            set => m_Source = value;
        }

        /// <summary>
        /// The world-identity asset used when <see cref="source"/> is <see cref="SimulationSource.SimulationWorld"/>.
        /// </summary>
        /// <remarks>
        /// The component owns this world while enabled, creating it on demand if no other owner has it yet and releasing it on disable.
        /// Assigning a non-null value while <see cref="source"/> is not <see cref="SimulationSource.SimulationWorld"/> throws; clearing to null is always allowed.
        /// Changing this does not take effect until you call <see cref="Apply"/>.
        /// </remarks>
        public PhysicsSimulationWorld simulationWorld
        {
            get => m_SimulationWorld;
            set
            {
                if (value != null)
                    PhysicsSourceGuard.Require(source == SimulationSource.SimulationWorld, nameof(simulationWorld), nameof(source), nameof(SimulationSource.SimulationWorld));
                m_SimulationWorld = value;
            }
        }

        /// <summary>
        /// The world this component resolves to, or an invalid world when none is available.
        /// </summary>
        public PhysicsWorld resolvedWorld => TryResolveWorld(out var world) ? world : default;

        /// <summary>
        /// Called to build this component's physics in the resolved world.
        /// </summary>
        /// <remarks>
        /// Create whatever physics objects the component needs here, such as a body. The world is guaranteed valid.
        /// Every call is paired with a later <see cref="OnDestroyPhysics"/>, and the base never tracks what was built, so the component keeps its own handles and destroys them itself.
        /// Called again after each <see cref="Rebuild"/>, and after an undo unless <see cref="NeedsUndoRebuild"/> returns false.
        /// </remarks>
        /// <param name="world">World to build the physics in.</param>
        protected abstract void OnCreatePhysics(PhysicsWorld world);

        /// <summary>
        /// Called to tear down whatever the matching build created.
        /// </summary>
        /// <remarks>
        /// The world might already be gone, because destroying a world cascades to everything inside it, so do not assume anything built is still valid.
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
        /// Called when the component is enabled and when an undo rebuilds it, before its physics is built.
        /// </summary>
        /// <remarks>
        /// Use this for state the build reads that an undo can change, such as a subscription to an asset the build reads.
        /// A call to <see cref="Rebuild"/>, such as when the resolved world changes, doesn't call this, so it doesn't run before every build.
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
        // See PhysicsUndoReference for why a reference needs restoring.
        private protected virtual bool RestoreReferencesAfterUndo() => false;

        /// <summary>
        /// Called when the component is reset, to restore its own serialized fields to their defaults.
        /// </summary>
        /// <remarks>
        /// The base restores its own fields around this call, so only the derived component's fields need handling here.
        /// </remarks>
        protected virtual void OnProviderReset() { }

        // Editor-add default.
        // Resets the base's own fields to the default world, lets the subclass reset its own, then seeds the project's component defaults (edit mode only; the hook is null in a player).
        private void Reset()
        {
            m_Source = SimulationSource.DefaultWorld;
            m_SimulationWorld = null;

            OnProviderReset();

            PhysicsComponentDefaultsHook.apply?.Invoke(this);
        }

        private void OnEnable()
        {
            SubscribeRegistry();
            OnProviderEnable();
            OnBeforeCreatePhysics();

            Rebuild();

            // Let listeners re-evaluate: a failed build above raises no create/destroy event.
            EnabledChanged?.Invoke();
        }

        private void OnDisable()
        {
            DestroyPhysicsInternal();
            OnAfterDestroyPhysics();
            ReleaseWorld();
            OnProviderDisable();
            UnsubscribeRegistry();

            // Disabled now: let listeners re-evaluate (no create/destroy event fires when none existed).
            EnabledChanged?.Invoke();
        }

        // Undo restores the component as data but does not re-run OnEnable, so the live physics may be gone.
        // Re-subscribe and rebuild as OnEnable does, but skip the once-per-enable OnProviderEnable/Disable setup, which is unaffected by undo.
        // References to objects the undo restored are picked up first, and picking one up always rebuilds, since the physics was built without it.
        void IPhysicsRebuildable.RebuildAfterUndo()
        {
            var restored = RestoreReferencesAfterUndo();
            if (!isActiveAndEnabled || (!restored && !NeedsUndoRebuild()))
                return;

            UnsubscribeRegistry();
            DestroyPhysicsInternal();
            OnAfterDestroyPhysics();

            SubscribeRegistry();
            OnBeforeCreatePhysics();
            Rebuild();
        }

        /// <summary>
        /// Re-resolves the world and rebuilds only when the resolved world changed.
        /// </summary>
        /// <remarks>
        /// Resolves from <see cref="source"/> and <see cref="simulationWorld"/>.
        /// Existing physics in the same world is left untouched, so dependents built onto it survive.
        /// Call this after changing <see cref="source"/> or <see cref="simulationWorld"/> at runtime.
        /// Has no effect while the component is disabled or its GameObject is inactive; enabling it builds the physics from the current settings.
        /// </remarks>
        public void Apply()
        {
            // A disabled component builds nothing: physics built now would never be destroyed, since a component already disabled never runs OnDisable again, even when destroyed.
            if (!isActiveAndEnabled)
                return;

            // Rebuild when ownership must move (a source or asset switch) or when the resolved world changed; Rebuild reconciles ownership through AcquireWorld.
            if (m_Owned != desiredOwnedAsset || !m_BuiltWorld.isValid || !TryResolveWorld(out var world) || m_BuiltWorld != world)
                Rebuild();
        }

        // The asset whose world this component must keep alive, or null when it keeps none alive.
        // A component in a preview scene owns nothing: its world belongs to that scene and is never one of the user's.
        private PhysicsSimulationWorld desiredOwnedAsset =>
            m_Source == SimulationSource.SimulationWorld && !TryGetPreviewWorld(out _) ? m_SimulationWorld : null;

        // Ask the editor whether this component sits in a preview scene, such as a Prefab open in Prefab Mode, and must build in a world of its own.
        // Always false in a player and for anything outside a preview scene, where the hook is null or declines.
        private bool TryGetPreviewWorld(out PhysicsWorld world)
        {
            var hook = PhysicsPreviewWorldHook.tryGetPreviewWorld;
            if (hook != null)
                return hook(this, m_Source == SimulationSource.SimulationWorld ? m_SimulationWorld : null, out world);

            world = default;
            return false;
        }

        // Read the world the physics should live in, without changing ownership.
        // Default World always resolves to the default world.
        // Simulation World resolves to the assigned asset's live world.
        // An unassigned asset resolves to nothing, matching every other unresolved dependency (e.g. an unassigned pose): no body is built until it is.
        private bool TryResolveWorld(out PhysicsWorld world)
        {
            // A component authored in a preview scene builds in that scene's own world, never in the one it names, so a prefab being edited cannot touch the user's worlds.
            // An invalid world here resolves to nothing rather than falling back, which would defeat the isolation.
            if (TryGetPreviewWorld(out world))
                return world.isValid;

            switch (m_Source)
            {
                case SimulationSource.SimulationWorld:
                    if (m_SimulationWorld != null)
                        return PhysicsWorldRegistry.TryGetWorld(m_SimulationWorld, out world);

                    world = default;
                    return false;

                default:
                    world = PhysicsWorld.defaultWorld;
                    return true;
            }
        }

        // Own the world this component is responsible for keeping alive, creating it on demand if no other owner has yet.
        // Only the Simulation World source owns a world; Default World needs no owner, and neither does anything in a preview scene.
        // Releases a previously-owned world when the owned asset changed (a source switch or a new asset), and re-asserts the hold (idempotent) when it has not, which recreates a world a registry teardown dropped.
        private void AcquireWorld()
        {
            var asset = desiredOwnedAsset;

            if (m_Owned == asset)
            {
                if (asset != null)
                    PhysicsWorldRegistry.AcquireOwner(asset, this);

                return;
            }

            ReleaseWorld();

            if (asset != null)
            {
                PhysicsWorldRegistry.AcquireOwner(asset, this);
                m_Owned = asset;
            }
        }

        // Release the world this component currently owns, destroying it when this was its last owner.
        private void ReleaseWorld()
        {
            if (m_Owned == null)
                return;

            PhysicsWorldRegistry.ReleaseOwner(m_Owned, this);
            m_Owned = null;
        }

        /// <summary>
        /// Tears down this component's physics and builds it again.
        /// </summary>
        /// <remarks>
        /// Call this when what the component built is no longer current, for instance after a change to whatever it derives its physics from.
        /// Nothing is built when the resolved world is not alive yet, so the call is safe at any time.
        /// The physics objects are destroyed and created before the call returns.
        /// </remarks>
        protected void Rebuild()
        {
            // Guarded against re-entrancy: AcquireWorld can create or destroy a world, which raises the registry's changed event synchronously and re-enters Apply on this same component.
            // The outer call completes the acquire and the single build; a nested rebuild is skipped, so the physics is built exactly once.
            if (m_Rebuilding)
                return;

            m_Rebuilding = true;
            try
            {
                DestroyPhysicsInternal();
                AcquireWorld();

                if (!TryResolveWorld(out var world))
                {
                    // The resolved world is not alive yet (no asset assigned, or the assigned asset has no world created).
                    // This is a recoverable not-ready state, not an error: the physics is created once the world appears (OnWorldsChanged).
                    // Do not log; standard inspector edits must not spam the console.
                    return;
                }

                OnCreatePhysics(world);
                m_BuiltWorld = world;
            }
            finally
            {
                m_Rebuilding = false;
            }
        }

        /// <summary>
        /// Tears down this component's physics and builds it again, the same as <see cref="Rebuild"/>.
        /// </summary>
        /// <remarks>
        /// The physics objects are destroyed and created before the call returns.
        /// </remarks>
        protected void RequestRebuild() => Rebuild();

        // Tear down the subclass physics and forget the world it was built in.
        private void DestroyPhysicsInternal()
        {
            OnDestroyPhysics();
            m_BuiltWorld = default;
        }

        // Follow the live worlds: when any world appears or disappears, re-resolve and rebuild only if this component's resolved world changed.
        // This covers an owned world being torn down or recreated by another owner.
        private void SubscribeRegistry()
        {
            PhysicsWorldRegistry.changed += m_OnWorldsChangedHandler ??= OnWorldsChanged;
            m_SubscribedRegistry = true;
        }

        private void UnsubscribeRegistry()
        {
            if (!m_SubscribedRegistry)
                return;

            PhysicsWorldRegistry.changed -= m_OnWorldsChangedHandler;
            m_SubscribedRegistry = false;
        }

        // The set of live worlds changed; follow it, but only rebuild when this component's own resolved world actually changed.
        // Skip while disabled: OnDisable releases this component's world, which raises this event before UnsubscribeRegistry runs, and a rebuild here would re-acquire the world we are releasing.
        // Also guards against a destroyed-but-still-subscribed component during an undo/redo cascade.
        private void OnWorldsChanged()
        {
            if (this == null || !isActiveAndEnabled)
                return;

            Apply();
        }

        #region Internal

        // Raised after OnEnable/OnDisable so a listener can re-evaluate state that has no physics event: an inspector, or a composite watching a referenced pose.
        // Enabling a component whose resolved world is not alive yet builds nothing silently (no create/destroy callback), and a Composite-Mode pose never has a body at all, so those cases need this signal to be noticed.
        internal event Action EnabledChanged;

        // Whether this component is subscribed to the world registry's changed event.
        private bool m_SubscribedRegistry;

        // The world the current physics was built in (invalid when nothing is built).
        // Lets Apply keep the existing physics when the resolved world is unchanged.
        private PhysicsWorld m_BuiltWorld;

        // Set while Rebuild is running, so a registry changed event it triggers (creating or destroying a world) cannot re-enter and build a second time.
        private bool m_Rebuilding;

        // Cached handler delegates, created once on first subscribe and reused for every subscribe/unsubscribe.
        // A method-group subscribe or unsubscribe allocates a fresh delegate per call; these fields make that a one-time cost per component.
        private Action m_OnWorldsChangedHandler;

        // The asset whose world this component currently owns, or null when it owns nothing.
        // Tracked separately from m_SimulationWorld so a changed reference (or a source switch) releases the world it actually acquired, not the new one.
        private PhysicsSimulationWorld m_Owned;

        [SerializeField] internal SimulationSource m_Source = SimulationSource.DefaultWorld;
        [SerializeField] internal PhysicsSimulationWorld m_SimulationWorld;

        #endregion
    }
}
