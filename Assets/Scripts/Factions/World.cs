using UnityEngine;

// Abstraction of the play space. Subclass it to change the shape of the world.
// (An abstract MonoBehaviour rather than an interface, so it can be assigned in the Inspector.)
public abstract class World : MonoBehaviour
{
    public abstract Vector2 RandomPoint();
    public abstract bool Contains(Vector2 point);

    // Returns a position inside the world and reflects the direction if an edge was hit
    public abstract Vector2 Constrain(Vector2 point, ref Vector2 direction);
}
