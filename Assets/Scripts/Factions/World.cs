using UnityEngine;

// Abstraction of the play space. Subclass it to change the shape of the world.
// (An abstract MonoBehaviour rather than an interface, so it can be assigned in the Inspector.)
public abstract class World : MonoBehaviour
{
    // Smallest rectangle that contains the world (used by the camera)
    public abstract Rect Bounds { get; }

    public abstract Vector2 RandomPoint();
    // Maps a relative position (0..1 on each axis, bottom-left to top-right) to a point in the world
    public abstract Vector2 PointAt(Vector2 relative);
    public abstract bool Contains(Vector2 point);

    // Returns a position inside the world and reflects the direction if an edge was hit
    public abstract Vector2 Constrain(Vector2 point, ref Vector2 direction);
}
