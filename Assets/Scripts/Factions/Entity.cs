using UnityEngine;

[RequireComponent(typeof(SpriteRenderer), typeof(CircleCollider2D))]
public class Entity : MonoBehaviour
{
    public FactionData Faction { get; private set; }

    Rect area;
    Vector2 direction;
    float nextTurnTime;

    public void Init(FactionData faction, Rect playArea)
    {
        Faction = faction;
        area = playArea;

        var spriteRenderer = GetComponent<SpriteRenderer>();
        spriteRenderer.color = faction.color;
        if (faction.shape != null) spriteRenderer.sprite = faction.shape;
    }

    void Update()
    {
        if (Faction == null) return;

        if (Time.time >= nextTurnTime)
        {
            direction = Random.insideUnitCircle.normalized;
            nextTurnTime = Time.time + Random.Range(1f, 3f);
        }

        Vector2 p = (Vector2)transform.position + direction * Faction.speed * Time.deltaTime;

        // Bounce off the edges
        if (p.x < area.xMin || p.x > area.xMax) direction.x = -direction.x;
        if (p.y < area.yMin || p.y > area.yMax) direction.y = -direction.y;

        p.x = Mathf.Clamp(p.x, area.xMin, area.xMax);
        p.y = Mathf.Clamp(p.y, area.yMin, area.yMax);
        transform.position = p;
    }
}
