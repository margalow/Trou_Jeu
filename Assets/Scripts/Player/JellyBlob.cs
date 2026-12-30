using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class JellyBlob : MonoBehaviour
{
    [Header("Rendering")]
    public Material material;           // material using the Jelly/Blob shader

    [Header("Shape")]
    public int points = 80;
    public float radius = 1.2f;
    public float outlineWidth = 0.07f;
    public float growSmoothing = 10f;   // how fast the radius eases toward its target size

    [Header("Anchor")]
    [Range(0, 1)] public float drift = 0.1f;    // 0 = perfectly fixed, higher = body slides toward the mouse
    public float pullAmount = 0.6f;             // how much the side facing the mouse bulges
    public float maxPullDistance = 6f;          // mouse distance (in radii) where the pull maxes out

    [Header("Jelly feel")]
    public float spring = 140f;
    public float damping = 5f;
    public float neighbour = 900f;      // wave speed along the skin
    public float inertia = 0.06f;       // jiggle on acceleration
    public float followStiffness = 28f;
    public float followDamping = 7f;
    public float stretchAmount = 1f;
    public float squishImpulse = 0.09f; // click squish strength

    Mesh mesh;
    Vector3[] verts;
    float[] r, v, nr, ang;
    Vector2 pos, vel, target, anchor;
    float t;
    float targetRadius;

    /// <summary>Permanently increases (or decreases, if negative) the blob size. The change is eased in.</summary>
    public void Grow(float amount)
    {
        targetRadius = Mathf.Max(0.1f, targetRadius + amount);
    }

    /// <summary>World position the body is drawn around.</summary>
    public Vector2 Center { get; private set; }
    /// <summary>Acceleration of the simulated body during the last frame.</summary>
    public Vector2 Acceleration { get; private set; }

    /// <summary>Distance from the center to the skin, and outward speed of the skin, at an angle in radians.</summary>
    public (float radius, float speed) SkinAt(float angle)
    {
        var (i, j, f) = SkinPoints(angle);
        return (Mathf.Lerp(r[i], r[j], f), Mathf.Lerp(v[i], v[j], f));
    }

    /// <summary>Pushes the skin outward at an angle in radians.</summary>
    public void PushSkin(float angle, float speed)
    {
        var (i, j, _) = SkinPoints(angle);
        v[i] += speed;
        v[j] += speed;
    }

    // The two skin points around an angle, and how far the angle is between them (0..1)
    (int, int, float) SkinPoints(float angle)
    {
        float u = Mathf.Repeat(angle / (Mathf.PI * 2f), 1f) * points;
        int i = (int)u;
        return (i % points, (i + 1) % points, u - i);
    }

    struct Lobe { public float a, s, w, k, ph; }
    Lobe[] lobes;

    void Start()
    {
        int N = points;
        targetRadius = radius;
        r = new float[N]; v = new float[N]; nr = new float[N]; ang = new float[N];
        for (int i = 0; i < N; i++)
        {
            ang[i] = i * Mathf.PI * 2f / N;
            r[i] = radius;
        }

        // Lobes act like limbs that slowly drift around the body
        lobes = new Lobe[4];
        for (int i = 0; i < 4; i++)
            lobes[i] = new Lobe { a = i * 1.7f, s = .15f + i * .07f, w = .22f + i * .03f, k = .9f - i * .1f, ph = i * 2.3f };

        pos = target = anchor = transform.position;

        // Vertex layout:
        // 0                 : center
        // 1 .. N            : fill rim
        // N+1 .. 2N         : outline inner edge
        // 2N+1 .. 3N        : outline outer edge
        verts = new Vector3[1 + 3 * N];

        // UVs feed the shader: x = distance from center (0..1), y > 0.5 = outline strip
        var uvs = new Vector2[verts.Length];
        uvs[0] = new Vector2(0, 0);
        for (int i = 0; i < N; i++)
        {
            uvs[1 + i]         = new Vector2(1, 0);
            uvs[1 + N + i]     = new Vector2(0, 1);
            uvs[1 + 2 * N + i] = new Vector2(0, 1);
        }

        var tris = new int[N * 3 + N * 6];
        int k = 0;
        for (int i = 0; i < N; i++)
        {
            int j = (i + 1) % N;

            // fill fan
            tris[k++] = 0; tris[k++] = 1 + j; tris[k++] = 1 + i;

            // outline quad
            int ai = 1 + N + i,     aj = 1 + N + j;
            int bi = 1 + 2 * N + i, bj = 1 + 2 * N + j;
            tris[k++] = ai; tris[k++] = aj; tris[k++] = bi;
            tris[k++] = aj; tris[k++] = bj; tris[k++] = bi;
        }

        mesh = new Mesh { name = "JellyBlob" };
        mesh.MarkDynamic();
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris;
        GetComponent<MeshFilter>().sharedMesh = mesh;

        var mr = GetComponent<MeshRenderer>();
        mr.sharedMaterial = material != null ? material : new Material(Shader.Find("Jelly/Blob"));
        mr.sortingLayerName = "Default";
        mr.sortingOrder = 0;

        // Build immediately, even before the first touch or while paused.
        Rebuild();
    }

    void Update()
    {
        var cam = Camera.main;
        target = transform.position;
        bool pressed = false;
        if (cam != null && BacteriaMovement.TryReadPointer(out Vector2 screen, out pressed))
            target = cam.ScreenToWorldPoint(new Vector3(screen.x, screen.y, -cam.transform.position.z));

        if (pressed)
            for (int i = 0; i < points; i++) v[i] -= radius * squishImpulse * 60f;

        // Paused (timeScale 0): dt = 0 would make Step divide 0 by 0 (NaN) and corrupt the mesh for good
        float dt = Mathf.Min(Time.deltaTime, 1f / 30f);
        if (dt <= 0f) return;

        // Ease the radius toward its target so growth looks smooth
        radius = Mathf.Lerp(radius, targetRadius, 1f - Mathf.Exp(-growSmoothing * dt));

        Vector2 oldVel = vel;
        const int sub = 3;
        for (int s = 0; s < sub; s++) Step(dt / sub);
        Acceleration = (vel - oldVel) / dt;

        Rebuild();
    }

    float BaseRadius(float a)
    {
        float k = 1f + .08f * Mathf.Sin(3 * a + t * .9f) + .06f * Mathf.Sin(5 * a - t * 1.3f);
        foreach (var L in lobes)
        {
            float c = L.a + t * L.s + Mathf.Sin(t * .7f + L.ph) * .5f;
            float d = Mathf.DeltaAngle(a * Mathf.Rad2Deg, c * Mathf.Rad2Deg) * Mathf.Deg2Rad;
            k += L.k * Mathf.Exp(-(d * d) / (2 * L.w * L.w)) * (1f + .25f * Mathf.Sin(t * 1.6f + L.ph));
        }
        return radius * .85f * k;
    }

    void Step(float dt)
    {
        int N = points;
        t += dt;

        // Virtual center follows the mouse with a springy lag (drives stretch + jiggle)
        Vector2 oldVel = vel;
        vel += ((target - pos) * followStiffness - vel * followDamping) * dt;
        pos += vel * dt;
        Vector2 acc = (vel - oldVel) / dt;

        float sp = vel.magnitude;
        Vector2 vd = sp > 0.01f ? vel / sp : Vector2.zero;
        float stretch = Mathf.Min(sp / (radius * 14f), .6f) * stretchAmount;

        // Bulge toward the mouse, relative to the player position
        Vector2 toMouse = target - (Vector2)transform.position;
        float dist = toMouse.magnitude;
        Vector2 pd = dist > 0.001f ? toMouse / dist : Vector2.zero;
        float pull = Mathf.Clamp01(dist / (radius * maxPullDistance)) * pullAmount;

        for (int i = 0; i < N; i++)
        {
            Vector2 n = new Vector2(Mathf.Cos(ang[i]), Mathf.Sin(ang[i]));
            float along = Vector2.Dot(n, vd);   // +1 = front, -1 = back

            // Squash & stretch: front bulges, sides pinch, rear trails a tail
            float tgt = BaseRadius(ang[i]) * (1f + stretch * (along * along * 1.1f - .35f));
            if (along < 0) tgt += radius * stretch * 1.2f * Mathf.Pow(-along, 3);

            // Pull toward the mouse
            float toward = Vector2.Dot(n, pd);
            if (toward > 0) tgt += radius * pull * Mathf.Pow(toward, 3) * 1.5f;
            else            tgt *= 1f - pull * 0.15f * (-toward);

            float l = r[(i + N - 1) % N], rr = r[(i + 1) % N];
            float f = (tgt - r[i]) * spring - v[i] * damping;  // spring + damping
            f += (l + rr - 2 * r[i]) * neighbour;               // waves along the skin
            f -= Vector2.Dot(acc, n) * inertia;                 // inertia jiggle
            v[i] += f * dt;
            nr[i] = r[i] + v[i] * dt;
        }
        System.Array.Copy(nr, r, N);
    }

    void Rebuild()
    {
        int N = points;

        // Drawn around the player's real position, with a small slide toward the simulated position
        Vector2 body = transform.position;
        Vector2 offset = Vector2.ClampMagnitude((pos - body) * drift, radius * 0.8f);
        Vector3 center = new Vector3(body.x + offset.x, body.y + offset.y, 0);

        Center = center;

        verts[0] = transform.InverseTransformPoint(center);
        for (int i = 0; i < N; i++)
        {
            Vector3 n = new Vector3(Mathf.Cos(ang[i]), Mathf.Sin(ang[i]), 0);
            Vector3 p = transform.InverseTransformPoint(center + n * r[i]);
            verts[1 + i] = p;
            verts[1 + N + i] = p;
            verts[1 + 2 * N + i] = transform.InverseTransformPoint(center + n * (r[i] + outlineWidth));
        }
        mesh.vertices = verts;
        mesh.RecalculateBounds();
    }
}
