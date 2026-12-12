namespace Unity.U2D.Physics
{
    /// <summary>
    /// The order the physics components run in each frame, for use with Unity's <c>DefaultExecutionOrder</c> attribute on a script of your own.
    /// The order matters because each tier depends on the one before it: worlds have to exist before bodies can go in them, bodies before shapes can attach, and shapes before joints can connect them. Simulation runs first, then poses, then areas, then constraints.
    /// </summary>
    /// <remarks>
    /// Put your script after the tier it depends on. A script that reads a body should run at <see cref="AfterPose"/> or later, one that reads shapes at <see cref="AfterArea"/> or later.
    /// Use <see cref="First"/> and <see cref="Last"/> for a manager that must run before any physics is set up, or after all of it is.
    /// These values also decide the order components are rebuilt in after an undo, so the two can never disagree.
    /// </remarks>
    public static class PhysicsExecutionOrder
    {
        /// <summary>
        /// Runs before every physics component, for a script that must act before any physics is set up.
        /// </summary>
        public const int First = -10000;

        /// <summary>
        /// The order <see cref="PhysicsSimulation"/> runs at, which is first, because a world must exist before anything can go in it.
        /// </summary>
        public const int Simulation = First + 1;

        /// <summary>
        /// Runs just after the simulation tier, for a script that needs the world to exist but is not a simulation component itself.
        /// </summary>
        public const int AfterSimulation = Simulation + 1;

        /// <summary>
        /// The order <see cref="PhysicsPose"/> runs at, after the world exists so its body has somewhere to go.
        /// </summary>
        public const int Pose = AfterSimulation + 1;

        /// <summary>
        /// Runs just after the pose tier, for a script that needs a body to exist.
        /// </summary>
        public const int AfterPose = Pose + 1;

        /// <summary>
        /// The order the area components run at, after the body exists so their shapes have something to attach to.
        /// </summary>
        public const int Area = AfterPose + 1;

        /// <summary>
        /// Runs just after the area tier, for a script that needs the shapes to exist.
        /// </summary>
        public const int AfterArea = Area + 1;

        /// <summary>
        /// The order the constraint components run at, last of the four, because a joint needs both bodies it connects.
        /// </summary>
        public const int Constraint = AfterArea + 1;

        /// <summary>
        /// Runs just after the constraint tier, for a script that needs the joints to exist.
        /// </summary>
        public const int AfterConstraint = Constraint + 1;

        /// <summary>
        /// Runs after every physics component, for a script that must act once all the physics is set up.
        /// </summary>
        public const int Last = AfterConstraint + 1;
    }
}
