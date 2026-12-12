namespace Unity.U2D.Physics.Editor
{
    // What a center handle's move and rotate write to.
    // Geometry edits the authored geometry itself; Transformation leaves it untouched and offsets the area's compound transformation instead.
    // A contour group is always edited as Geometry: its center handle is per contour, and an area carries only one transformation; moving the whole group is the inspector transformation's job.
    internal enum PhysicsGeometryEditTarget
    {
        // The move and rotate are written into the geometry.
        Geometry = 0,

        // The move and rotate are written into the area's (or composite layer's) transformation, leaving the geometry as authored.
        Transformation = 1
    }
}
