using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TMPro;

public class HoverFloatButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [Header("References")]
    [SerializeField] private Image background;
    [SerializeField] private TMP_Text label;

    [Header("Hover colors")]
    [SerializeField] private Color hoverButtonColor = Color.yellow;
    [SerializeField] private Color hoverTextColor = Color.black;
    [SerializeField] private float fadeDuration = 0.1f;

    [Header("Hover scale")]
    [SerializeField] private float hoverScale = 1.1f;
    [SerializeField] private float scaleSpeed = 12f; // higher = snappier

    [Header("Floating")]
    [SerializeField] private float floatAmplitude = 8f; // how far it moves, in UI units
    [SerializeField] private float floatSpeed = 0.3f;   // oscillations per second

    private RectTransform rect;
    private Vector2 startPosition;
    private Color normalButtonColor;
    private Color normalTextColor;
    private bool hovered;
    private Vector3 normalScale;
    private float phase;

    private void Awake()
    {
        rect = (RectTransform)transform;
        normalScale = rect.localScale;
        if (background == null) background = GetComponent<Image>();
        if (label == null) label = GetComponentInChildren<TMP_Text>();

        normalButtonColor = background.color;
        normalTextColor = label.color;

        // Random phase so several buttons don't move in sync
        phase = Random.Range(0f, 2f * Mathf.PI);
    }

    private void OnEnable()
    {
        startPosition = rect.anchoredPosition;
    }

    private void OnDisable()
    {
        rect.anchoredPosition = startPosition;
        background.color = normalButtonColor;
        label.color = normalTextColor;
        rect.localScale = normalScale;
        hovered = false;
    }

    private void Update()
    {
        // Unscaled time keeps it animating in a pause menu
        float t = Time.unscaledTime * floatSpeed * 2f * Mathf.PI + phase;

        // Different X and Y rhythms give a less mechanical drift
        Vector2 offset = new Vector2(Mathf.Sin(t * 0.6f) * 0.5f, Mathf.Sin(t));
        rect.anchoredPosition = startPosition + offset * floatAmplitude;

        Vector3 targetScale = hovered ? normalScale * hoverScale : normalScale;
        rect.localScale = Vector3.Lerp(rect.localScale, targetScale, scaleSpeed * Time.unscaledDeltaTime);

        float step = fadeDuration > 0f ? Time.unscaledDeltaTime / fadeDuration : 1f;
        background.color = Color.Lerp(background.color, hovered ? hoverButtonColor : normalButtonColor, step);
        label.color = Color.Lerp(label.color, hovered ? hoverTextColor : normalTextColor, step);
    }

    public void OnPointerEnter(PointerEventData eventData) => hovered = true;
    public void OnPointerExit(PointerEventData eventData) => hovered = false;
}
