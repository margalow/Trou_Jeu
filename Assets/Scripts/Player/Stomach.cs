using UnityEngine;

/// <summary>Shows the last eaten entities inside the player's body.</summary>
public class Stomach : MonoBehaviour
{
    [SerializeField] Sprite sprite;
    [SerializeField, Min(1)] int capacity = 5;
    [SerializeField] float size = 0.12f; // diameter of the smallest ball
    [SerializeField] float distance = 0.21f; // from the body center

    SpriteRenderer[] slots;
    int next; // oldest slot, replaced by the next meal
    FactionManager factionManager;

    void Start()
    {
        slots = new SpriteRenderer[capacity];
        for (int i = 0; i < capacity; i++)
        {
            var slot = new GameObject("Meal").AddComponent<SpriteRenderer>();
            float angle = i * Mathf.PI * 2f / capacity;
            slot.transform.SetParent(transform, false);
            slot.transform.localPosition = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
            slot.sprite = sprite;
            slot.sortingOrder = 2; // above the body (0)
            slot.enabled = false;  // hidden until the first meal
            slots[i] = slot;
        }

        factionManager = FindAnyObjectByType<FactionManager>();
        factionManager.Consumed += OnConsume;
    }

    void OnConsume(FactionData faction)
    {
        slots[next].color = faction.color;
        float diameter = size * Random.Range(1f, 2f);
        slots[next].transform.localScale = Vector3.one * (diameter / sprite.bounds.size.x);
        slots[next].enabled = true;
        next = (next + 1) % slots.Length;
    }

    void OnDestroy()
    {
        if (factionManager != null) factionManager.Consumed -= OnConsume;
    }
}
