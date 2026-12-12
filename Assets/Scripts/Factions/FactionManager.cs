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
    [Min(0f)]
    [SerializeField] float birthRate = 0.2f;   // births per individual per tick when there is plenty of room
    [Min(0f)]
    [SerializeField] float deathRate = 0.1f;   // natural deaths per individual per tick (must stay below birthRate)
    [Min(0f)]
    [SerializeField] float mateRadius = 0.1f;  // two entities closer than this (fraction of the area) are on the same island; a lone entity is sterile

    [Header("Debug")]
    [SerializeField] bool logTicks = true;       // log population, spawns and removals of each faction at every tick

    [SerializeField] bool showGraph = true;      // live graph of the populations (top right)
    [Min(2)]
    [SerializeField] int maxSamples = 120;       // ticks kept in the graph
    [SerializeField] Vector2 graphSize = new Vector2(300f, 150f);

    [Header("Spawn")]
    [SerializeField] float spread = 0.3f;        // std deviation around the faction center, fraction of the area, when balanced
    [Min(0f)]
    [SerializeField] float concentration = 4f;   // how fast the spawn tightens as populations drift apart

    // The player code subscribes here to apply the effects
    public event Action<FactionData> Consumed;

    readonly Dictionary<FactionData, List<Entity>> alive = new();
    readonly Dictionary<FactionData, float> remainders = new();
    readonly Dictionary<FactionData, List<int>> history = new(); // population at each tick, for the graph
    float timer;
    float imbalance; // mean distance of the population ratios to 1, set by Balance()

    // Birth speed: other scripts can read and change it at runtime
    public float BirthRate
    {
        get => birthRate;
        set => birthRate = Mathf.Max(0f, value);
    }

    // Natural death speed: other scripts can read and change it at runtime
    public float DeathRate
    {
        get => deathRate;
        set => deathRate = Mathf.Max(0f, value);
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
            history[f] = new List<int> { alive[f].Count };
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
        float gap = 0f;
        int count = 0;
        foreach (var f in factions)
            if (f != null) { gap += Mathf.Abs(1f - Ratio(f)); count++; }
        imbalance = count > 0 ? gap / count : 0f;

        foreach (var f in factions)
        {
            if (f == null) continue;
            // Logistic growth: births fade out as the faction fills its room, deaths are proportional.
            // Predation is already handled by Consume(). An empty faction stays empty (extinction).
            // The room is sized so that the equilibrium population is exactly f.target.
            float n = alive[f].Count;
            float birth = birthRate * f.birthMultiplier;
            float death = deathRate * f.deathMultiplier;
            float room = f.target / Mathf.Max(1f - death / Mathf.Max(birth, 0.0001f), 0.01f);
            float density = Mathf.Max(0f, 1f - n / room);

            // Births are decided per island (before any removal, entities are still alive).
            // An island needs at least 2 members to reproduce: a lone entity is sterile.
            var clusters = Clusters(f);
            var anchors = new List<Vector2>();
            foreach (var c in clusters)
            {
                if (c.Count < 2) continue;
                float expected = birth * c.Count * density;
                int births = (int)expected;
                if (UnityEngine.Random.value < expected - births) births++; // fraction = chance of one more
                for (int i = 0; i < births; i++)
                    anchors.Add(c[UnityEngine.Random.Range(0, c.Count)].transform.position);
            }

            // Natural deaths, proportional to the population (the fractional part is kept for the next tick)
            remainders[f] += death * n;
            int deaths = (int)remainders[f];
            remainders[f] -= deaths;
            int removed = 0;
            while (removed < deaths && alive[f].Count > f.minimum) { RemoveLast(f); removed++; }

            var spawned = new List<Vector2>();
            foreach (var anchor in anchors)
            {
                if (alive[f].Count >= f.maximum) break;
                spawned.Add(Spawn(f, anchor));
            }

            if (logTicks)
            {
                string where = spawned.Count > 0 ? " at " + string.Join(", ", spawned.ConvertAll(p => p.ToString("F1"))) : "";
                string islands = string.Join("/", clusters.ConvertAll(c => c.Count));
                Debug.Log($"[Tick] {f.name}: {alive[f].Count} alive (islands {islands}, +{spawned.Count} spawned{where}, -{removed} removed)");
            }

            var samples = history[f];
            samples.Add(alive[f].Count);
            if (samples.Count > maxSamples) samples.RemoveAt(0);
        }
    }

    // Groups the members of a faction into islands: two members closer than mateRadius are on the same island
    List<List<Entity>> Clusters(FactionData f)
    {
        var members = alive[f];
        Vector2 size = world.PointAt(Vector2.one) - world.PointAt(Vector2.zero);
        float radius = mateRadius * Mathf.Abs(size.x); // mateRadius is a fraction of the area
        float sqrRadius = radius * radius;

        // Union-find: islands can be chains of neighbours
        var parent = new int[members.Count];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;
        int Find(int i)
        {
            while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; }
            return i;
        }

        for (int i = 0; i < members.Count; i++)
            for (int j = i + 1; j < members.Count; j++)
            {
                Vector2 delta = members[i].transform.position - members[j].transform.position;
                if (delta.sqrMagnitude <= sqrRadius) parent[Find(i)] = Find(j);
            }

        var groups = new Dictionary<int, List<Entity>>();
        for (int i = 0; i < members.Count; i++)
        {
            int root = Find(i);
            if (!groups.TryGetValue(root, out var group)) groups[root] = group = new List<Entity>();
            group.Add(members[i]);
        }
        return new List<List<Entity>>(groups.Values);
    }

    // anchor: where the newborn appears (around the parents). Without it, a random living member is used.
    Vector2 Spawn(FactionData f, Vector2? anchor = null)
    {
        var position = SpawnPosition(f, anchor);
        var e = Instantiate(prefab, position, Quaternion.identity, transform);
        e.Init(f, world);
        alive[f].Add(e);
        return position;
    }

    Vector2 SpawnPosition(FactionData f, Vector2? givenAnchor)
    {
        float s = spread / (1f + concentration * imbalance);
        var members = alive[f];

        // Without a given anchor, pick a random living member (initial population).
        // With no member left, fall back to the fixed spawn center.
        Vector2 anchor;
        if (givenAnchor.HasValue)
            anchor = givenAnchor.Value;
        else if (members.Count > 0)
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

        if (showGraph) DrawGraph();
    }

    // One line per faction (its color), a faint horizontal line at its target, newest tick on the right
    void DrawGraph()
    {
        var area = new Rect(Screen.width - graphSize.x - 10f, 10f, graphSize.x, graphSize.y);
        GUI.color = new Color(0f, 0f, 0f, 0.5f);
        GUI.DrawTexture(area, Texture2D.whiteTexture);

        float top = 1f;
        foreach (var f in factions)
        {
            if (f == null || !history.ContainsKey(f)) continue;
            top = Mathf.Max(top, f.target);
            foreach (int v in history[f]) top = Mathf.Max(top, v);
        }
        top *= 1.1f;

        float step = area.width / (maxSamples - 1);
        foreach (var f in factions)
        {
            if (f == null || !history.ContainsKey(f)) continue;

            GUI.color = new Color(f.color.r, f.color.g, f.color.b, 0.3f);
            float targetY = area.yMax - area.height * f.target / top;
            GUI.DrawTexture(new Rect(area.x, targetY, area.width, 1f), Texture2D.whiteTexture);

            GUI.color = f.color;
            var samples = history[f];
            for (int i = 1; i < samples.Count; i++)
            {
                float y0 = area.yMax - area.height * samples[i - 1] / top;
                float y1 = area.yMax - area.height * samples[i] / top;
                float x = area.x + (maxSamples - samples.Count + i) * step;
                GUI.DrawTexture(new Rect(x, Mathf.Min(y0, y1), Mathf.Max(step, 2f), Mathf.Abs(y1 - y0) + 2f), Texture2D.whiteTexture);
            }
        }
        GUI.color = Color.white;
    }
}
