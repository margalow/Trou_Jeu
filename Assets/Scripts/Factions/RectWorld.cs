using UnityEngine;

public class RectWorld : World
{
    [SerializeField] Rect area = new Rect(-8f, -4.5f, 16f, 9f);

    public override Vector2 RandomPoint() => new(
        Random.Range(area.xMin, area.xMax),
        Random.Range(area.yMin, area.yMax));

    public override Vector2 PointAt(Vector2 relative) => new(
        area.xMin + relative.x * area.width,
        area.yMin + relative.y * area.height);

    public override bool Contains(Vector2 point) => area.Contains(point);

    public override Vector2 Constrain(Vector2 point, ref Vector2 direction)
    {
        if (point.x < area.xMin || point.x > area.xMax) direction.x = -direction.x;
        if (point.y < area.yMin || point.y > area.yMax) direction.y = -direction.y;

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
