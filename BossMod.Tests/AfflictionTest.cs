using BossMod.Survival;

namespace BossMod.Tests;

// the texts are the ones of the game
[TestClass]
public sealed class AfflictionTest
{
    [TestMethod]
    [DataRow("Certain death when counter reaches zero.", false, AfflictionKind.RunsOut, Cure.Unknown, true, 0)]
    [DataRow("Certain death when counter reaches zero.", true, AfflictionKind.RunsOut, Cure.Cleansed, true, 0)]
    [DataRow("Certain death when counter reaches zero. Effect dissipates once fully healed.", false, AfflictionKind.RunsOut, Cure.Healed, true, 0)]
    [DataRow("Windpipe is crushed. KO is imminent.", false, AfflictionKind.RunsOut, Cure.Unknown, true, 0)]
    [DataRow("Cursed to perish when this effect expires. Curse can be cleansed by silver flames.", false, AfflictionKind.RunsOut, Cure.Touch, true, 0)]
    [DataRow("Condemned by the element of wind to perish when this effect expires. Effect can be removed through contact with a font of wind aether.", false, AfflictionKind.RunsOut, Cure.Touch, true, 0)]
    [DataRow("Death prowls ever closer, resulting in KO when this effect expires. Effect removed upon taking Light-aspected damage.", false, AfflictionKind.RunsOut, Cure.GetHit, true, 0)]
    [DataRow("Cursed to take heavy damage when this effect expires. Passing through a portal will remove the curse.", false, AfflictionKind.RunsOut, Cure.Touch, false, 0)]
    [DataRow("Aetheroplasm is attached to your body. A stack of 5 will result in instant death.", false, AfflictionKind.Stacks, Cure.Unknown, true, 5)]
    [DataRow("Shards of corrupted crystals are attached to your body. A stack of three will trigger an explosion.", false, AfflictionKind.Stacks, Cure.Unknown, false, 3)]
    [DataRow("Taking damage from the same attack again will result in instant death.", false, AfflictionKind.NextHit, Cure.Unknown, true, 0)]
    [DataRow("Trapped in a field of fire and sustaining damage over time. Leaving the area results in instant death.", false, AfflictionKind.Confined, Cure.Unknown, true, 0)]
    [DataRow("Fire-aspected damage is taken with every action.", false, AfflictionKind.StandStill, Cure.Unknown, false, 0)]
    [DataRow("An acceleration-trigger explosive is affixed to the body. Any movement when effect wears off will result in detonation.", false, AfflictionKind.StandStillAtEnd, Cure.Unknown, false, 0)]
    [DataRow("Growing colder by the moment. Failure to continue moving until this effect expires will result in Deep Freeze.", false, AfflictionKind.KeepMoving, Cure.Unknown, false, 0)]
    [DataRow("Your body is being taken over, and will soon be used to unleash a petrifying curse.", false, AfflictionKind.Gaze, Cure.Unknown, false, 0)]
    [DataRow("Servant to the tides. Will be swept forward when this effect expires.", false, AfflictionKind.Moved, Cure.Unknown, false, 0)]
    public void The_text_of_a_debuff_says_what_it_does(string text, bool canDispel, AfflictionKind kind, Cure cure, bool deadly, int limit)
        => Assert.AreEqual(new Affliction(kind, cure, deadly, limit), Affliction.Read(text, canDispel));

    [TestMethod]
    [DataRow("Damage taken is increased.")]
    [DataRow("Damage dealt is reduced.")]
    [DataRow("Sustaining wind damage over time.")]
    [DataRow("Unable to execute actions.")]
    [DataRow("")]
    public void Ordinary_debuffs_are_left_alone(string text) => Assert.IsNull(Affliction.Read(text, true));
}
