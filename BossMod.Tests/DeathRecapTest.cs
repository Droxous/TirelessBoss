using BossMod.Survival;

namespace BossMod.Tests;

[TestClass]
public sealed class DeathRecapTest
{
    private static readonly DeathRecap.Hit Hit = new(World.Now, "Boss", new(ActionType.Spell, 1), 60000, 50000);

    [TestMethod]
    public void The_advice_names_the_most_useful_reason()
    {
        var death = new DeathRecap.Death(World.Now, "", [Hit], 100000);
        var doomed = death with { Debuff = ("Doom", new(AfflictionKind.RunsOut, Cure.Healed, true), false) };
        Assert.AreEqual("Doom ran out and killed you. It goes away when you are healed to full health.", DeathRecap.Summary(doomed));
        StringAssert.Contains(DeathRecap.Advice(death with { StoodInDanger = true, Warning = 3, Missing = 2 }), "marked for 3.0 seconds");
        StringAssert.Contains(DeathRecap.Advice(death with { StoodInDanger = true, WasCasting = true }), "casting");
        StringAssert.Contains(DeathRecap.Advice(death with { Hits = [Hit with { HPBefore = 20000 }] }), "20% health");
        StringAssert.Contains(DeathRecap.Advice(death with { Hits = [Hit with { Amount = 200000, HPBefore = 100000 }] }), "more than your full health");
        StringAssert.Contains(DeathRecap.Advice(death with { Hits = [] }), "Nothing hit you");
        Assert.AreEqual(10000, death.Overkill);
    }

    [TestMethod]
    public void The_headline_copes_with_missing_names()
    {
        StringAssert.StartsWith(DeathRecap.Headline(new(World.Now, "", [Hit], 100000)), "An attack from Boss killed you with");
        StringAssert.StartsWith(DeathRecap.Headline(new(World.Now, "", [], 100000)), "You died without a direct hit");
    }
}
