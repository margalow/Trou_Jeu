using System;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The player: eats the entities it touches, grows, and must eat a quota of entities every cycle.
/// The quota increases after each successful cycle, otherwise the bacteria starves (game over).
/// </summary>
[RequireComponent(typeof(CircleCollider2D))]
public class PlayerBacteria : MonoBehaviour
{
    public FactionManager factionManager;

    [Header("Growth")]
    [Tooltip("Scale added each time the bacteria grows (1px = 0.01 if PPU = 100)")]
    [SerializeField] float growthStep = 0.01f;
    [Tooltip("Number of consumptions needed for one growth step")]
    [SerializeField] int consumptionsPerGrowth = 10;

    [Header("Score")]
    [Tooltip("Points per eaten entity, the same for every faction")]
    [SerializeField] int pointsPerEntity = 1;

    [Header("Hunger")]
    [Tooltip("Duration (s) of a cycle")]
    [SerializeField] float interval = 10f;
    [Tooltip("Entities to eat during the first cycle")]
    [SerializeField] int startingQuota = 3;
    [Tooltip("Extra entities required at each new cycle")]
    [SerializeField] int quotaIncreasePerCycle = 1;
    [Tooltip("Reduces the cycle duration (s) at each cycle, 0 = constant")]
    [SerializeField] float intervalDecreasePerCycle = 0f;
    [SerializeField] float minInterval = 3f;
    [Tooltip("Seconds left in a cycle when the countdown turns red and the camera starts to zoom in")]
    [SerializeField] float dangerTime = 3f;

    CircleCollider2D col;
    SpriteRenderer sprite;
    BacteriaMovement movement;
    float currentInterval;
    int consumedCount;

    public int CurrentQuota { get; private set; }
    public float EatenThisCycle { get; private set; } // number of entities eaten this cycle
    public float TimeLeft { get; private set; }
    public int CycleCount { get; private set; }
    public int Score { get; private set; } // total points of everything eaten
    public float SurvivalTime { get; private set; } // seconds since the player was enabled
    /// <summary>0 = safe, rising to 1 when the cycle ends with the quota not reached</summary>
    public float DangerLevel => EatenThisCycle >= CurrentQuota ? 0f : 1f - Mathf.Clamp01(TimeLeft / dangerTime);

    /// <summary>(eaten, quota) - for the UI</summary>
    public event Action<float, int> OnEaten;
    /// <summary>A new cycle started (cycle number, quota) - for the UI</summary>
    public event Action<int, int> OnCycleStarted;
    /// <summary>The bacteria starved (final score, survival time in s) - for the UI. Without subscribers the scene is reloaded.</summary>
    public event Action<int, float> OnGameOver;

    void Awake()
    {
        col = GetComponent<CircleCollider2D>();
        sprite = GetComponentInChildren<SpriteRenderer>();
        movement = GetComponent<BacteriaMovement>();
        col.isTrigger = true;

        currentInterval = interval;
        CurrentQuota = startingQuota;
        TimeLeft = currentInterval;
    }

    void Start()
    {
        if (factionManager == null)
            factionManager = FindAnyObjectByType<FactionManager>();
        factionManager.Consumed += OnConsume;
        OnCycleStarted?.Invoke(CycleCount, CurrentQuota);
    }

    void Update()
    {
        SurvivalTime += Time.deltaTime;
        TimeLeft -= Time.deltaTime;
        if (TimeLeft > 0f) return;

        // Time ran out: the quota is checked on every meal, so reaching this point means starvation
        GameOver();
    }

    void OnTriggerStay2D(Collider2D collision)
    {
        if (collision.TryGetComponent(out Entity e))
            factionManager.Consume(e);
    }

    void OnConsume(FactionData faction)
    {
        Score += pointsPerEntity;
        EatenThisCycle++; // every entity counts as one, whatever its faction
        consumedCount++;
        if (consumedCount % Mathf.Max(1, consumptionsPerGrowth) == 0)
            transform.localScale += new Vector3(growthStep, growthStep, 0f);
        movement.SetSpeedMultiplier(Mathf.Pow(1.05f, transform.localScale.x));
        sprite.color = Color.Lerp(sprite.color, faction.color, 0.1f);
        OnEaten?.Invoke(EatenThisCycle, CurrentQuota);

        // Quota reached: start the next cycle right away, which resets the timer
        if (EatenThisCycle >= CurrentQuota)
            StartNextCycle();
    }

    void StartNextCycle()
    {
        CycleCount++;
        CurrentQuota += quotaIncreasePerCycle;
        EatenThisCycle = 0;
        currentInterval = Mathf.Max(minInterval, currentInterval - intervalDecreasePerCycle);
        TimeLeft = currentInterval;
        OnCycleStarted?.Invoke(CycleCount, CurrentQuota);
    }

    // Placeholder display of the hunger quota (the real UI can subscribe to OnEaten / OnCycleStarted instead)
    void OnGUI()
    {
        bool done = EatenThisCycle >= CurrentQuota;
        var style = new GUIStyle(GUI.skin.label) { fontSize = 28, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        style.normal.textColor = done ? Color.green : (TimeLeft < dangerTime ? Color.red : Color.white);
        GUI.Label(new Rect(0f, Screen.height - 60f, Screen.width, 50f),
            $"Eat {EatenThisCycle:0.#} / {CurrentQuota}   -   {Mathf.Max(0f, TimeLeft):0.0}s   (cycle {CycleCount + 1})   -   Score {Score}", style);
    }

    void GameOver()
    {
        Debug.Log($"GAME OVER - Starved! (cycle {CycleCount}, ate {EatenThisCycle}/{CurrentQuota}, score {Score}, time {SurvivalTime:0.0}s)");
        if (OnGameOver != null)
        {
            enabled = false; // stop the hunger timer, the UI handles what comes next
            OnGameOver.Invoke(Score, SurvivalTime);
            return;
        }
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    void OnDestroy()
    {
        if (factionManager != null)
            factionManager.Consumed -= OnConsume;
    }
}
