using System;
using UnityEngine;

/// <summary>
/// Core gameplay logic of the bacteria:
/// - grows every time it eats a resource
/// - must eat "quota" resources every "interval" seconds, otherwise it dies.
///   The quota increases after each successful cycle.
/// Requires a Collider2D (Is Trigger) on the bacteria, and a Rigidbody2D (already required by the movement script).
/// </summary>
public class BacteriaHunger : MonoBehaviour
{
    [Header("Growth")]
    [Tooltip("Scale added per resource eaten, in Unity units. 1px = 1 / sprite Pixels Per Unit (0.01 if PPU = 100).")]
    [SerializeField] private float growthPerResource = 0.01f;

    [Header("Hunger")]
    [Tooltip("Duration (s) of a cycle")]
    [SerializeField] private float interval = 10f;
    [Tooltip("Resources to eat during the first cycle")]
    [SerializeField] private int startingQuota = 3;
    [Tooltip("Extra resources required at each new cycle")]
    [SerializeField] private int quotaIncreasePerCycle = 1;
    [Tooltip("Reduces the cycle duration (s) at each cycle, 0 = constant")]
    [SerializeField] private float intervalDecreasePerCycle = 0f;
    [SerializeField] private float minInterval = 3f;

    public int CurrentQuota { get; private set; }
    public int EatenThisCycle { get; private set; }
    public float TimeLeft { get; private set; }
    public int CycleCount { get; private set; }
    public bool IsDead { get; private set; }

    /// <summary>(eaten, quota) - for the UI</summary>
    public event Action<int, int> OnEaten;
    /// <summary>A new cycle started (cycle number, quota)</summary>
    public event Action<int, int> OnCycleStarted;
    public event Action OnStarved;

    private float currentInterval;

    private void Awake()
    {
        Initialize();
    }

    /// <summary>Sets the starting quota and timer. Called by Awake; public so EditMode tests can call it (Awake does not run there).</summary>
    public void Initialize()
    {
        currentInterval = interval;
        CurrentQuota = startingQuota;
        TimeLeft = currentInterval;
    }

    private void Start()
    {
        OnCycleStarted?.Invoke(CycleCount, CurrentQuota);
    }

    private void Update()
    {
        Tick(Time.deltaTime);
    }

    /// <summary>Advances the hunger timer. Called every frame by Update.</summary>
    public void Tick(float deltaTime)
    {
        if (IsDead)
            return;

        TimeLeft -= deltaTime;
        if (TimeLeft > 0f)
            return;

        if (EatenThisCycle >= CurrentQuota)
            StartNextCycle();
        else
            Die();
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (IsDead || !other.TryGetComponent(out Resource resource))
            return;

        resource.Consume();
        Eat();
    }

    /// <summary>Registers one eaten resource: counts it toward the quota and grows.</summary>
    public void Eat()
    {
        if (IsDead)
            return;

        EatenThisCycle++;
        Grow();
        OnEaten?.Invoke(EatenThisCycle, CurrentQuota);
    }

    private void Grow()
    {
        transform.localScale += new Vector3(growthPerResource, growthPerResource, 0f);
    }

    private void StartNextCycle()
    {
        CycleCount++;
        CurrentQuota += quotaIncreasePerCycle;
        EatenThisCycle = 0;
        currentInterval = Mathf.Max(minInterval, currentInterval - intervalDecreasePerCycle);
        TimeLeft = currentInterval;
        OnCycleStarted?.Invoke(CycleCount, CurrentQuota);
    }

    private void Die()
    {
        IsDead = true;
        OnStarved?.Invoke();
    }
}
