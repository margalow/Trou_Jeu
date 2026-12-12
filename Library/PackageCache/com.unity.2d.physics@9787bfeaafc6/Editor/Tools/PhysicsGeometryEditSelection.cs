namespace Unity.U2D.Physics.Editor
{
    // How a scene-view click on a drawn shape selects layers for editing (composite geometry layers, contour-group contours).
    // Single picks one layer per click, cycling through stacked candidates on repeated clicks at the same spot.
    // Multiple selects every layer under the cursor at once.
    internal enum PhysicsGeometryEditSelection
    {
        // A click selects one layer; repeated clicks at the same spot cycle through the stacked candidates.
        Single = 0,

        // A click selects every layer under the cursor.
        Multiple = 1
    }
}
