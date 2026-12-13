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
    [SerializeField] float birthDistance = 0.02f; // a newborn appears between half this and this distance from its parent, as a fraction of the area

    [Header("Effect")]
    [SerializeField] Material burstMaterial;     // round particle material
    ParticleSystem burst;                        // created in Awake
    [Min(0)]
    [SerializeField] int burstCount = 12;        // particles per consumption
    [Min(0f)]
    [SerializeField] float burstSpeed = 3f;      // outward speed of each particle

    [SerializeField] AudioClip consumeSound;     // played at each consumption
    AudioSource audioSource;                     // created in Awake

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
    readonly Dictionary<FactionData, List<int>> history = new(); // population at each tick, for the graph
    readonly Stack<Entity> pool = new(); // consumed entities waiting to be reused
    readonly Dictionary<FactionData, int> eatenThisTick = new();       // what the player ate since the last tick
    Vector2 areaSize;                    // world size, computed once
    float timer;
    int tickCount;
    float imbalance; // mean distance of the population ratios to 1, set by Balance()

    void Awake()
    {
        // Fallback so existing scenes keep working without manual setup
        if (world == null) world = GetComponent<World>();
        if (world == null) world = gameObject.AddComponent<RectWorld>();
        burst = gameObject.AddComponent<ParticleSystem>(); // created here, so the scene needs no setup
        var main = burst.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World; // old particles stay where they were emitted
        var emission = burst.emission;
        emission.enabled = false; // particles come only from Burst()
        burst.GetComponent<ParticleSystemRenderer>().sharedMaterial = burstMaterial;
        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        areaSize = world.PointAt(Vector2.one) - world.PointAt(Vector2.zero);
    }

    void Start()
    {
        Debug.Log($"FactionManager.Start(): {factions.Length} factions assigned");
        foreach (var f in factions)
        {
            if (f == null) { Debug.Log("  - Faction NULL"); continue; }
            alive[f] = new List<Entity>();
            eatenThisTick[f] = 0;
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
        eatenThisTick[e.Faction]++;
        Burst(e);
        if (consumeSound != null) audioSource.PlayOneShot(consumeSound);
        Consumed?.Invoke(e.Faction);
        Recycle(e);
    }

    // particles fly radially outward from the center of the eaten entity
    void Burst(Entity e)
    {
        var emit = new ParticleSystem.EmitParams { position = e.transform.position, startColor = e.Faction.color };
        for (int i = 0; i < burstCount; i++)
        {
            emit.velocity = UnityEngine.Random.insideUnitCircle.normalized * burstSpeed;
            burst.Emit(emit, 1);
        }
    }

    // recycled by Spawn(): no Destroy/Instantiate garbage at runtime
    void Recycle(Entity e)
    {
        e.gameObject.SetActive(false);
        pool.Push(e);
    }

    // For each faction X: if the player ate X.ceiling or more this tick,
    // every OTHER faction Y loses (number of Y alive * X.rate) entities.
    // Example: eatenRed > redCeiling -> yellowKilled = yellowAlive * redRate, blueKilled = blueAlive * redRate
    void ApplyPressure()
    {
        // Step 1: decide how many die in each faction, using the populations as they are now
        var toKill = new Dictionary<FactionData, int>();
        foreach (var f in factions)
            if (f != null) toKill[f] = 0;
        var summary = new List<string>();
        var details = new Dictionary<FactionData, List<string>>(); // computation of each kill, for the debug log
        foreach (var x in factions)
        {
            if (x == null) continue;
            int eaten = eatenThisTick[x];
            if (logTicks) summary.Add($"{x.name} eaten {eaten}/ceiling {x.ceiling} -> {(Reached(x, eaten) ? "PRESSURE" : "ok")}");
            if (!Reached(x, eaten)) continue;

            foreach (var y in factions)
            {
                if (y == null || y == x) continue;
                int killed = Mathf.RoundToInt(alive[y].Count * x.rate);
                toKill[y] += killed;
                if (logTicks)
                {
                    if (!details.ContainsKey(y)) details[y] = new List<string>();
                    details[y].Add($"{x.name} eaten {eaten} >= ceiling {x.ceiling}: {alive[y].Count} alive * rate {x.rate} = {killed}");
                }
            }
        }
        foreach (var f in factions)
            if (f != null) eatenThisTick[f] = 0;
        tickCount++;
        if (logTicks) Debug.Log($"[Tick #{tickCount}] over-eating: {string.Join(" | ", summary)}");

        // Step 2: kill them
        foreach (var (y, kills) in toKill)
        {
            var members = alive[y];
            for (int i = 0; i < kills && members.Count > 0; i++)
            {
                int index = UnityEngine.Random.Range(0, members.Count);
                var victim = members[index];
                members.RemoveAt(index);
                Recycle(victim); // not Consumed: the player gets nothing from these
            }
            if (logTicks && kills > 0)
                Debug.Log($"[Tick #{tickCount}] {y.name}: {kills} killed by over-eating ({string.Join(" + ", details[y])}), {members.Count} left");
        }
    }

    // the ceiling counts as hit when the player ate at least that many (and at least one) in the tick
    static bool Reached(FactionData x, int eaten) => eaten > 0 && eaten >= x.ceiling;

    float Ratio(FactionData f) => (float)alive[f].Count / f.target;

    void Balance()
    {
        ApplyPressure();

        float gap = 0f;
        int count = 0;
        foreach (var f in factions)
            if (f != null) { gap += Mathf.Abs(1f - Ratio(f)); count++; }
        imbalance = count > 0 ? gap / count : 0f;

        foreach (var f in factions)
        {
            if (f == null) continue;
            // Fixed number of births per tick (f.spawnRate), whatever the population.
            // No natural death: predation is handled by Consume(). An empty faction stays empty (extinction).
            // Spawned in one go: only the count is needed, positions are collected just for the debug log
            int before = alive[f].Count;
            var spawned = logTicks ? new List<Vector2>() : null;
            if (before > 0)
                for (int i = 0; i < f.spawnRate && alive[f].Count < f.maximum; i++)
                {
                    var p = Spawn(f);
                    spawned?.Add(p);
                }
            int spawnedCount = alive[f].Count - before;

            if (logTicks)
            {
                string where = spawnedCount > 0 ? " at " + string.Join(", ", spawned.ConvertAll(p => p.ToString("F1"))) : "";
                Debug.Log($"[Tick] {f.name}: {alive[f].Count} alive (+{spawnedCount} spawned{where})");
            }

            var samples = history[f];
            samples.Add(alive[f].Count);
            if (samples.Count > maxSamples) samples.RemoveAt(0);
        }
    }

    // anchor: where the newborn appears (around the parents). Without it, a random living member is used.
    Vector2 Spawn(FactionData f, Vector2? anchor = null)
    {
        var position = SpawnPosition(f, anchor);
        Entity e;
        if (pool.Count > 0)
        {
            e = pool.Pop();
            e.transform.position = position;
            e.gameObject.SetActive(true);
        }
        else
            e = Instantiate(prefab, position, Quaternion.identity, transform);
        e.Init(f, world);
        alive[f].Add(e);
        return position;
    }

    Vector2 SpawnPosition(FactionData f, Vector2? givenAnchor)
    {
        float s = spread / (1f + concentration * imbalance); // initial population only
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
        Vector2 size = areaSize;
        Vector2 point;
        if (givenAnchor.HasValue)
        {
            // Newborn: right next to its parent, never far from it
            float distance = UnityEngine.Random.Range(0.5f, 1f) * birthDistance * Mathf.Abs(size.x);
            point = anchor;
            // Retry other directions if the point falls outside, otherwise clamping would stack it on the parent at an edge/corner
            for (int attempt = 0; attempt < 8; attempt++)
            {
                point = anchor + UnityEngine.Random.insideUnitCircle.normalized * distance;
                if (world.Contains(point)) break;
            }
        }
        else
            point = anchor + new Vector2(Gauss() * size.x, Gauss() * size.y) * s;

        // Let the world keep the point inside (same as for moving entities)
        var unusedDirection = Vector2.zero;
        return world.Constrain(point, ref unusedDirection);
    }

    // Box-Muller: Unity has no gaussian random
    static float Gauss() =>
        Mathf.Sqrt(-2f * Mathf.Log(1f - UnityEngine.Random.value)) * Mathf.Cos(2f * Mathf.PI * UnityEngine.Random.value);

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
