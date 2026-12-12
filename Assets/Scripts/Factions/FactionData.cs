using UnityEngine;

[CreateAssetMenu(fileName = "Faction", menuName = "Jeu Trou/Faction")]
public class FactionData : ScriptableObject
{
    [Header("Identite")]
    public Color couleur = Color.white;
    public Sprite forme;
    public AudioClip son;

    [Header("Effets sur le PJ")]
    public float energie = 10f;
    public float masse = 1f;
    public float bonusVitesse = 0f;

    [Header("Population")]
    public FactionData proie;      // la faction que celle-ci mange
    [Min(1)] public int cible = 30;
    [Min(0)] public int minimum = 5;
    [Min(1)] public int maximum = 80;
    public float vitesse = 1f;
}