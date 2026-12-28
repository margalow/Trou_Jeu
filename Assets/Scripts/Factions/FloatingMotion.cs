using UnityEngine;

// Attach to the root object of the eye prefab.
public class FloatingMotion : MonoBehaviour
{
    [SerializeField] private float amplitude = 0.05f; // how far it moves
    [SerializeField] private float speed = 0.3f;      // oscillations per second

    private Vector3 startPosition;
    private float phase;

    private void Start()
    {
        startPosition = transform.localPosition;
        phase = Random.Range(0f, 2f * Mathf.PI);
    }

    private void Update()
    {
        float t = Time.time * speed * 2f * Mathf.PI + phase;

        // Different X and Y rhythms give a less mechanical drift
        Vector3 offset = new Vector3(Mathf.Sin(t * 0.6f) * 0.5f, Mathf.Sin(t), 0f);
        transform.localPosition = startPosition + offset * amplitude;
    }
}
