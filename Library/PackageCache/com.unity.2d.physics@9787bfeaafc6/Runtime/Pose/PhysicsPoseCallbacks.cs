namespace Unity.U2D.Physics
{
    /// <summary>
    /// Lets you react to a body moving in terms of the <see cref="PhysicsPose"/> component you placed, rather than the lower-level body the engine reports.
    /// Implement <see cref="IBodyUpdateCallback"/> on a class, then set a pose's Callback Source to Pose and point it at that object. If you would rather not write a script at all, set Callback Source to Events instead and wire the method up in the Inspector.
    /// </summary>
    /// <remarks>
    /// The event names the pose whose body updated, and also carries the original engine event so the body-level detail is still there when you need it.
    /// A class can implement this interface and the engine <see cref="PhysicsCallbacks"/> interface at the same time; the methods share a name but differ in their parameter type, so the compiler keeps them apart.
    /// </remarks>
    public readonly struct PhysicsPoseCallbacks
    {
        #region Events

        /// <summary>
        /// Reports an update to a PhysicsPose body, either a transform change during simulation or the body falling asleep.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsPose"/>.
        /// </remarks>
        public readonly struct BodyUpdateEvent
        {
            /// <summary>
            /// The pose whose body updated.
            /// </summary>
            public PhysicsPose pose { get; }

            /// <summary>
            /// The original engine event, carrying the body-level update data.
            /// </summary>
            public PhysicsEvents.BodyUpdateEvent bodyUpdateEvent { get; }

            // Built by the pose relay for its own body update.
            internal BodyUpdateEvent(PhysicsPose pose, PhysicsEvents.BodyUpdateEvent bodyUpdateEvent)
            {
                this.pose = pose;
                this.bodyUpdateEvent = bodyUpdateEvent;
            }
        }

        #endregion

        #region Interfaces

        /// <summary>
        /// Implement this interface on a callback target to receive pose-centric body-update callbacks from a PhysicsPose.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsPose"/>.
        /// The pose delivers this callback when its <c>Callback Source</c> is set to <c>Pose</c> and this object is its callback target.
        /// </remarks>
        public interface IBodyUpdateCallback
        {
            /// <summary>
            /// Called when the pose's body transform updates during simulation, or the body falls asleep.
            /// </summary>
            /// <param name="bodyUpdateEvent">The pose-centric body-update event.</param>
            public void OnBodyUpdate2D(BodyUpdateEvent bodyUpdateEvent);
        }

        #endregion
    }
}
