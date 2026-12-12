namespace Unity.U2D.Physics.Editor
{
    // When geometry-handle labels are drawn.
    // Off draws none; On draws every handle's label; Selected draws a handle's label only while that handle is the one being interacted with (hovered or dragged).
    internal enum PhysicsSceneLabelMode
    {
        // No labels are drawn.
        Off = 0,

        // Every handle's label is drawn.
        On = 1,

        // Only the label of the handle currently hovered or being dragged is drawn.
        Selected = 2
    }
}
