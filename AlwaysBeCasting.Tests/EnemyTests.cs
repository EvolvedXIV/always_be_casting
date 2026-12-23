using AlwaysBeCasting.Analysis;
using Xunit;

namespace AlwaysBeCasting.Tests;

public sealed class EnemyTests
{
    private const uint Boss = 0x4000909F;

    [Theory]
    // Descriptions from the Status sheet.
    [InlineData("Invulnerable to all damage.", true)] // Invincibility, Cruise Chaser's in The Epic of Alexander
    [InlineData("Impervious to all attacks.", true)]
    [InlineData("Armored by impenetrable stone. Invulnerable to all damage.", true)]
    [InlineData("Warded by the pixie king and invulnerable to all damage.", true)]
    [InlineData("Encircled by impenetrable walls of wind, nullifying all damage.", true)]
    [InlineData("Subjects are serving as defense. All damage is nullified.", true)]
    [InlineData("Invulnerable to all damage taken from a certain direction.", false)] // the plasma shield's: hit its front
    [InlineData("Impervious to most attacks.", false)] // Hallowed Ground
    [InlineData("Invulnerable to magic attacks.", false)]
    [InlineData("A magicked barrier is nullifying damage.", false)] // a shield, broken by hitting it
    [InlineData("Damage taken is reduced.", false)]
    public void ImmunityIsReadFromTheStatusesDescription(string description, bool immune) =>
        Assert.Equal(immune, StatusRules.MakesImmune(description));

    [Theory]
    [InlineData("Fire-aspected damage is taken with every action.", true)] // Pyretic
    [InlineData("Body is slowly heating up. Will become **Pyretic** when this effect expires.", false)]
    [InlineData("Any movement when effect wears off will result in detonation.", false)] // Acceleration Bomb
    public void PyreticIsReadFromItsDescription(string description, bool punishes) =>
        Assert.Equal(punishes, StatusRules.PunishesActing(description));

    [Theory]
    [InlineData("Any movement when effect wears off will result in detonation.", true)] // Acceleration Bomb
    [InlineData("Body is slowly heating up. Will become Pyretic when this effect expires.", true)] // Boiling
    [InlineData("Any action, auto-attack, or movement taken after status ends will result in severe injury.", true)]
    [InlineData("Fire-aspected damage is taken with every action.", false)] // Pyretic: all of it, not its end
    [InlineData("Taking damage over time.", false)]
    public void AStopAtADebuffsEndIsReadFromItsDescription(string description, bool stop) =>
        Assert.Equal(stop, StatusRules.PunishesActingAtEnd(description));

    [Theory]
    [InlineData("Unable to act and taking increased damage.", true)] // a stun without the sheet's marks
    [InlineData("Unable to execute actions.", true)]
    [InlineData("Deadened nerves are sometimes preventing the execution of actions.", false)] // Paralysis
    [InlineData("A stack of 4 will render you unable to act.", false)]
    [InlineData("Poison is causing you to periodically become unable to move or execute actions.", false)]
    [InlineData("Unable to cast spells.", false)] // Silence: weapon skills and abilities still go
    public void BeingUnableToActIsReadFromTheStatusesDescription(string description, bool stopped) =>
        Assert.Equal(stopped, StatusRules.StopsActing(description));

    [Theory]
    [InlineData("Damage from those who have not been dubbed Epic Hero is nullified.", "Epic Hero")]
    [InlineData("Engaged in a duel. Damage from those who have not been dubbed Fated Hero is nullified.", "Fated Hero")]
    [InlineData("Invulnerable to all damage.", null)]
    public void WhoCanHurtADuelsEnemyIsReadFromItsStatus(string description, string? needed) =>
        Assert.Equal(needed, StatusRules.HurtOnlyBy(description));

    [Theory]
    [InlineData("Growing colder by the moment. Failure to continue moving until this effect expires will result in Deep Freeze.", true)]
    // Only what comes after it: it says when that starts.
    [InlineData("Inundated with ice-aspected aether. Will trigger Freezing Up when this effect expires, resulting in Deep Freeze " +
        "if not continuously in motion.", false)]
    [InlineData("Unable to move.", false)]
    public void HavingToKeepMovingIsReadFromTheStatus(string description, bool moves) =>
        Assert.Equal(moves, StatusRules.MustMove(description));

