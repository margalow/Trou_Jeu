using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody2D))]
public class BacteriaMovement : MonoBehaviour
{
    [SerializeField] private float maxSpeed = 8f;
    [SerializeField] private float maxSpeedDistance = 5f;
    [SerializeField] private float deadZone = 0.1f;

    private Rigidbody2D body;
    private Camera mainCamera;
    private World world;
    private Vector2 target;

    private float speedMultiplier = 1f;

    public void SetSpeedMultiplier(float multiplier) => speedMultiplier = multiplier;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        body.gravityScale = 0f;
        mainCamera = Camera.main;
        world = FindAnyObjectByType<World>();
        target = body.position;
    }

    private void Update()
    {
        if (mainCamera == null) return;

        if (TryReadPointer(out Vector2 screen, out _))
            target = mainCamera.ScreenToWorldPoint(
                new Vector3(screen.x, screen.y, -mainCamera.transform.position.z));
        else
            target = body.position;
    }

    // Touch takes priority, including on devices that also expose a mouse.
    public static bool TryReadPointer(out Vector2 screen, out bool pressed)
    {
        var touch = Touchscreen.current;
        if (touch != null && touch.primaryTouch.press.isPressed)
        {
            screen = touch.primaryTouch.position.ReadValue();
            pressed = touch.primaryTouch.press.wasPressedThisFrame;
            return true;
        }

        // A released touch must stop movement instead of following a stale pointer.
        if (touch == null && Mouse.current != null)
        {
            screen = Mouse.current.position.ReadValue();
            pressed = Mouse.current.leftButton.wasPressedThisFrame;
            return true;
        }

        screen = default;
        pressed = false;
        return false;
    }

    private void FixedUpdate()
    {
        // The player stops at the world edge (the direction reflected by Constrain is not used)
        if (world != null)
        {
            Vector2 unused = Vector2.zero;
            body.position = world.Constrain(body.position, ref unused);
        }

        Vector2 offset = target - body.position;
        float distance = offset.magnitude;

        if (distance <= deadZone)
        {
            body.linearVelocity = Vector2.zero;
            return;
        }

        float speed = maxSpeed * speedMultiplier *
            Mathf.Clamp01(distance / maxSpeedDistance);

        body.linearVelocity = offset.normalized * speed;
    }
}