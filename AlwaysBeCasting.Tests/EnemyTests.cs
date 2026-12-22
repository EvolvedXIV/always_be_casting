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
}
