namespace Unity.U2D.Physics.Editor
{
    /// <summary>
    /// The coordinate space used for geometry-handle labels when labels are enabled.
    /// </summary>
    internal enum PhysicsSceneLabelSpace
    {
        /// <summary>
        /// Labels in the component's local geometry space.
        /// </summary>
        Local = 0,

        /// <summary>
        /// Labels in world space.
        /// </summary>
        World = 1
    }
}
