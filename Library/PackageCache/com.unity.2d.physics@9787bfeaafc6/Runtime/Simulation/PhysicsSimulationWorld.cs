using System;

using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// Names one physics world, so components can say which world they belong to.
    /// Bodies only interact with other bodies in the same world, so a second world is how you keep two sets of objects from ever interacting, and how you simulate them independently.
    /// </summary>
    /// <remarks>
    /// A <see cref="PhysicsPose"/> references this asset to put its body in that world, and a <see cref="PhysicsSimulation"/> references it to keep the world alive and step it. The asset is only the name: the world itself is created when something first references it, and destroyed when the last thing referencing it goes away.
    /// The settings the world is built from come from the <see cref="definition"/> asset, so two worlds can share one set of settings and still be separate worlds.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Simulation/Simulation World", fileName = "PhysicsSimulationWorld", order = 20)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsSimulationWorld.asset")]
    public sealed class PhysicsSimulationWorld : ScriptableObject
    {
        /// <summary>
        /// The shared configuration this world is built from.
        /// </summary>
        /// <remarks>
        /// When empty, the world uses <see cref="PhysicsWorldDefinition.defaultDefinition"/>.
        /// Several worlds may reference one <see cref="PhysicsSimulationDefinition"/> to share settings.
        /// </remarks>
        public PhysicsSimulationDefinition definition
        {
            get => m_Definition;
            set
            {
                m_Definition = value;
                RaiseChanged();
            }
        }

        /// <summary>
        /// The world definition currently in effect.
        /// </summary>
        /// <remarks>
        /// Resolves the assigned <see cref="definition"/> asset, or <see cref="PhysicsWorldDefinition.defaultDefinition"/> when none is assigned.
        /// </remarks>
        public PhysicsWorldDefinition activeDefinition => m_Definition != null ? m_Definition.value : PhysicsWorldDefinition.defaultDefinition;

        /// <summary>
        /// Optional user data carried by the world this asset identifies.
        /// </summary>
        public PhysicsUserData userData
        {
            get => m_UserData;
            set
            {
                m_UserData = value;
                RaiseChanged();
            }
        }

        /// <summary>
        /// The physics world currently running for this asset, or an invalid world when there is none.
        /// </summary>
        /// <remarks>
        /// The world is created when something first references this asset and destroyed when the last thing referencing it goes away.
        /// When nothing is using the asset, the value is an invalid world.
        /// Otherwise, it is the running world.
        /// Check <see cref="PhysicsWorld.isValid"/> before using the value.
        /// </remarks>
        public PhysicsWorld world => PhysicsWorldRegistry.TryGetWorld(this, out var live) ? live : default;

        // Raised when this asset is edited (its definition swapped, its userData changed) so the live world can re-read it.
        // A plain ScriptableObject has no change notification, so without this a live world would never pick up an edit to the asset it was built from.
        // The registry subscribes while the world is live and re-applies the asset to it; see PhysicsWorldRegistry.
        internal event Action changed
        {
            add => (m_Changed ??= new PhysicsEventList()).Add(value);
            remove => m_Changed?.Remove(value);
        }

        // Whether this asset is being destroyed, set before it raises its last change.
        // Unity can still report the asset as not null while its OnDestroy runs, so the registry reads this to tell the asset is going.
        internal bool isBeingDestroyed { get; private set; }

        // Fired by the Editor on any inspector edit, undo, or load; re-raises to subscribers so the live world follows the change.
        private void OnValidate() => RaiseChanged();

        // Fired when the asset is deleted or unloaded; raises a last change so the registry destroys the world this asset named, which no owner could release once the asset is gone.
        private void OnDestroy()
        {
            isBeingDestroyed = true;
            RaiseChanged();
        }

        // Notify subscribers that this asset changed; the property setters call this too, so a code-driven edit reaches the live world as well.
        private void RaiseChanged() => m_Changed?.Invoke();

        #region Internal

        [SerializeField] private PhysicsSimulationDefinition m_Definition;
        [SerializeField] private PhysicsUserData m_UserData;

        // Subscriber list for the changed event; created on first subscribe, null until then.
        private PhysicsEventList m_Changed;

        #endregion
    }
}
