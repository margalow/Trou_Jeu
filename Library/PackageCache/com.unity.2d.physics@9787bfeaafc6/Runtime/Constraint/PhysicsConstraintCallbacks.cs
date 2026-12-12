namespace Unity.U2D.Physics
{
    /// <summary>
    /// Lets you react to a joint being pushed past its force or torque limit in terms of the <see cref="PhysicsConstraint"/> component you placed, rather than the lower-level joint the engine reports.
    /// The callback only tells you it happened, so this is where you decide what a strained joint does: break it by destroying the constraint yourself, play a sound, or leave it alone.
    /// Implement <see cref="IJointThresholdCallback"/> on a class, then set a constraint's Callback Source to Constraint and point it at that object. If you would rather not write a script at all, set Callback Source to Events instead and wire the method up in the Inspector.
    /// </summary>
    /// <remarks>
    /// The event names the constraint whose joint crossed the threshold, and also carries the original engine event so the joint-level detail is still there when you need it.
    /// A class can implement this interface and the engine <see cref="PhysicsCallbacks"/> interface at the same time; the methods share a name but differ in their parameter type, so the compiler keeps them apart.
    /// </remarks>
    public readonly struct PhysicsConstraintCallbacks
    {
        #region Events

        /// <summary>
        /// Reports a PhysicsConstraint joint exceeding its force or torque threshold.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsConstraint"/>.
        /// </remarks>
        public readonly struct JointThresholdEvent
        {
            /// <summary>
            /// The constraint whose joint crossed the threshold.
            /// </summary>
            public PhysicsConstraint constraint { get; }

            /// <summary>
            /// The original engine event, carrying the joint-level threshold data.
            /// </summary>
            public PhysicsEvents.JointThresholdEvent thresholdEvent { get; }

            // Built by the constraint relay for its own joint.
            internal JointThresholdEvent(PhysicsConstraint constraint, PhysicsEvents.JointThresholdEvent thresholdEvent)
            {
                this.constraint = constraint;
                this.thresholdEvent = thresholdEvent;
            }
        }

        #endregion

        #region Interfaces

        /// <summary>
        /// Implement this interface on a callback target to receive constraint-centric joint-threshold callbacks from a PhysicsConstraint.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsConstraint"/>.
        /// The constraint delivers this callback when its <c>Callback Source</c> is set to <c>Constraint</c> and this object is its callback target.
        /// </remarks>
        public interface IJointThresholdCallback
        {
            /// <summary>
            /// Called when the constraint's joint exceeds its force or torque threshold.
            /// </summary>
            /// <param name="thresholdEvent">The constraint-centric joint-threshold event.</param>
            public void OnJointThreshold2D(JointThresholdEvent thresholdEvent);
        }

        #endregion
    }
}
