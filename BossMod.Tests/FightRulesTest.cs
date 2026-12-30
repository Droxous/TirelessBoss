using BossMod.Survival;
using BossMod.UI;

namespace BossMod.Tests;

[TestClass]
public sealed class FightRulesTest
{
    [TestMethod]
    [DataRow(5u, true, "AAC Heavyweight M1 (Savage)", 100, false, 100, ContentRules.Kind.Hard)]
    [DataRow(5u, false, "Alexander - The Fist of the Father (Savage)", 60, false, 60, ContentRules.Kind.Hard)]
    [DataRow(4u, false, "The Minstrel's Ballad: Thordan's Reign", 60, false, 100, ContentRules.Kind.Hard)]
    [DataRow(5u, false, "Alexander - The Fist of the Father (Savage)", 60, true, 100, ContentRules.Kind.Old)]
    [DataRow(5u, true, "AAC Heavyweight M1 (Savage)", 100, true, 100, ContentRules.Kind.Hard)]
    [DataRow(4u, false, "The Navel", 34, false, 100, ContentRules.Kind.Raid)]
    [DataRow(2u, false, "Sastasha", 18, false, 100, ContentRules.Kind.Dungeon)]
    [DataRow(2u, false, "Sastasha", 18, true, 100, ContentRules.Kind.Old)]
    [DataRow(21u, false, "The Palace of the Dead", 1, false, 100, ContentRules.Kind.Other)]
    public void Duties_are_sorted_by_how_hard_they_are(uint type, bool highEnd, string name, int sync, bool unrestricted, int level, ContentRules.Kind expected)
        => Assert.AreEqual(expected, ContentRules.Of(type, highEnd, name, sync, unrestricted, level));

    [TestMethod]
    public void Savage_is_strict_and_dungeons_use_the_general_setting()
    {
        var config = new SurvivalConfig { Mode = SurvivalConfig.GuardMode.Balanced, StepOutMargin = 0.3f };
        var (mode, margin) = ContentRules.Apply(config, ContentRules.Kind.Hard);
        Assert.AreEqual(SurvivalConfig.GuardMode.Strict, mode);
        Assert.AreEqual(0.5f, margin, 0.001f);
        Assert.AreEqual((SurvivalConfig.GuardMode.Balanced, 0.3f), ContentRules.Apply(config, ContentRules.Kind.Dungeon));
        config.StepOutMargin = 0;
        Assert.AreEqual((SurvivalConfig.GuardMode.Relaxed, 0f), ContentRules.Apply(config, ContentRules.Kind.Old));
    }

    public static IEnumerable<object[]> Jobs => Enum.GetValues<Class>().Where(c => c.GetRole() is Role.Tank or Role.Healer or Role.Melee or Role.Ranged && c is not (Class.BLU or Class.BST or Class.CNJ)).Select(c => new object[] { c });

    [TestMethod]
    [DynamicData(nameof(Jobs))]
    public void Every_job_has_something_against_a_deadly_hit(Class job)
    {
        Assert.IsTrue(EscapeTools.Choose(job, 1, 0.5f).Any());
        Assert.IsFalse(EscapeTools.Choose(job, 0.05f, 1).Any(), "a scratch isn't worth a cooldown");
        Assert.IsFalse(EscapeTools.Choose(job, null, 1).Any(d => d.Size == EscapeTools.Size.Big), "nobody knows whether it is worth it");
    }

    [TestMethod]
    public void The_defense_fits_the_hit()
    {
        Assert.AreEqual(EscapeTools.Size.Big, EscapeTools.Choose(Class.PLD, 1.2f, 1).First().Size);
        Assert.IsTrue(EscapeTools.Choose(Class.PLD, 0.2f, 1).All(d => d.Size == EscapeTools.Size.Small));
        Assert.AreEqual(EscapeTools.Size.Medium, EscapeTools.Choose(Class.PLD, 0.6f, 1).First().Size);
        // a small hit is deadly if there is little left
        Assert.IsTrue(EscapeTools.Choose(Class.DRG, 0.08f, 0.05f).Any(d => d.On == EscapeTools.On.Heal));
        // healing at full health is a waste
        Assert.IsFalse(EscapeTools.Choose(Class.DRG, 1.5f, 1).Any(d => d.On == EscapeTools.On.Heal));
    }

    [TestMethod]
    public void The_warning_says_where_to_go_on_the_screen()
    {
        // the camera looks north, that is towards negative Z
        Assert.AreEqual("right", Warning.Direction(new(1, 0), default));
        Assert.AreEqual("left", Warning.Direction(new(-1, 0), default));
        Assert.AreEqual("forward", Warning.Direction(new(0, -1), default));
        Assert.AreEqual("back", Warning.Direction(new(0, 1), default));
        Assert.AreEqual("forward right", Warning.Direction(new(1, -1), default));
        Assert.AreEqual("back left", Warning.Direction(new(-1, 1), default));
        Assert.AreEqual("right", Warning.Direction(new(0, -1), 90.Degrees()));
    }

    [TestMethod]
    public void Only_hits_that_hurt_are_worth_a_warning()
    {
        var config = new SurvivalConfig { WarnSeconds = 2, WarnShare = 15 };
        var danger = new DangerReport(DangerLevel.Watch) { Slack = 1.5f, Exit = new(5, 0) };
        Assert.AreEqual(new Warning("Move right", 1.5f, false), Warning.For(config, danger, null, default, default));
        Assert.IsNotNull(Warning.For(config, danger, 0.5f, default, default));
        Assert.IsNull(Warning.For(config, danger, 0.05f, default, default));
        Assert.IsNull(Warning.For(config, danger with { Slack = 3 }, null, default, default));
        Assert.IsNull(Warning.For(config, default, null, default, default));
        Assert.IsTrue(Warning.For(config, danger with { Level = DangerLevel.Leave, Slack = -0.1f }, null, default, default)!.Value.Urgent);
    }

    [TestMethod]
    public void The_sound_is_a_wave_file_with_the_right_volume()
    {
        static int loudest(byte[] wave) => Enumerable.Range(0, (wave.Length - 44) / 2).Max(i => Math.Abs((int)BitConverter.ToInt16(wave, 44 + 2 * i)));
        var (loud, quiet) = (WarningSound.Build(1), WarningSound.Build(0.25f));
        Assert.AreEqual("RIFF", System.Text.Encoding.ASCII.GetString(loud, 0, 4));
        Assert.AreEqual(loud.Length - 8, BitConverter.ToInt32(loud, 4));
        Assert.AreEqual(0.25f, (float)loudest(quiet) / loudest(loud), 0.01f);
        Assert.AreEqual(0, loudest(WarningSound.Build(0)));
    }
}
