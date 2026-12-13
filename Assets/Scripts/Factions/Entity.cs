using UnityEngine;

[RequireComponent(typeof(SpriteRenderer), typeof(CircleCollider2D))]
public class Entity : MonoBehaviour
{
    [SerializeField] SpriteRenderer background; // fond teinté par la couleur de la faction
    [SerializeField] Transform art; // visuel qui tourne lentement sur lui-même

    public FactionData Faction { get; private set; }

    World world;
    Vector2 direction;
    float nextTurnTime;
    float spin, spinTarget, nextSpinTime; // degrés par seconde

    public void Init(FactionData faction, World world)
    {
        Faction = faction;
        this.world = world;

        // The prefab reference is lost whenever Art_Bacteria is restructured: look the tinted sprite up by name
        if (background == null && art != null)
            foreach (var sr in art.GetComponentsInChildren<SpriteRenderer>(true))
                if (sr.name == "T_Bacteria_BG") { background = sr; break; }
        if (background == null) Debug.LogWarning("Entity: no background SpriteRenderer found (expected T_Bacteria_BG under art)", this);
        if (background != null) background.color = faction.color;

        var spriteRenderer = GetComponent<SpriteRenderer>();
        spriteRenderer.color = faction.color;
        if (faction.shape != null) spriteRenderer.sprite = faction.shape;
    }

    void Update()
    {
        if (Faction == null || world == null) return;

        if (Time.time >= nextSpinTime)
        {
            spinTarget = Random.Range(10f, 40f) * (Random.value < 0.5f ? -1f : 1f);
            nextSpinTime = Time.time + Random.Range(1f, 3f);
        }
        spin = Mathf.MoveTowards(spin, spinTarget, 60f * Time.deltaTime); // changement de sens en douceur
        art.Rotate(0f, 0f, spin * Time.deltaTime);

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
