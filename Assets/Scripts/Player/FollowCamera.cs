using UnityEngine;

// Agar.io style camera: follows the player and never shows beyond the world edges.
[RequireComponent(typeof(Camera))]
public class FollowCamera : MonoBehaviour
{
    [SerializeField] Transform target; // empty = the player
    [SerializeField] World world;      // empty = the one in the scene
    [SerializeField] float smoothTime = 0.15f;
    [SerializeField] float zoomIn = 0.3f;        // share of the view size removed at full danger
    [SerializeField] float zoomSmoothTime = 0.5f;
    [SerializeField] float shakeAmount = 0.02f;  // share of the view size, at full danger

    Camera cam;
    Vector3 velocity;
    float baseSize;
    float zoomVelocity;
    Vector3 shakeOffset;
    PlayerBacteria player;

    void Awake()
    {
        cam = GetComponent<Camera>();
        baseSize = cam.orthographicSize;
        if (world == null) world = FindAnyObjectByType<World>();
    }

    // LateUpdate: the player has already moved this frame
    void LateUpdate()
    {
        // The player starts disabled (see GameStarter): FindAnyObjectByType ignores inactive objects,
        // so keep looking until it is enabled.
        if (target == null) target = FindAnyObjectByType<PlayerBacteria>()?.transform;
        if (target == null) return;

        // Zoom slowly in on the player while the countdown runs and the quota is not reached
        if (player == null) player = target.GetComponent<PlayerBacteria>();
        float danger = player != null ? player.DangerLevel : 0f;
        cam.orthographicSize = Mathf.SmoothDamp(cam.orthographicSize, baseSize * (1f - zoomIn * danger), ref zoomVelocity, zoomSmoothTime);

        // Undo last frame's shake so the smoothing works on the real position
        transform.position -= shakeOffset;

        var goal = new Vector3(target.position.x, target.position.y, transform.position.z);
        if (world != null) goal = Clamp(goal, world.Bounds);
        transform.position = Vector3.SmoothDamp(transform.position, goal, ref velocity, smoothTime);

        // Shake grows with the danger, a new random offset each frame
        shakeOffset = Random.insideUnitCircle * shakeAmount * cam.orthographicSize * danger;
        transform.position += shakeOffset;
    }

    // The world can be smaller than the view (set at runtime): center on it then
    Vector3 Clamp(Vector3 p, Rect bounds)
    {
        float halfH = cam.orthographicSize;
        float halfW = halfH * cam.aspect;
        p.x = halfW * 2f >= bounds.width ? bounds.center.x : Mathf.Clamp(p.x, bounds.xMin + halfW, bounds.xMax - halfW);
        p.y = halfH * 2f >= bounds.height ? bounds.center.y : Mathf.Clamp(p.y, bounds.yMin + halfH, bounds.yMax - halfH);
        return p;
    }
}
