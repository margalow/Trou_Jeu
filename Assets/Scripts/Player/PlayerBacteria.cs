using UnityEngine;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(CircleCollider2D))]
public class PlayerBacteria : MonoBehaviour
{
    public FactionManager factionManager;
    [SerializeField] float timeBeforeGameOver = 5f;
    [Header("Growth")]
    [Tooltip("Scale added each time the bacteria grows (1px = 0.01 if PPU = 100)")]
    [SerializeField] float growthStep = 0.01f;
    [Tooltip("Number of consumptions needed for one growth step")]
    [SerializeField] int consumptionsPerGrowth = 10;

    CircleCollider2D col;
    SpriteRenderer sprite;
    BacteriaMovement movement;
    float timeSinceLastConsumption;
    float initialMaxSpeed = 8f;
    int consumedCount;

    public float TimeSinceLastConsumption => timeSinceLastConsumption;

    void Awake()
    {
        col = GetComponent<CircleCollider2D>();
        sprite = GetComponentInChildren<SpriteRenderer>();
        movement = GetComponent<BacteriaMovement>();
        col.isTrigger = true;
        timeSinceLastConsumption = timeBeforeGameOver;
    }

    void Start()
    {
        if (factionManager == null)
            factionManager = FindFirstObjectByType<FactionManager>();
        factionManager.Consommee += OnConsume;
    }

    void Update()
    {
        timeSinceLastConsumption -= Time.deltaTime;
        if (timeSinceLastConsumption <= 0f)
            GameOver();
    }

    void OnTriggerStay2D(Collider2D collision)
    {
        if (collision.TryGetComponent(out Entite e))
            factionManager.Consommer(e);
    }

    void OnConsume(FactionData faction)
    {
        timeSinceLastConsumption = timeBeforeGameOver;
        consumedCount++;
        if (consumedCount % Mathf.Max(1, consumptionsPerGrowth) == 0)
            transform.localScale += new Vector3(growthStep, growthStep, 0f);
        movement.SetMaxSpeed(initialMaxSpeed * Mathf.Pow(1.05f, transform.localScale.x));
        sprite.color = Color.Lerp(sprite.color, faction.couleur, 0.1f);
    }

    void GameOver()
    {
        Debug.Log("GAME OVER - Starved!");
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    void OnDestroy()
    {
        if (factionManager != null)
            factionManager.Consommee -= OnConsume;
    }
}
