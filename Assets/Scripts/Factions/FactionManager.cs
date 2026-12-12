using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

public class FactionManager : MonoBehaviour
{
    [SerializeField] Entity prefab;
    [SerializeField] FactionData[] factions;
    [SerializeField] World world;

    [Header("Balance")]
    [FormerlySerializedAs("intervalle")]
    [SerializeField] float interval = 1f;
    [FormerlySerializedAs("reactivite")]
    [SerializeField] float reactivity = 0.1f;  // weight of the food chain
    [FormerlySerializedAs("retour")]
    [SerializeField] float returnRate = 0.05f; // pull back toward the target

    // The player code subscribes here to apply the effects
    public event Action<FactionData> Consumed;

    readonly Dictionary<FactionData, List<Entity>> alive = new();
    readonly Dictionary<FactionData, float> remainders = new();
    float timer;

    // Respawn speed: other scripts can read and change it at runtime
    public float ReturnRate
    {
        get => returnRate;
        set => returnRate = Mathf.Max(0f, value);

    }

    void Awake()
    {
        // Fallback so existing scenes keep working without manual setup
        if (world == null) world = GetComponent<World>();
        if (world == null) world = gameObject.AddComponent<RectWorld>();
    }

    void Start()
    {
        Debug.Log($"FactionManager.Start(): {factions.Length} factions assigned");
        foreach (var f in factions)
        {
            if (f == null) { Debug.Log("  - Faction NULL"); continue; }
            alive[f] = new List<Entity>();
            remainders[f] = 0f;
            for (int i = 0; i < f.target; i++) Spawn(f);
            Debug.Log($"  - Faction {f.name} initialized: {alive[f].Count} entities created");
        }
    }

    void Update()
    {
        timer += Time.deltaTime;
        if (timer < interval) return;
        timer -= interval;
        Balance();
    }

    public void Consume(Entity e)
    {
        if (e == null || !alive[e.Faction].Remove(e)) return;
        Consumed?.Invoke(e.Faction);
        Destroy(e.gameObject);
    }

    float Ratio(FactionData f) => (float)alive[f].Count / f.target;

    void Balance()
    {
        // Compute all variations before applying any of them
        var variations = new Dictionary<FactionData, float>();

        foreach (var f in factions)
        {
            if (f == null) continue;
            float preyRatio = f.prey != null ? Ratio(f.prey) : 1f;
            float predatorRatio = 1f;
            foreach (var other in factions)
                if (other != null && other.prey == f) predatorRatio = Ratio(other);

            float rate = reactivity * (preyRatio - predatorRatio) + returnRate * (1f - Ratio(f));
            variations[f] = rate * f.target;
        }

        foreach (var f in factions)
        {
            if (f == null) continue;
            // Keep the fractional part for the next tick
            remainders[f] += variations[f];
            int n = (int)remainders[f];
            remainders[f] -= n;

            int wanted = Mathf.Clamp(alive[f].Count + n, f.minimum, f.maximum);
            while (alive[f].Count < wanted) Spawn(f);
            while (alive[f].Count > wanted) RemoveLast(f);
        }
    }

    void Spawn(FactionData f)
    {
        var e = Instantiate(prefab, world.RandomPoint(), Quaternion.identity, transform);
        e.Init(f, world);
        alive[f].Add(e);
    }

    void RemoveLast(FactionData f)
    {
        int last = alive[f].Count - 1;
        Destroy(alive[f][last].gameObject);
        alive[f].RemoveAt(last);
    }

    // Debug display of the populations
    void OnGUI()
    {
        int y = 10;
        foreach (var f in factions)
        {
            if (f == null || !alive.ContainsKey(f)) continue;
            GUI.Label(new Rect(10, y, 300, 20), $"{f.name} : {alive[f].Count} / {f.target}");
            y += 20;
        }
    }
}
