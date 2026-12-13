using UnityEngine;
using UnityEngine.Serialization;

[CreateAssetMenu(fileName = "Faction", menuName = "Jeu Trou/Faction")]
public class FactionData : ScriptableObject
{
    [Header("Identity")]
    [FormerlySerializedAs("couleur")] public Color color = Color.white;
    [FormerlySerializedAs("forme")] public Sprite shape;
    [FormerlySerializedAs("son")] public AudioClip sound;

    [Header("Effects on the player")]
    [FormerlySerializedAs("energie")] public float energy = 1f; // how much one eaten entity counts toward the hunger quota
    [FormerlySerializedAs("masse")] public float mass = 1f;
    [FormerlySerializedAs("bonusVitesse")] public float speedBonus = 0f;

    [Header("Population")]
    [FormerlySerializedAs("proie")] public FactionData prey;      // the faction this one eats
    [FormerlySerializedAs("cible")] [Min(1)] public int target = 30;
    [Min(0)] public int startPopulation = 20; // entities spawned at Start, before Balance() moves toward target
    [Min(0)] public int minimum = 5;
    [Min(1)] public int maximum = 80;
    [Min(0)] public int spawnRate = 2; // entities spawned each tick, whatever the population
    [FormerlySerializedAs("vitesse")] public float speed = 1f;

    [Header("Over-eating penalty (hits the OTHER factions)")]
    [Tooltip("If the player eats more than this many of this faction in one tick, the other factions lose entities")]
    [Min(0)] public int ceiling = 10;
    [Tooltip("Fraction of each OTHER faction's living entities killed when the ceiling is exceeded (0 = disabled)")]
    [Range(0f, 1f)] public float rate = 0f;

    [Header("Spawn")]
    public Vector2 spawnCenter = new Vector2(0.5f, 0.5f); // 0..1 inside the area
}
