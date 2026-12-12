namespace Unity.U2D.Physics
{
    /// <summary>
    /// Interface for a component that does something while its GameObject is selected in the Editor, and undoes it once that GameObject is deselected.
    /// </summary>
    /// <remarks>
    /// The package tracks the Editor selection: it finds every implementer on a selected GameObject and calls <see cref="Select"/>, then calls <see cref="Deselect"/> on it once that GameObject leaves the selection.
    /// The built-in components use this to enable selected drawing on the physics objects they created, such as <see cref="PhysicsShape.selectedDrawing"/>, but the interface itself says nothing about drawing; the only thing it reports is that the GameObject is selected.
    /// A custom area or world-provider inherits the built-in implementation from its base, so only a component with its own work to do on selection needs to implement this.
    /// The interface is always compiled, although it is only consumed in the Editor.
    /// </remarks>
    public interface IPhysicsSelectable
    {
        /// <summary>
        /// Implement this method to do whatever the component needs doing while its GameObject is selected.
        /// </summary>
        /// <remarks>
        /// Called when the owning GameObject becomes selected in the Editor, and can be called repeatedly, so it must be cheap and safe to call more than once.
        /// The built-in components set the selected-drawing state here, for example one <see cref="PhysicsShape.SetSelectedDrawing"/> batch call covering every shape the component owns, and do nothing when there is no live object.
        /// </remarks>
        public void Select();

        /// <summary>
        /// Implement this method to undo whatever the component did while its GameObject was selected.
        /// </summary>
        /// <remarks>
        /// Called when the owning GameObject leaves the Editor selection, and can be called repeatedly, so it must be cheap and safe to call more than once.
        /// Undo only what this component itself did, because the state is shared: another package or a user script can be using the same state on physics objects this component does not own.
        /// </remarks>
        public void Deselect();
    }
}
