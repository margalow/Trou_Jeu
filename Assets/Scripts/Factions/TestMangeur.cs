using UnityEngine;
using UnityEngine.InputSystem;

// Script de test : maintenir le clic pour manger. A retirer quand le PJ existera.
public class TestMangeur : MonoBehaviour
{
    [SerializeField] FactionManager manager;
    [SerializeField] float rayon = 0.5f;

    void Update()
    {
        if (Mouse.current == null || !Mouse.current.leftButton.isPressed) return;

        Vector2 point = Camera.main.ScreenToWorldPoint(Mouse.current.position.ReadValue());

        foreach (var touche in Physics2D.OverlapCircleAll(point, rayon))
            if (touche.TryGetComponent(out Entite e))
                manager.Consommer(e);
    }
}