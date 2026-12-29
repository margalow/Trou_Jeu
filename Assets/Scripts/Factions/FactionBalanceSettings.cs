using UnityEngine;

[CreateAssetMenu(fileName = "FactionBalance", menuName = "Jeu Trou/Equilibrage des factions")]
public class FactionBalanceSettings : ScriptableObject
{
    [Header("Balance")]
    [Min(0.01f)] public float interval = 15f;
    [Tooltip("Newborn distance from its parent, as a fraction of the world width.")]
    [Min(0f)] public float birthDistance = 0.02f;

    [Header("Spawn")]
    [Tooltip("Initial spawn spread, as a fraction of the world size.")]
    [Min(0f)] public float spread = 0.3f;
    [Min(0f)] public float concentration = 4f;
}
