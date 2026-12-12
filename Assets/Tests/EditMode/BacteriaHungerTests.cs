using NUnit.Framework;
using UnityEngine;

public class BacteriaHungerTests
{
    // Defaults of BacteriaHunger: interval 10s, starting quota 3, +1 quota per cycle, growth 0.01.
    private const float Interval = 10f;
    private const int StartingQuota = 3;
    private const float Growth = 0.01f;

    private GameObject go;
    private BacteriaHunger hunger;

    [SetUp]
    public void SetUp()
    {
        go = new GameObject("Bacteria");
        hunger = go.AddComponent<BacteriaHunger>();
        hunger.Initialize(); // Awake does not run for regular MonoBehaviours in EditMode
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(go);
    }

    private void EatMany(int count)
    {
        for (int i = 0; i < count; i++)
            hunger.Eat();
    }

    [Test]
    public void InitialState_UsesStartingQuotaAndFullTimer()
    {
        Assert.AreEqual(StartingQuota, hunger.CurrentQuota);
        Assert.AreEqual(Interval, hunger.TimeLeft, 0.0001f);
        Assert.AreEqual(0, hunger.EatenThisCycle);
        Assert.IsFalse(hunger.IsDead);
    }

    [Test]
    public void Eat_GrowsByGrowthPerResource()
    {
        Vector3 before = go.transform.localScale;

        hunger.Eat();

        Assert.AreEqual(before.x + Growth, go.transform.localScale.x, 0.0001f);
        Assert.AreEqual(before.y + Growth, go.transform.localScale.y, 0.0001f);
    }

    [Test]
    public void Eat_DoesNotChangeZScale()
    {
        float before = go.transform.localScale.z;

        hunger.Eat();

        Assert.AreEqual(before, go.transform.localScale.z);
    }

    [Test]
    public void Eat_IncrementsEatenCountAndRaisesEvent()
    {
        int eaten = -1, quota = -1;
        hunger.OnEaten += (e, q) => { eaten = e; quota = q; };

        EatMany(2);

        Assert.AreEqual(2, hunger.EatenThisCycle);
        Assert.AreEqual(2, eaten);
        Assert.AreEqual(StartingQuota, quota);
    }

    [Test]
    public void Tick_DecreasesTimeLeft()
    {
        hunger.Tick(4f);

        Assert.AreEqual(Interval - 4f, hunger.TimeLeft, 0.0001f);
        Assert.IsFalse(hunger.IsDead);
    }

    [Test]
    public void Tick_QuotaReached_StartsNextCycleWithHigherQuota()
    {
        EatMany(StartingQuota);

        hunger.Tick(Interval);

        Assert.IsFalse(hunger.IsDead);
        Assert.AreEqual(1, hunger.CycleCount);
        Assert.AreEqual(StartingQuota + 1, hunger.CurrentQuota);
        Assert.AreEqual(0, hunger.EatenThisCycle);
        Assert.AreEqual(Interval, hunger.TimeLeft, 0.0001f);
    }

    [Test]
    public void Tick_QuotaReached_RaisesCycleStartedEvent()
    {
        int cycle = -1, quota = -1;
        hunger.OnCycleStarted += (c, q) => { cycle = c; quota = q; };
        EatMany(StartingQuota);

        hunger.Tick(Interval);

        Assert.AreEqual(1, cycle);
        Assert.AreEqual(StartingQuota + 1, quota);
    }

    [Test]
    public void Tick_EatingMoreThanQuota_StillSucceeds()
    {
        EatMany(StartingQuota + 5);

        hunger.Tick(Interval);

        Assert.IsFalse(hunger.IsDead);
        Assert.AreEqual(1, hunger.CycleCount);
    }

    [Test]
    public void Tick_QuotaNotReached_Dies()
    {
        EatMany(StartingQuota - 1);

        hunger.Tick(Interval);

        Assert.IsTrue(hunger.IsDead);
    }

    [Test]
    public void Tick_QuotaNotReached_RaisesStarvedEventOnce()
    {
        int starved = 0;
        hunger.OnStarved += () => starved++;

        hunger.Tick(Interval);
        hunger.Tick(Interval);

        Assert.AreEqual(1, starved);
    }

    [Test]
    public void WhenDead_EatDoesNothing()
    {
        hunger.Tick(Interval);
        Vector3 before = go.transform.localScale;

        hunger.Eat();

        Assert.AreEqual(0, hunger.EatenThisCycle);
        Assert.AreEqual(before, go.transform.localScale);
    }

    [Test]
    public void WhenDead_TickDoesNothing()
    {
        hunger.Tick(Interval);
        float timeLeft = hunger.TimeLeft;

        hunger.Tick(1f);

        Assert.AreEqual(timeLeft, hunger.TimeLeft);
    }

    [Test]
    public void ConsecutiveCycles_QuotaKeepsIncreasing()
    {
        EatMany(StartingQuota);
        hunger.Tick(Interval);
        EatMany(StartingQuota + 1);
        hunger.Tick(Interval);

        Assert.IsFalse(hunger.IsDead);
        Assert.AreEqual(2, hunger.CycleCount);
        Assert.AreEqual(StartingQuota + 2, hunger.CurrentQuota);
    }

    [Test]
    public void ConsecutiveCycles_ExactlyPreviousQuotaIsNotEnough()
    {
        EatMany(StartingQuota);
        hunger.Tick(Interval);
        EatMany(StartingQuota); // new quota is StartingQuota + 1
        hunger.Tick(Interval);

        Assert.IsTrue(hunger.IsDead);
    }
}
