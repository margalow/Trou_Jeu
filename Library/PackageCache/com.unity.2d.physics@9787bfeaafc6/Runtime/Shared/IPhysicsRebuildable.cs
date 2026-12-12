namespace Unity.U2D.Physics
{
    /// <summary>
    /// Lets a component rebuild its live physics handles (worlds, bodies, shapes, joints) after an editor undo or redo.
    /// Undo/redo restores serialized data but does not recreate those handles or re-run OnEnable.
    /// </summary>
    /// <remarks>
    /// Internal editor plumbing, not part of the public surface.
    /// The built-in components implement it explicitly; a custom area or world-provider inherits that implementation from its base.
    /// After undo/redo the editor calls <see cref="RebuildAfterUndo"/> on every implementer in ascending <c>[DefaultExecutionOrder]</c> order, so dependencies rebuild first.
    /// See <see cref="PhysicsExecutionOrder"/> for the tiers the built-in components use.
    /// Editor-only in effect: there is no undo in player builds.
    /// </remarks>
    internal interface IPhysicsRebuildable
    {
        /// <summary>
        /// Re-resolve this component's dependencies and rebuild its live handle in place.
        /// Implementations should do nothing when the component is not active and enabled (it then owns no handle to rebuild).
        /// </summary>
        public void RebuildAfterUndo();
    }
}
