using UnityEngine;

public class RectWorld : World
{
    [Header("Size (world units, centered on the origin)")]
    [Min(1f)] [SerializeField] float width = 48f;
    [Min(1f)] [SerializeField] float height = 27f;

    public float Width
    {
        get => width;
        set => width = Mathf.Max(1f, value);
    }

    public float Height
    {
        get => height;
        set => height = Mathf.Max(1f, value);
    }

    // Computed on each call so Inspector edits and the setters apply right away
    Rect area => new Rect(-width / 2f, -height / 2f, width, height);

    public override Rect Bounds => area;

    public override Vector2 RandomPoint() => new(
        Random.Range(area.xMin, area.xMax),
        Random.Range(area.yMin, area.yMax));

    public override Vector2 PointAt(Vector2 relative) => new(
        area.xMin + relative.x * area.width,
        area.yMin + relative.y * area.height);

    public override bool Contains(Vector2 point) => area.Contains(point);

    public override Vector2 Constrain(Vector2 point, ref Vector2 direction)
    {
        // Only reflect when heading outward, so an entity never flips back and forth on the edge
        if ((point.x < area.xMin && direction.x < 0f) || (point.x > area.xMax && direction.x > 0f)) direction.x = -direction.x;
        if ((point.y < area.yMin && direction.y < 0f) || (point.y > area.yMax && direction.y > 0f)) direction.y = -direction.y;

        return new Vector2(
            Mathf.Clamp(point.x, area.xMin, area.xMax),
            Mathf.Clamp(point.y, area.yMin, area.yMax));
    }

    void OnDrawGizmos()
    {
        Gizmos.color = Color.green;
        Gizmos.DrawWireCube(area.center, area.size);
    }
}
