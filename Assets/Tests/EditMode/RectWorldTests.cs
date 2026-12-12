using NUnit.Framework;
using UnityEngine;

public class RectWorldTests
{
    private GameObject go;
    private RectWorld world;

    [SetUp]
    public void SetUp()
    {
        go = new GameObject("World");
        world = go.AddComponent<RectWorld>();
        world.Width = 20f;
        world.Height = 10f;
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(go);
    }

    private Vector2 Clamp(Vector2 point)
    {
        Vector2 direction = Vector2.right; // not used by the player, only the position matters
        return world.Constrain(point, ref direction);
    }

    [Test]
    public void SetSize_ChangesBounds_CenteredOnOrigin()
    {
        Assert.AreEqual(new Rect(-10f, -5f, 20f, 10f), world.Bounds);
    }

    [Test]
    public void Size_CannotBeSetBelowOne()
    {
        world.Width = -5f;
        world.Height = 0f;
        Assert.AreEqual(1f, world.Width);
        Assert.AreEqual(1f, world.Height);
    }

    [Test]
    public void Constrain_PointInside_IsUnchanged()
    {
        Assert.AreEqual(new Vector2(3f, -2f), Clamp(new Vector2(3f, -2f)));
    }

    [Test]
    public void Constrain_PointOutside_StopsAtTheEdge()
    {
        Assert.AreEqual(new Vector2(10f, 5f), Clamp(new Vector2(50f, 99f)));
        Assert.AreEqual(new Vector2(-10f, -5f), Clamp(new Vector2(-50f, -99f)));
    }

    [Test]
    public void Constrain_FollowsANewSize()
    {
        world.Width = 40f;
        Assert.AreEqual(new Vector2(20f, 0f), Clamp(new Vector2(30f, 0f)));
    }
}
