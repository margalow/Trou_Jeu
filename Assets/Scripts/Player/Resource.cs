using UnityEngine;

/// <summary>
/// Put this on every resource (with a Collider2D). The bacteria eats it on contact.
/// </summary>
public class Resource : MonoBehaviour
{
    public void Consume()
    {
        Destroy(gameObject);
    }
}
