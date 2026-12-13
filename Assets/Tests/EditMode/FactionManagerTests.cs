using System.Reflection;
using NUnit.Framework;
using UnityEngine;

public class FactionManagerTests
{
    private GameObject go;
    private GameObject prefabGo;
    private FactionData faction;
    private FactionManager manager;

    [SetUp]
    public void SetUp()
    {
        prefabGo = new GameObject("EntityPrefab", typeof(SpriteRenderer), typeof(CircleCollider2D), typeof(Entity));

        faction = ScriptableObject.CreateInstance<FactionData>();
        faction.startPopulation = 3;

        go = new GameObject("Manager");
        go.AddComponent<RectWorld>(); // Awake of the manager picks it up
        manager = go.AddComponent<FactionManager>();
        Set("prefab", prefabGo.GetComponent<Entity>());
        Set("factions", new[] { faction });
        Set("logTicks", false);

        // Awake() and Start() do not run in edit mode: call them by hand (Awake creates the particles and the audio source)
        if (go.GetComponent<ParticleSystem>() == null) Call("Awake");
        Call("Start");
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(go);
        Object.DestroyImmediate(prefabGo);
        Object.DestroyImmediate(faction);
    }

    private void Set(string field, object value) =>
        typeof(FactionManager).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(manager, value);

    private void Call(string method) =>
        typeof(FactionManager).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(manager, null);

    private Entity[] Entities() => go.GetComponentsInChildren<Entity>(true);

    private static int ActiveCount(Entity[] entities)
    {
        int n = 0;
        foreach (var e in entities) if (e.gameObject.activeSelf) n++;
        return n;
    }

    [Test]
    public void Start_SpawnsTheStartPopulation()
    {
        Assert.AreEqual(3, ActiveCount(Entities()));
    }

    [Test]
    public void Consume_RaisesConsumed_WithTheFaction()
    {
        FactionData received = null;
        manager.Consumed += f => received = f;

        manager.Consume(Entities()[0]);

        Assert.AreSame(faction, received);
    }

    [Test]
    public void Consume_DeactivatesTheEntity()
    {
        var entity = Entities()[0];

        manager.Consume(entity);

        Assert.IsFalse(entity.gameObject.activeSelf);
        Assert.AreEqual(2, ActiveCount(Entities()));
    }

    [Test]
    public void Consume_SameEntityTwice_RaisesConsumedOnce()
    {
        int calls = 0;
        manager.Consumed += _ => calls++;
        var entity = Entities()[0];

        manager.Consume(entity);
        manager.Consume(entity);

        Assert.AreEqual(1, calls);
    }

    [Test]
    public void Consume_Null_DoesNothing()
    {
        int calls = 0;
        manager.Consumed += _ => calls++;

        manager.Consume(null);

        Assert.AreEqual(0, calls);
    }

    [Test]
    public void Consume_WithSound_DoesNotThrow()
    {
        var clip = AudioClip.Create("test", 100, 1, 44100, false);
        Set("consumeSound", clip);

        Assert.DoesNotThrow(() => manager.Consume(Entities()[0]));

        Object.DestroyImmediate(clip);
    }
}
