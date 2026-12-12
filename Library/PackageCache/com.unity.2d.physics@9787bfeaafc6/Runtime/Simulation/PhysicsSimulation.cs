using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Keeps one named physics world alive for as long as this component is enabled.
    /// You often do not need it: a <see cref="PhysicsPose"/> set to the default world uses a world that always exists, and a pose pointed at a named world brings that world to life by itself. Add this component when you want a named world to exist whether or not anything is currently in it, or to keep a world across scene loads.
    /// </summary>
    /// <remarks>
    /// Which world it keeps alive comes from the <see cref="PhysicsSimulationWorld"/> asset in <see cref="simulationWorld"/>. With no asset assigned the component does nothing.
    /// Several components, and any pose pointing at the same asset, share the one world that asset names. It is created when the first of them is enabled and destroyed when the last is disabled, so nothing has to own it exclusively.
    /// Nothing reaches the world through this component: a pose finds the same world through the asset instead. Read <see cref="world"/> if you want the live world from here.
    /// </remarks>
    [DisallowMultipleComponent]
    [ExecuteAlways]
    [DefaultExecutionOrder(PhysicsExecutionOrder.Simulation)]
    [AddComponentMenu("Physics 2D (Core)/Physics Simulation", 10)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsSimulation.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsSimulation : MonoBehaviour, IPhysicsRebuildable, PhysicsCallbacks.ITransformChangedCallback
    {
        /// <summary>
        /// The world this component keeps alive while enabled.
        /// </summary>
        /// <remarks>
        /// When empty, the component owns nothing and has no effect.
        /// Changing this while enabled releases the previous world and acquires the new one.
        /// </remarks>
        public PhysicsSimulationWorld simulationWorld
        {
            get => m_SimulationWorld;
            set
            {
                if (m_SimulationWorld == value)
                    return;

                m_SimulationWorld = value;

                if (isActiveAndEnabled)
                    Reconcile();
            }
        }

        /// <summary>
        /// Keeps this GameObject alive across every scene load, instead of only for the lifetime of the scene it's in.
        /// </summary>
        /// <remarks>
        /// Only takes effect on a root GameObject (one with no parent), since that is the only kind Unity allows to persist this way; it does nothing on any other GameObject.
        /// Moving this GameObject under a parent afterwards ends its persistence, so this is cleared back to false whenever that happens.
        /// This affects the whole GameObject, not just this component: everything else on it persists too.
        /// It has no effect while the component is being edited inside a Prefab, which Unity keeps in a scene of its own that the Prefab must stay in.
        /// </remarks>
        public bool persistAcrossScenes
        {
            get => m_PersistAcrossScenes;
            set
            {
                m_PersistAcrossScenes = value;

                if (isActiveAndEnabled)
                    ApplyPersistence();
            }
        }

        /// <summary>
        /// The live world this component currently keeps alive, or an invalid world when disabled, when no asset is assigned, or while the component is being edited inside a Prefab.
        /// </summary>
        public PhysicsWorld world
        {
            get
            {
                // A component in a Prefab open in Prefab Mode keeps no world alive, so it reports none rather than the world of the same name outside the Prefab.
                if (PhysicsPreviewWorldHook.IsPreviewSceneObject(this))
                    return default;

                return PhysicsWorldRegistry.TryGetWorld(m_SimulationWorld, out var live) ? live : default;
            }
        }

        private void OnEnable()
        {
            PhysicsWorld.RegisterTransformChange(transform, this);
            Acquire();
            ApplyPersistence();
        }

        private void OnDisable()
        {
            Release();
            PhysicsWorld.UnregisterTransformChange(transform, this);
        }

        void PhysicsCallbacks.ITransformChangedCallback.OnTransformChanged(PhysicsEvents.TransformChangeEvent transformChangeEvent)
        {
            if ((transformChangeEvent.changeReason & PhysicsWorld.TransformChangeReason.ParentHierarchy) == 0)
                return;

            ApplyPersistence();
        }

        // Undo restores the component as data but does not re-run OnEnable, so the ownership bookkeeping can be out of step with the serialized asset.
        // Reconcile brings the acquired world back in line: release a stale one, acquire the current one.
        void IPhysicsRebuildable.RebuildAfterUndo()
        {
            if (!isActiveAndEnabled)
                return;

            Reconcile();
            ApplyPersistence();
        }

        private void OnValidate()
        {
            // Authoring only: an inspector edit to the asset reconciles ownership, and never during play.
            // Acquiring or releasing creates/destroys a world, so a live change is always deferred to the runtime API.
            if (Application.isPlaying)
                return;

            if (!isActiveAndEnabled)
                return;

            Reconcile();
            ApplyPersistence();
        }

        // Acquire the referenced world (creating it if this is its first owner) and remember which asset we acquired.
        // A component authored in a preview scene, which in practice means a Prefab open in Prefab Mode, owns nothing: creating or keeping alive the world it names would reach straight into the user's worlds from a Prefab being edited.
        // Nothing is lost by that: the scene's own preview world is created on demand by whatever builds in it.
        private void Acquire()
        {
            if (m_SimulationWorld == null || PhysicsPreviewWorldHook.IsPreviewSceneObject(this))
                return;

            PhysicsWorldRegistry.AcquireOwner(m_SimulationWorld, this);
            m_Owned = m_SimulationWorld;
        }

        // Release the world we previously acquired (destroying it if this was its last owner).
        private void Release()
        {
            if (m_Owned == null)
                return;

            PhysicsWorldRegistry.ReleaseOwner(m_Owned, this);
            m_Owned = null;
        }

        // Bring the acquired world in line with the referenced asset: a no-op when they already match.
        private void Reconcile()
        {
            if (m_Owned == m_SimulationWorld)
                return;

            Release();
            Acquire();
        }

        // Bring persistence in line with where this GameObject sits in the hierarchy.
        // Only a root GameObject can persist, so anything with a parent clears the option rather than keeping a value that cannot take effect.
        // On a root while playing, move the GameObject into the persistent scene; safe to call more than once, since that is a no-op once it is already there.
        // A Prefab being edited is the exception, and never persists at all.
        private void ApplyPersistence()
        {
            if (transform.parent != null)
            {
                m_PersistAcrossScenes = false;
                return;
            }

            // A Prefab open in Prefab Mode is a root of the preview scene Unity gives it, so persisting it would move the Prefab out of that scene and leave Prefab Mode showing nothing.
            if (PhysicsPreviewWorldHook.IsPreviewSceneObject(this))
                return;

            if (Application.isPlaying && m_PersistAcrossScenes)
                DontDestroyOnLoad(gameObject);
        }

        #region Internal

        // The asset whose world this component currently holds an owner reference on; null when it owns nothing.
        // Tracked separately from m_SimulationWorld so a changed reference releases the world it actually acquired, not the new one.
        private PhysicsSimulationWorld m_Owned;

        [SerializeField] internal PhysicsSimulationWorld m_SimulationWorld;
        [SerializeField] internal bool m_PersistAcrossScenes;

        #endregion
    }
}
