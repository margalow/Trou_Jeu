using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Shows the last eaten entities as balls that roll around inside the player's body.</summary>
[RequireComponent(typeof(JellyBlob))]
public class Stomach : MonoBehaviour
{
    [SerializeField] GameObject mealPrefab; // Food_Base: children "Outline" and "Color" (tinted)
    [SerializeField, Min(1)] int capacity = 5;
    [SerializeField] float size = 0.12f; // diameter of the smallest ball
    [SerializeField] float distance = 0.21f; // from the body center, when the ball appears

    class Ball
    {
        public GameObject meal;
        public SpriteRenderer fill; // takes the faction color
        public Vector2 pos, vel; // world units, relative to the body center
        public float radius;     // world units
    }

    Ball[] balls;
    int next; // oldest ball, replaced by the next meal
    float time;
    float mealWidth; // diameter of the prefab at scale 1
    JellyBlob blob;
    FactionManager factionManager;

    void Start()
    {
        blob = GetComponent<JellyBlob>();
        var outline = mealPrefab.transform.Find("Outline").GetComponent<SpriteRenderer>();
        mealWidth = outline.sprite.bounds.size.x * outline.transform.localScale.x;
        balls = new Ball[capacity];
        for (int i = 0; i < capacity; i++)
        {
            var meal = Instantiate(mealPrefab, transform);
            meal.AddComponent<SortingGroup>().sortingOrder = 2; // above the body (0), one ball at a time
            var fill = meal.transform.Find("Color").GetComponent<SpriteRenderer>();
            fill.sortingOrder = 1; // above the outline
            meal.SetActive(false); // hidden until the first meal

            float angle = i * Mathf.PI * 2f / capacity;
            balls[i] = new Ball { meal = meal, fill = fill, pos = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance };
        }

        factionManager = FindAnyObjectByType<FactionManager>();
        factionManager.Consumed += OnConsume;
    }

    void OnConsume(FactionData faction)
    {
        var ball = balls[next];
        ball.fill.color = faction.color;
        float diameter = size * Random.Range(1f, 2f);
        ball.meal.transform.localScale = Vector3.one * (diameter / mealWidth);
        ball.meal.SetActive(true);
        next = (next + 1) % balls.Length;
    }

    // After JellyBlob.Update, so the balls use the skin drawn this frame
    void LateUpdate()
    {
        float dt = Mathf.Min(Time.deltaTime, 1f / 30f);
        if (dt > 0f) Simulate(dt);
    }

    void Simulate(float dt)
    {
        foreach (var ball in balls)
            ball.radius = ball.meal.transform.lossyScale.x * mealWidth / 2f; // the body grows

        const int sub = 3;
        for (int s = 0; s < sub; s++) Step(dt / sub);

        foreach (var ball in balls)
        {
            Vector2 p = blob.Center + ball.pos;
            ball.meal.transform.position = new Vector3(p.x, p.y, transform.position.z);
        }
    }

    void Step(float dt)
    {
        time += dt;
        float bodyRadius = blob.radius;
        Vector2 acc = Vector2.ClampMagnitude(blob.Acceleration, bodyRadius * 60f);

        // The body acceleration throws the balls backward; gentle wander and weak pull to the center
        for (int i = 0; i < balls.Length; i++)
        {
            var ball = balls[i];
            float phase = i * 1.9f;
            var wander = new Vector2(Mathf.Sin(time * .7f + phase), Mathf.Cos(time * .6f + phase * 1.3f)) * (bodyRadius * .8f);
            ball.vel += (wander - acc * .25f - ball.pos * 3f) * dt;
            ball.vel *= 1f - 2.4f * dt;
            ball.pos += ball.vel * dt;
        }

        for (int i = 0; i < balls.Length; i++)
            for (int j = i + 1; j < balls.Length; j++)
                if (balls[i].meal.activeSelf && balls[j].meal.activeSelf)
                    Collide(balls[i], balls[j]);

        foreach (var ball in balls)
            if (ball.meal.activeSelf) KeepInside(ball);
    }

    static void Collide(Ball a, Ball b)
    {
        Vector2 delta = b.pos - a.pos;
        float d = delta.magnitude, min = a.radius + b.radius;
        if (d >= min || d < 0.0001f) return;

        Vector2 n = delta / d;
        a.pos -= n * ((min - d) / 2f);
        b.pos += n * ((min - d) / 2f);
        float approach = Vector2.Dot(a.vel - b.vel, n);
        if (approach <= 0f) return;
        a.vel -= n * (approach * .9f);
        b.vel += n * (approach * .9f);
    }

    // Bounces the ball off the skin, and bumps the skin outward.
    // shortcut: only tests the skin along the ball's direction, sample its neighbours if balls poke out of narrow parts
    void KeepInside(Ball ball)
    {
        float d = ball.pos.magnitude;
        if (d < 0.0001f) return;

        Vector2 n = ball.pos / d;
        float angle = Mathf.Atan2(n.y, n.x);
        var skin = blob.SkinAt(angle);
        float limit = Mathf.Max(skin.radius - ball.radius, 0f);
        if (d <= limit) return;

        ball.pos = n * limit;
        float impact = Vector2.Dot(ball.vel, n) - skin.speed;
        if (impact <= 0f) return;
        ball.vel -= n * (impact * 1.5f);
        blob.PushSkin(angle, Mathf.Min(impact * .2f, blob.radius * .5f));
    }

    void OnDestroy()
    {
        if (factionManager != null) factionManager.Consumed -= OnConsume;
    }
}