    [Theory]
    // M8S's wolves and Omega's filters: the other one is still theirs to attack.
    [InlineData("Bound by wind aether and unable to deal damage to the wolf of wind.", "wolf of wind", false)]
    [InlineData("Firewall is preventing the dealing of damage to Omega-M.", "Omega-M", false)]
    [InlineData("Branded with a mark of flame and unable to deal damage to Lahabrea's shade. Fire damage taken is increased.",
        "Lahabrea's shade", false)]
    [InlineData("Tethered by Red Hot's aether. Attacks against Deep Blue are nullified.", "Deep Blue", false)]
    // E6S: only that one.
    [InlineData("The accursed taunt of the winds spurs you to fight only Garuda. Damage against all other targets is nullified.",
        "Garuda", true)]
    // Which one isn't said: the hits that do nothing tell.
    [InlineData("Restrained by the headsman charged with this cell block. Attacks against other targets are nullified.", null, false)]
    [InlineData("Unable to move.", null, false)]
    public void TheEnemyAPlayerCantHurtIsReadFromTheirStatus(string description, string? enemy, bool only) =>
        Assert.Equal(enemy is null ? null : new HurtLimit(enemy, only), StatusRules.CantHurt(description));

    [Fact]
    public void AStatusKeepsThePlayerFromOneEnemyOrFromAllButOne()
    {
        var windpack = new HurtLimit("wolf of wind", false);
        Assert.True(windpack.Stops("Wolf of Wind"));
        Assert.False(windpack.Stops("wolf of stone"));

        var hated = new HurtLimit("Garuda", true);
        Assert.False(hated.Stops("Garuda"));
        Assert.True(hated.Stops("Ifrit"));
    }

    [Theory]
    [InlineData(1, 5_000_000, true)] // the fight keeps it alive until its next phase
    [InlineData(2, 5_000_000, false)]
    [InlineData(1, 1, false)] // that is all it has: one hit kills it
    public void ABossKeptAliveAtOneHpHasNothingToLose(uint hp, uint maxHp, bool nothing) =>
        Assert.Equal(nothing, EnemyImmunity.HasNothingToLose(hp, maxHp));

    [Fact]
    public void ThePlayerStopsJustBeforeADebuffThatPunishesActingRunsOut()
    {
        Assert.False(StatusRules.MustStop(98.9, 100)); // still time for a GCD
        Assert.True(StatusRules.MustStop(99.1, 100));
        Assert.True(StatusRules.MustStop(100.3, 100)); // the server hasn't taken it off yet
        Assert.False(StatusRules.MustStop(101.1, 100));
        Assert.False(StatusRules.MustStop(100, null));
        Assert.False(StatusRules.MustStop(100, double.PositiveInfinity)); // it doesn't run out
    }

    [Fact]
    public void AnEffectSaysWhetherItHurt()
    {
        Assert.True(EffectTypes.Hurt(3, 1200, 0, 0));
        Assert.True(EffectTypes.Hurt(3, 0, 2, 0x40)); // 131072: the amount's top is in the next byte
        Assert.False(EffectTypes.Hurt(3, 0, 0, 0));
        Assert.False(EffectTypes.Hurt(3, 0, 2, 0)); // that byte means something else without the flag
        Assert.True(EffectTypes.Hurt(5, 900, 0, 0));
        Assert.False(EffectTypes.Hurt(7, 0, 0, 0)); // immune
        Assert.Null(EffectTypes.Hurt(7, 2, 0, 0)); // immune to a status (a stun): nothing about damage
        Assert.Null(EffectTypes.Hurt(4, 5000, 0, 0)); // a heal
        Assert.Null(EffectTypes.Hurt(14, 1200, 0, 0)); // a status
    }

    [Theory]
    [InlineData(31, CancelCause.Knockback)]
    [InlineData(32, CancelCause.DrawIn)]
    [InlineData(36, CancelCause.DrawIn)]
    [InlineData(76, CancelCause.Interrupt)]
    public void AnEffectSaysHowItForcedThePlayer(byte type, CancelCause cause) => Assert.Equal(cause, EffectTypes.Forcing(type));

