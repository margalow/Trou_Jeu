using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class StomachTests
{
    private GameObject managerGo;
    private GameObject bodyGo;
    private FactionData faction;
    private Texture2D texture;
    private Sprite sprite;

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(bodyGo);
        Object.DestroyImmediate(managerGo);
        Object.DestroyImmediate(faction);
        Object.DestroyImmediate(sprite);
        Object.DestroyImmediate(texture);
    }

    private static void Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);

    [Test]
    public void Balls_StayInsideTheSkin_WhenTheBodyIsShaken()
    {
        managerGo = new GameObject("Manager", typeof(FactionManager));
        faction = ScriptableObject.CreateInstance<FactionData>();
        texture = new Texture2D(4, 4);
        sprite = Sprite.Create(texture, new Rect(0, 0, 4, 4), Vector2.one / 2f, 4f);

        bodyGo = new GameObject("Body", typeof(JellyBlob));
        var blob = bodyGo.GetComponent<JellyBlob>();
        blob.radius = 0.5f;
        var stomach = bodyGo.AddComponent<Stomach>();
        typeof(Stomach).GetField("sprite", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(stomach, sprite);

        // Start() does not run in edit mode: call it by hand
        Call(blob, "Start");
        Call(stomach, "Start");
        for (int i = 0; i < 6; i++) Call(stomach, "OnConsume", faction); // one more than the capacity

        var balls = bodyGo.GetComponentsInChildren<SpriteRenderer>();
        Assert.AreEqual(5, balls.Length);
        var acceleration = typeof(JellyBlob).GetProperty("Acceleration");
        float travelled = 0f;
        for (int frame = 0; frame < 300; frame++)
        {
            acceleration.SetValue(blob, (frame / 20 % 2 == 0 ? Vector2.right : Vector2.left) * 1000f);
            Vector3 before = balls[0].transform.position;
            Call(stomach, "Simulate", 1f / 60f);
            travelled += Vector3.Distance(before, balls[0].transform.position);

            foreach (var ball in balls)
            {
                Vector2 offset = (Vector2)ball.transform.position - blob.Center;
                float skin = blob.SkinAt(Mathf.Atan2(offset.y, offset.x)).radius;
                Assert.LessOrEqual(offset.magnitude + ball.bounds.extents.x, skin + 0.001f, $"frame {frame}");
            }
        }
        Assert.Greater(travelled, 0.5f, "the balls must move");
    }
}
