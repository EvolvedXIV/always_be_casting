using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Analysis;
using Lumina.Excel.Sheets;
using LuminaAction = Lumina.Excel.Sheets.Action;
using Role = AlwaysBeCasting.Analysis.Role;

namespace AlwaysBeCasting.Game;

/// <summary>What the plugin needs from the game's data sheets, cached. Safe from any thread.</summary>
internal sealed class GameData
{
    /// <summary>The game's action types the plugin records.</summary>
    public const byte KindAction = 1;
    public const byte KindItem = 2;
    public const byte KindGeneral = 5;

    /// <summary>The GCD's cooldown group in the Action sheet (the ActionManager counts from 0: 57).</summary>
    private const byte GcdCooldownGroup = 58;

    /// <summary>LogMessage rows for "Target not in line of sight", "Target is not in range", "Target out of range",
    /// and "Target out of range. Your ... was canceled.".</summary>
    public static readonly HashSet<uint> RangeMessageIds = [562, 565, 566, 597, 598, 543, 544, 545];

    /// <summary>BNpcName rows of the training dummies: "striking dummy" and "timeworn striking dummy".</summary>
    public static readonly HashSet<uint> DummyNameIds = [541, 13078];

    /// <summary>The Status row of Stun: its icon marks a cast the fight cancelled (knockback, stun, interrupt).</summary>
    public const uint StunStatus = 2;

    private readonly ConcurrentDictionary<(byte, uint), ActionInfo> actions = new();
    private readonly ConcurrentDictionary<uint, StatusInfo> statuses = new();
    private readonly ConcurrentDictionary<uint, string> messages = new();
    private readonly HashSet<uint> lockingStatuses;

    public GameData()
    {
        // Statuses that stop the player acting: stun, sleep, petrification and the like.
        lockingStatuses = Service.DataManager.GetExcelSheet<Status>()
            .Where(s => s.LockActions || s.LockControl)
            .Select(s => s.RowId)
            .ToHashSet();
    }

    public bool IsLockingStatus(uint statusId) => lockingStatuses.Contains(statusId);

    public ActionInfo Action(byte kind, uint id) => actions.GetOrAdd((kind, id), static key => Load(key.Item1, key.Item2));

    /// <summary>A status's name and icon.</summary>
    public StatusInfo Status(uint id) => statuses.GetOrAdd(id, static id =>
        Service.DataManager.GetExcelSheet<Status>().GetRowOrDefault(id) is { } status
            ? new StatusInfo(status.Name.ExtractText(), status.Icon)
            : new StatusInfo($"Status {id}", 0));

    public string Message(uint id) => messages.GetOrAdd(id, static id =>
        Service.DataManager.GetExcelSheet<LogMessage>().GetRowOrDefault(id)?.Text.ExtractText() ?? $"Message {id}");

    /// <summary>A fight against a training dummy: "Striking dummy (Summerford Farms)".</summary>
    public static string DummyFightName(uint territoryId)
    {
        var dummy = Service.DataManager.GetExcelSheet<BNpcName>().GetRowOrDefault(541)?.Singular.ExtractText();
        dummy = string.IsNullOrEmpty(dummy) ? "Striking dummy" : char.ToUpperInvariant(dummy[0]) + dummy[1..];
        var place = DutyName(territoryId);
        return place.Length > 0 ? $"{dummy} ({place})" : dummy;
    }

    /// <summary>The duty's name: the Duty Finder's, or the place's.</summary>
    public static string DutyName(uint territoryId)
    {
        if (Service.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(territoryId) is not { } territory) {
            return "";
        }

        var duty = territory.ContentFinderCondition.ValueNullable?.Name.ExtractText();
        if (!string.IsNullOrEmpty(duty)) {
            return char.ToUpperInvariant(duty[0]) + duty[1..];
        }

        return territory.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
    }

    public static (string Abbreviation, Role Role) Job(uint classJobId)
    {
        if (Service.DataManager.GetExcelSheet<ClassJob>().GetRowOrDefault(classJobId) is not { } job) {
            return ("", Role.Unknown);
        }

        return (job.Abbreviation.ExtractText(), Categories.RoleFor(job.Role, job.PrimaryStat));
    }

    private static ActionInfo Load(byte kind, uint id)
    {
        switch (kind) {
            case KindAction when Service.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(id) is { } action:
                var category = action.ActionCategory.RowId;
                return new ActionInfo(
                    action.Name.ExtractText(),
                    action.Icon,
                    action.CooldownGroup == GcdCooldownGroup || action.AdditionalCooldownGroup == GcdCooldownGroup,
                    category is 9 or 15,
                    action.Cast100ms / 10.0);

            case KindItem:
                // High-quality items come as id + 1,000,000; the icon is the same.
                var itemId = id % 1_000_000;
                if (Service.DataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId) is { } item) {
                    return new ActionInfo(item.Name.ExtractText() + (id >= 1_000_000 ? " (HQ)" : ""), item.Icon, false, false);
                }

                break;

            case KindGeneral when Service.DataManager.GetExcelSheet<GeneralAction>().GetRowOrDefault(id) is { } general:
                return new ActionInfo(general.Name.ExtractText(), (uint)general.Icon, false, false);
        }

        return new ActionInfo($"Action {kind}:{id}", 0, false, false);
    }
}

/// <param name="Gcd">Shares the GCD's cooldown group (main or additional).</param>
/// <param name="LimitBreak">A limit break: its long lock is left out like downtime.</param>
/// <param name="BaseCast">The cast time in the Action sheet (seconds), before speed, haste and procs.</param>
internal sealed record ActionInfo(string Name, uint Icon, bool Gcd, bool LimitBreak, double BaseCast = 0);

internal sealed record StatusInfo(string Name, uint Icon);
