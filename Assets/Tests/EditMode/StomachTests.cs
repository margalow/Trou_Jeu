using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public class StomachTests
{
    private GameObject managerGo;
    private GameObject bodyGo;
    private FactionData faction;

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(bodyGo);
        Object.DestroyImmediate(managerGo);
        Object.DestroyImmediate(faction);
    }

    private static void Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);

    [Test]
    public void Balls_StayInsideTheSkin_WhenTheBodyIsShaken()
    {
        managerGo = new GameObject("Manager", typeof(FactionManager));
        faction = ScriptableObject.CreateInstance<FactionData>();
        faction.color = Color.green;
        var mealPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Food/Food_Base.prefab");

        bodyGo = new GameObject("Body", typeof(JellyBlob));
        var blob = bodyGo.GetComponent<JellyBlob>();
        blob.radius = 0.5f;
        var stomach = bodyGo.AddComponent<Stomach>();
        typeof(Stomach).GetField("mealPrefab", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(stomach, mealPrefab);

        // Start() does not run in edit mode: call it by hand
        Call(blob, "Start");
        Call(stomach, "Start");
        for (int i = 0; i < 6; i++) Call(stomach, "OnConsume", faction); // one more than the capacity

        var meals = bodyGo.GetComponentsInChildren<SortingGroup>();
        Assert.AreEqual(5, meals.Length);
        var balls = new SpriteRenderer[meals.Length]; // the outlines give the size of the balls
        for (int i = 0; i < meals.Length; i++)
        {
            balls[i] = meals[i].transform.Find("Outline").GetComponent<SpriteRenderer>();
            Assert.AreEqual(Color.white, balls[i].color);
            Assert.AreEqual(faction.color, meals[i].transform.Find("Color").GetComponent<SpriteRenderer>().color);
        }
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
