using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Analysis;
using Dalamud.Game;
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

    /// <summary>BNpcName rows of the training dummies: "striking dummy" and "timeworn striking dummy".</summary>
    public static readonly HashSet<uint> DummyNameIds = [541, 13078];

    /// <summary>The Status row of Stun: its icon marks a cast the fight cancelled (knockback, stun, interrupt).</summary>
    public const uint StunStatus = 2;

    /// <summary>
    /// The cast effect (the Action sheet's VFX, an ActionCastVFX row) of gazes: the eye over the caster while it casts.
    /// About 230 enemy actions have it and no player's (Mortal Gaze, Petrifaction, Demon Eye...); most enemy casts have 24.
    /// </summary>
    public const uint GazeCastEffect = 25;

    /// <summary>
    /// Look-at and look-away actions without the gaze cast effect: Kefka's statue's Ave Maria (look at it) and Indolent
    /// Will (look away from it), in Sigmascape V4.0 (normal and savage) and the Kefka ultimate.
    /// </summary>
    public static readonly HashSet<uint> FacingActions = [10467, 10468, 10539, 10540, 47795, 47796];

    private readonly ConcurrentDictionary<(byte, uint), ActionInfo> actions = new();
    private readonly ConcurrentDictionary<uint, StatusInfo> statuses = new();
    private readonly ConcurrentDictionary<uint, string> messages = new();
    private readonly ConcurrentDictionary<uint, bool> lookAways = new();
    private readonly ConcurrentDictionary<uint, DutyKind> dutyKinds = new();
    private readonly HashSet<uint> lockingStatuses;
    private readonly HashSet<uint> cleansableStatuses;
    private readonly HashSet<uint> immuneStatuses;
    private readonly HashSet<uint> punishingStatuses;

    public GameData()
    {
        var sheet = Service.DataManager.GetExcelSheet<Status>();

        // Statuses that stop the player acting: stun, sleep, petrification and the like.
        lockingStatuses = sheet.Where(s => s.LockActions || s.LockControl).Select(s => s.RowId).ToHashSet();
        cleansableStatuses = sheet.Where(s => s.CanDispel).Select(s => s.RowId).ToHashSet();

        // What these do is only in their descriptions: read in English, whatever the game's language.
        immuneStatuses = DescribedStatuses(StatusRules.MakesImmune);
        punishingStatuses = DescribedStatuses(StatusRules.PunishesActing);
    }

    public bool IsLockingStatus(uint statusId) => lockingStatuses.Contains(statusId);

    /// <summary>A debuff a cleanse takes off (Esuna).</summary>
    public bool IsCleansable(uint statusId) => cleansableStatuses.Contains(statusId);

    /// <summary>Nothing hurts whoever has it (<see cref="StatusRules.MakesImmune"/>).</summary>
    public bool IsImmunity(uint statusId) => immuneStatuses.Contains(statusId);

    /// <summary>Every action hurts whoever has it (<see cref="StatusRules.PunishesActing"/>).</summary>
    public bool PunishesActing(uint statusId) => punishingStatuses.Contains(statusId);

    /// <summary>The statuses whose English description passes a rule; none where the English sheet can't be read.</summary>
    private static HashSet<uint> DescribedStatuses(Func<string, bool> rule)
    {
        try {
            return Service.DataManager.GetExcelSheet<Status>(ClientLanguage.English)
                .Where(s => rule(s.Description.ExtractText()))
                .Select(s => s.RowId)
                .ToHashSet();
        }
        catch (Exception e) {
            Service.Log.Warning(e, "Could not read the statuses' English descriptions");
            return [];
        }
    }

    /// <summary>An enemy's action that makes players look away from it, or at it: a gaze, or one of <see cref="FacingActions"/>.</summary>
    public bool IsLookAway(uint actionId) => lookAways.GetOrAdd(actionId, static id =>
        FacingActions.Contains(id) || CastEffect(id) == GazeCastEffect);

    /// <summary>An action's cast effect (the Action sheet's VFX), 0 if none.</summary>
    public static uint CastEffect(uint actionId) =>
        Service.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(actionId)?.VFX.RowId ?? 0;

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

    /// <summary>
    /// The kind of duty a place is, from its Duty Finder entry (as <see cref="DutyName"/>; checked in the sheets: every
    /// dungeon's, trial's, raid's and ultimate's place points back to it). Other when it has none.
    /// </summary>
    public DutyKind DutyKindOf(uint territoryId) => dutyKinds.GetOrAdd(territoryId, static id =>
    {
        if (Service.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(id)?.ContentFinderCondition.ValueNullable is not { } duty) {
            return DutyKind.Other;
        }

        var (group, name) = EnglishNames(duty.ContentUICategory.RowId, duty.RowId);
        return DutyKinds.Of(duty.ContentType.RowId, duty.ContentMemberType.ValueNullable?.PartyCount ?? 1, duty.HighEndDuty,
            group, name);
    });

    /// <summary>
    /// A duty's English names for <see cref="DutyKinds.Of"/>, whatever the game's language: its group in the Duty Finder
    /// (ContentUICategory: "Savage Raids (Heavensward)") and its own ("Another Aloalo Island (Savage)"); "" where the
    /// English sheets can't be read.
    /// </summary>
    private static (string Group, string Name) EnglishNames(uint groupId, uint dutyId)
    {
        try {
            var data = Service.DataManager;
            return (
                data.GetExcelSheet<ContentUICategory>(ClientLanguage.English).GetRowOrDefault(groupId)?.Name.ExtractText() ?? "",
                data.GetExcelSheet<ContentFinderCondition>(ClientLanguage.English).GetRowOrDefault(dutyId)?.Name.ExtractText() ?? "");
        }
        catch (Exception e) {
            Service.Log.Warning(e, "Could not read the duties' English names");
            return ("", "");
        }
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
