using UnityEngine;

[RequireComponent(typeof(SpriteRenderer), typeof(CircleCollider2D))]
public class Entity : MonoBehaviour
{
    [SerializeField] SpriteRenderer background; // fond teinté par la couleur de la faction

    public FactionData Faction { get; private set; }

    World world;
    Vector2 direction;
    float nextTurnTime;

    public void Init(FactionData faction, World world)
    {
        Faction = faction;
        this.world = world;
        background.color = faction.color;

        var spriteRenderer = GetComponent<SpriteRenderer>();
        spriteRenderer.color = faction.color;
        if (faction.shape != null) spriteRenderer.sprite = faction.shape;
    }

    void Update()
    {
        if (Faction == null || world == null) return;

        if (Time.time >= nextTurnTime)
        {
            direction = Random.insideUnitCircle.normalized;
            nextTurnTime = Time.time + Random.Range(1f, 3f);
        }

        Vector2 p = (Vector2)transform.position + direction * Faction.speed * Time.deltaTime;

        // The world keeps us inside and bounces us off its edges
        transform.position = world.Constrain(p, ref direction);
    }
}