    [Fact]
    public void MostEffectsForceNothing()
    {
        Assert.Null(EffectTypes.Forcing(3));
        Assert.Null(EffectTypes.Forcing(30));
        Assert.Null(EffectTypes.Forcing(37));
        Assert.Null(EffectTypes.Forcing(75));
    }

    [Fact]
    public void AnEnemyIsImmuneWhileItsStatusLasts()
    {
        var immunity = new EnemyImmunity();
        Assert.False(immunity.IsImmune(Boss, false));
        immunity.Hit(1.0, Boss, true);
        Assert.True(immunity.IsImmune(Boss, true));

        // The hits it took meanwhile say nothing once the status is gone.
        immunity.Hit(5.0, Boss, false);
        Assert.True(immunity.IsImmune(Boss, true));
        Assert.False(immunity.IsImmune(Boss, false));
        Assert.False(immunity.IsImmune(Boss, false));
    }

    [Fact]
    public void AnEnemyWhoseHitsDoNothingIsImmuneUntilOneHurts()
    {
        var immunity = new EnemyImmunity();
        immunity.Hit(10.0, Boss, true);
        immunity.Hit(10.5, Boss, false); // one of several hits landing together
        Assert.False(immunity.IsImmune(Boss, false));

        immunity.Hit(11.2, Boss, false);
        Assert.True(immunity.IsImmune(Boss, false));
        Assert.False(immunity.IsImmune(Boss + 1, false)); // only that one

        immunity.Hit(20.0, Boss, true);
        Assert.False(immunity.IsImmune(Boss, false));
    }

    [Fact]
    public void AnEnemyNothingEverHurtIsImmuneFromTheFirstHit()
    {
        var immunity = new EnemyImmunity();
        immunity.Hit(3.0, Boss, false);
        Assert.True(immunity.IsImmune(Boss, false));

        immunity.Clear();
        Assert.False(immunity.IsImmune(Boss, false));
    }

    [Fact]
    public void AnEnemyOnlyOthersCanHurtIsImmuneToThePlayer()
    {
        var immunity = new EnemyImmunity();
        immunity.Hit(10.0, Boss, true);
        immunity.Hit(10.6, Boss, true, own: true);

        // One hit that does nothing could be a cast that went off as it became immune.
        immunity.Hit(12.0, Boss, false, own: true);
        immunity.Hit(12.4, Boss, true);
        Assert.False(immunity.IsImmuneToPlayer(Boss));

        immunity.Hit(14.5, Boss, false, own: true);
        immunity.Hit(14.9, Boss, true);
        Assert.True(immunity.IsImmuneToPlayer(Boss));
        Assert.False(immunity.IsImmune(Boss, false)); // others hurt it
        Assert.False(immunity.IsImmuneToPlayer(Boss + 1));

        immunity.Hit(17.0, Boss, true, own: true);
        Assert.False(immunity.IsImmuneToPlayer(Boss));
    }

    [Fact]
    public void WhatHitsDidWhileNothingCouldHurtItSaysNothingAboutThePlayer()
    {
        var immunity = new EnemyImmunity();
        immunity.Hit(10.0, Boss, true, own: true);
        immunity.Hit(20.0, Boss, false, own: true);
        immunity.Hit(21.0, Boss, false);
        immunity.Hit(22.5, Boss, false, own: true);
        Assert.True(immunity.IsImmune(Boss, false));

        // Someone hurts it again: it is everyone's to attack.
        immunity.Hit(25.0, Boss, true);
        Assert.False(immunity.IsImmune(Boss, false));
        Assert.False(immunity.IsImmuneToPlayer(Boss));

        // The same with a status to show for it.
        Assert.True(immunity.IsImmune(Boss, true));
        immunity.Hit(30.0, Boss, false, own: true);
        immunity.Hit(32.5, Boss, false, own: true);
        Assert.False(immunity.IsImmune(Boss, false));
        Assert.False(immunity.IsImmuneToPlayer(Boss));
    }
}
