using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// Attach to a pupil that is a CHILD of its eye white.
public class PupilFollowMouse : MonoBehaviour
{
    [Tooltip("Max distance from the eye center, in the eye white's local units")]
    [SerializeField] private float maxDistance = 0.25f;

    private Camera cam;
    private Vector3 center;

    private void Start()
    {
        cam = Camera.main;
        center = transform.localPosition; // resting position
    }

    private void LateUpdate()
    {
        if (cam == null || transform.parent == null) return;

#if ENABLE_INPUT_SYSTEM
        if (Mouse.current == null) return;
        Vector3 mouse = Mouse.current.position.ReadValue();
#else
        Vector3 mouse = Input.mousePosition;
#endif
        // Distance from the camera to the eye
        mouse.z = cam.WorldToScreenPoint(transform.parent.position).z;

        // Mouse position as seen by the eye (handles rotation and scale)
        Vector3 target = transform.parent.InverseTransformPoint(cam.ScreenToWorldPoint(mouse));

        Vector2 offset = Vector2.ClampMagnitude(target - center, maxDistance);
        transform.localPosition = center + (Vector3)offset;
    }
}
