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
    private Vector2 target;

    private float speedMultiplier = 1f;

    public void SetSpeedMultiplier(float multiplier) => speedMultiplier = multiplier;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        body.gravityScale = 0f;
        mainCamera = Camera.main;
        target = body.position;
    }

    private void Update()
    {
        if (Mouse.current == null)
            return;

        target = mainCamera.ScreenToWorldPoint(
            Mouse.current.position.ReadValue()
        );
    }

    private void FixedUpdate()
    {
        if (Time.frameCount % 30 == 0)
            Debug.Log($"[BactMove] mouse={(Mouse.current != null ? Mouse.current.position.ReadValue().ToString() : "NULL")} target={target} pos={body.position} vel={body.linearVelocity} bodyType={body.bodyType} sim={body.simulated} ts={Time.timeScale} cam={(mainCamera != null ? mainCamera.name : "NULL")}");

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