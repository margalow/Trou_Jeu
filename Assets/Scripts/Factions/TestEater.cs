using UnityEngine;
using UnityEngine.InputSystem;

// Test script: hold the click to eat. Remove once the player character exists.
public class TestEater : MonoBehaviour
{
    [SerializeField] FactionManager manager;
    [UnityEngine.Serialization.FormerlySerializedAs("rayon")]
    [SerializeField] float radius = 0.5f;

    void Update()
    {
        if (Mouse.current == null || !Mouse.current.leftButton.isPressed) return;

        Vector2 point = Camera.main.ScreenToWorldPoint(Mouse.current.position.ReadValue());

        foreach (var hit in Physics2D.OverlapCircleAll(point, radius))
            if (hit.TryGetComponent(out Entity e))
                manager.Consume(e);
    }
}
