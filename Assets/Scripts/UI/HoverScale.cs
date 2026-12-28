using UnityEngine;
using UnityEngine.EventSystems;

public class HoverScale : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [SerializeField] private float hoverScale = 1.1f;
    [SerializeField] private float speed = 12f; // higher = snappier

    private Vector3 normalScale;
    private bool hovered;

    private void Awake() => normalScale = transform.localScale;

    private void Update()
    {
        Vector3 target = hovered ? normalScale * hoverScale : normalScale;
        transform.localScale = Vector3.Lerp(transform.localScale, target, speed * Time.unscaledDeltaTime);
    }

    private void OnDisable()
    {
        hovered = false;
        transform.localScale = normalScale;
    }

    public void OnPointerEnter(PointerEventData eventData) => hovered = true;
    public void OnPointerExit(PointerEventData eventData) => hovered = false;
}
