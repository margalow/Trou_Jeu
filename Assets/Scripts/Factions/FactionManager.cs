using System;
using System.Collections.Generic;
using UnityEngine;

public class FactionManager : MonoBehaviour
{
    [SerializeField] Entite prefab;
    [SerializeField] FactionData[] factions;
    [SerializeField] Rect zone = new Rect(-8f, -4.5f, 16f, 9f);

    [Header("Equilibre")]
    [SerializeField] float intervalle = 1f;
    [SerializeField] float reactivite = 0.1f;  // poids de la chaine alimentaire
    [SerializeField] float retour = 0.05f;     // retour vers la cible

    // Le code du joueur s'abonne ici pour appliquer les effets
    public event Action<FactionData> Consommee;

    readonly Dictionary<FactionData, List<Entite>> vivants = new();
    readonly Dictionary<FactionData, float> restes = new();
    float chrono;

    void Start()
    {
        Debug.Log($"FactionManager.Start() : {factions.Length} factions assignées");
        foreach (var f in factions)
        {
            if (f == null) { Debug.Log("  - Faction NULL"); continue; }
            vivants[f] = new List<Entite>();
            restes[f] = 0f;
            for (int i = 0; i < f.cible; i++) Creer(f);
            Debug.Log($"  - Faction {f.name} initialisée : {vivants[f].Count} entités créées");
        }
    }

    void Update()
    {
        chrono += Time.deltaTime;
        if (chrono < intervalle) return;
        chrono -= intervalle;
        Equilibrer();
    }

    public void Consommer(Entite e)
    {
        if (e == null || !vivants[e.Faction].Remove(e)) return;
        Consommee?.Invoke(e.Faction);
        Destroy(e.gameObject);
    }

    float Ratio(FactionData f) => (float)vivants[f].Count / f.cible;

    void Equilibrer()
    {
        // On calcule toutes les variations avant d'en appliquer une seule
        var variations = new Dictionary<FactionData, float>();

        foreach (var f in factions)
        {
            if (f == null) continue;
            float proie = f.proie != null ? Ratio(f.proie) : 1f;
            float predateur = 1f;
            foreach (var autre in factions)
                if (autre != null && autre.proie == f) predateur = Ratio(autre);

            float taux = reactivite * (proie - predateur) + retour * (1f - Ratio(f));
            variations[f] = taux * f.cible;
        }

        foreach (var f in factions)
        {
            if (f == null) continue;
            // On garde la partie decimale pour le tour suivant
            restes[f] += variations[f];
            int n = (int)restes[f];
            restes[f] -= n;

            int voulu = Mathf.Clamp(vivants[f].Count + n, f.minimum, f.maximum);
            while (vivants[f].Count < voulu) Creer(f);
            while (vivants[f].Count > voulu) Retirer(f);
        }
    }

    void Creer(FactionData f)
    {
        var position = new Vector2(
            UnityEngine.Random.Range(zone.xMin, zone.xMax),
            UnityEngine.Random.Range(zone.yMin, zone.yMax));

        var e = Instantiate(prefab, position, Quaternion.identity, transform);
        e.Init(f, zone);
        vivants[f].Add(e);
    }

    void Retirer(FactionData f)
    {
        int dernier = vivants[f].Count - 1;
        Destroy(vivants[f][dernier].gameObject);
        vivants[f].RemoveAt(dernier);
    }

    // Affichage de debug des populations
    void OnGUI()
    {
        int y = 10;
        foreach (var f in factions)
        {
            if (f == null || !vivants.ContainsKey(f)) continue;
            GUI.Label(new Rect(10, y, 300, 20), $"{f.name} : {vivants[f].Count} / {f.cible}");
            y += 20;
        }
    }
}