
using UnityEngine;
 
[RequireComponent(typeof(SpriteRenderer), typeof(CircleCollider2D))]
public class Entite : MonoBehaviour
{
    public FactionData Faction { get; private set; }
 
    Rect zone;
    Vector2 direction;
    float prochainVirage;
 
    public void Init(FactionData faction, Rect zoneDeJeu)
    {
        Faction = faction;
        zone = zoneDeJeu;
 
        var rendu = GetComponent<SpriteRenderer>();
        rendu.color = faction.couleur;
        if (faction.forme != null) rendu.sprite = faction.forme;
    }
 
    void Update()
    {
        if (Faction == null) return;
 
        if (Time.time >= prochainVirage)
        {
            direction = Random.insideUnitCircle.normalized;
            prochainVirage = Time.time + Random.Range(1f, 3f);
        }
 
        Vector2 p = (Vector2)transform.position + direction * Faction.vitesse * Time.deltaTime;
 
        // Rebond sur les bords
        if (p.x < zone.xMin || p.x > zone.xMax) direction.x = -direction.x;
        if (p.y < zone.yMin || p.y > zone.yMax) direction.y = -direction.y;
 
        p.x = Mathf.Clamp(p.x, zone.xMin, zone.xMax);
        p.y = Mathf.Clamp(p.y, zone.yMin, zone.yMax);
        transform.position = p;
    }
}