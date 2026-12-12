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
    [Min(0f)]
    [SerializeField] float slowdown = 2f;      // respawn is divided by 1 + slowdown * imbalance

    [Header("Spawn")]
    [SerializeField] float spread = 0.3f;        // std deviation around the faction center, fraction of the area, when balanced
    [Min(0f)]
    [SerializeField] float concentration = 4f;   // how fast the spawn tightens as populations drift apart

    // The player code subscribes here to apply the effects
    public event Action<FactionData> Consumed;

    readonly Dictionary<FactionData, List<Entity>> alive = new();
    readonly Dictionary<FactionData, float> remainders = new();
    float timer;
    float imbalance; // mean distance of the population ratios to 1, set by Balance()

    // Respawn speed: other scripts can read and change it at runtime
    public float ReturnRate
    {
        get => returnRate;
        set => returnRate = Mathf.Max(0f, value);

    }

    // Disparity penalty on respawn: other scripts can read and change it at runtime
    public float Slowdown
    {
        get => slowdown;
        set => slowdown = Mathf.Max(0f, value);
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
            for (int i = 0; i < f.startPopulation; i++) Spawn(f);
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

        float gap = 0f;
        int count = 0;
        foreach (var f in factions)
            if (f != null) { gap += Mathf.Abs(1f - Ratio(f)); count++; }
        imbalance = count > 0 ? gap / count : 0f;

        foreach (var f in factions)
        {
            if (f == null) continue;
            float preyRatio = f.prey != null ? Ratio(f.prey) : 1f;
            float predatorRatio = 1f;
            foreach (var other in factions)
                if (other != null && other.prey == f) predatorRatio = Ratio(other);

            float rate = reactivity * (preyRatio - predatorRatio) + returnRate * (1f - Ratio(f));
            if (rate > 0f) rate /= 1f + slowdown * imbalance; // disparity slows respawn, not removal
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
        var e = Instantiate(prefab, SpawnPosition(f), Quaternion.identity, transform);
        e.Init(f, world);
        alive[f].Add(e);
    }

    Vector2 SpawnPosition(FactionData f)
    {
        float s = spread / (1f + concentration * imbalance);
        var members = alive[f];

        // Anchor on a random living member: a zone with 2 members is picked twice as often as a zone with 1.
        // With no member left, fall back to the fixed spawn center.
        Vector2 anchor;
        if (members.Count > 0)
            anchor = members[UnityEngine.Random.Range(0, members.Count)].transform.position;
        else
            anchor = world.PointAt(f.spawnCenter);

        // The spread is a fraction of the area: convert it to world units
        Vector2 size = world.PointAt(Vector2.one) - world.PointAt(Vector2.zero);
        var point = anchor + new Vector2(Gauss() * size.x, Gauss() * size.y) * s;

        // Let the world keep the point inside (same as for moving entities)
        var unusedDirection = Vector2.zero;
        return world.Constrain(point, ref unusedDirection);
    }

    // Box-Muller: Unity has no gaussian random
    static float Gauss() =>
        Mathf.Sqrt(-2f * Mathf.Log(1f - UnityEngine.Random.value)) * Mathf.Cos(2f * Mathf.PI * UnityEngine.Random.value);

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
