using AlwaysBeCasting.Analysis;
using Dalamud.Game.ClientState.Objects.Types;

namespace AlwaysBeCasting.Game;

/// <summary>
/// Follows what the player's cast is aimed at, to tell why the server cancelled it: its message is the same whether the
/// player moved or the target died (<see cref="CastTarget"/>). Framework thread.
/// </summary>
internal sealed class CastWatch(GameData data)
{
    /// <summary>The target of the last cast the server started (an entity id), 0 when it says nothing about a cancel.</summary>
    private uint target;

    /// <summary>
    /// The server started the player's cast. Its target counts only when it is there to be looked at now, so that a cast on
    /// nothing isn't taken for one whose target went away. The player is always there, and a raise is cast on the dead.
    /// </summary>
    public void Started(CastConfirmedEvent cast, uint player) =>
        target = cast.TargetId != player && Service.ObjectTable.SearchByEntityId(cast.TargetId) is not null
            && !data.Action(cast.ActionType, cast.ActionId).Raise
            ? cast.TargetId
            : 0;

    /// <summary>The server cancelled that cast: with what its target says about it, as it is now.</summary>
    public CastCancelledByServerEvent Cancelled(CastCancelledByServerEvent cancel)
    {
        if (target == 0) {
            return cancel;
        }

        var found = Service.ObjectTable.SearchByEntityId(target);
        target = 0;
        return cancel with
        {
            Cause = CastTarget.Cause(found is not null,
                found is { IsDead: true } or ICharacter { CurrentHp: 0 }, found?.IsTargetable ?? false),
        };
    }
}
