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

    /// <summary>The Action sheet's DeadTargetBehaviour of the raises, and of no other player action (checked in the sheet).</summary>
    private const sbyte RaisesTheDead = 1;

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
    /// The animation (the Action sheet's AnimationEnd, an ActionTimeline row) of a petrifying shriek, which a look-away that
    /// goes off with no cast of its own has instead of the gaze cast effect: Death Shriek, Shadoweye, Petrifying Shriek. All 24
    /// actions with it are look-aways (checked in the sheet).
    /// </summary>
    public const uint ShriekAnimation = 2903;

    /// <summary>
    /// Look-aways, and mechanics to look at or face the right way for, with neither the gaze cast effect nor the shriek's
    /// animation: only their ids tell them. Those of the duties; hunts aren't measured.
    /// </summary>
    public static readonly HashSet<uint> FacingActions =
    [
        // Kefka's statue: Ave Maria (look at it) and Indolent Will (look away), in Sigmascape V4.0 (normal and savage) and
        // Dancing Mad.
        10467, 10468, 10539, 10540, 47795, 47796,
        47891, // Vacuum Wave, for those with a headwind or a tailwind (Dancing Mad)
        25553, 25554, // The Dragon's Gaze and the Dragon's Glory (Dragonsong's Reprise)
        19921, 19953, 40185, // Shining Armor (Eden's Verse: Refulgence, normal and savage; Futures Rewritten)
        26403, 26404, // Petrifaction (Abyssos: The Eighth Circle, normal and savage)
        50023, // Demon Eye (Enuo, extreme)
        3499, // Mortal Gaze (the World of Darkness)
        7197, // Hollow Night (Dun Scaith)
        41082, // Tachi: Gekko (Jeuno: The First Walk)
        45569, // Eyes on Me (Dzemael Darkhold)
        29821, 29828, // Death Foreseen (the Fell Court of Troia)
        36297, // Eye of the Fierce (Worqor Zormor)
        33693, 33694, // Art of the Fluff (Mount Rokkon)
        35758, // Arcane Intervention (Aloalo Island)
        20810, // the King's Notice (a Bozja duel)
        42003, 47191, // Quarry Lake and Stunning Sheen (Occult Crescent)
        48153, 48510, // Mortal Gaze and False Demon Eye (the Crucible's taurus and catoblepas)
    ];

    /// <summary>
    /// Casts with the gaze cast effect that are only for show: another action is the gaze, a second later (the Dragon's Gaze
    /// in Dragonsong's Reprise) or as they end (Dead Gaze, Tachi: Gekko).
    /// </summary>
    public static readonly HashSet<uint> GazeCastsForShow = [25552, 26967, 41366];

    private readonly ConcurrentDictionary<(byte, uint), ActionInfo> actions = new();
    private readonly ConcurrentDictionary<uint, StatusInfo> statuses = new();
    private readonly ConcurrentDictionary<uint, string> messages = new();
    private readonly ConcurrentDictionary<uint, bool> lookAways = new();
    private readonly ConcurrentDictionary<uint, DutyKind> dutyKinds = new();
    private readonly HashSet<uint> lockingStatuses;
    private readonly HashSet<uint> cleansableStatuses;
    private readonly HashSet<uint> immuneStatuses;
    private readonly HashSet<uint> punishingStatuses;
    private readonly HashSet<uint> movingStatuses;
    private readonly HashSet<uint> stopStatuses;

    /// <summary>Statuses on an enemy that let only some players hurt it, with the statuses those players have.</summary>
    private readonly Dictionary<uint, HashSet<uint>> hurtOnlyBy;

    /// <summary>Statuses on a player that keep them from hurting an enemy, or all but one.</summary>
    private readonly Dictionary<uint, HurtLimit> hurtLimits;

    /// <summary>Statuses on an enemy that say which of those it is now: Omega-M and Omega-F take each other's form.</summary>
    private readonly Dictionary<uint, string> forms;

    private readonly ConcurrentDictionary<uint, string> enemyNames = new();

    public GameData()
    {
        var sheet = Service.DataManager.GetExcelSheet<Status>();
        cleansableStatuses = sheet.Where(s => s.CanDispel).Select(s => s.RowId).ToHashSet();

        // What a status does is only in its description: read in English, whatever the game's language.
        var texts = StatusTexts();
        immuneStatuses = Described(texts, StatusRules.MakesImmune);
        punishingStatuses = Described(texts, StatusRules.PunishesActing);
        movingStatuses = Described(texts, StatusRules.MustMove);
        stopStatuses = Described(texts, StatusRules.PunishesActingAtEnd);

        // Statuses that stop the player acting: stun, sleep, petrification and the like by the sheet's marks, a few by what
        // they say.
        lockingStatuses = sheet.Where(s => s.LockActions || s.LockControl).Select(s => s.RowId).ToHashSet();
        lockingStatuses.UnionWith(Described(texts, StatusRules.StopsActing));

        hurtOnlyBy = texts
            .Select(t => (t.Id, Needed: StatusRules.HurtOnlyBy(t.Description)))
            .Where(t => t.Needed is not null)
            .ToDictionary(t => t.Id, t => texts.Where(o => o.Name.Equals(t.Needed, StringComparison.OrdinalIgnoreCase))
                .Select(o => o.Id).ToHashSet());

        hurtLimits = texts
            .Select(t => (t.Id, Limit: StatusRules.CantHurt(t.Description)))
            .Where(t => t.Limit is not null)
            .ToDictionary(t => t.Id, t => t.Limit!.Value);
        var limited = hurtLimits.Values.Select(l => l.Enemy).ToHashSet(StringComparer.OrdinalIgnoreCase);
        forms = texts.Where(t => limited.Contains(t.Name)).ToDictionary(t => t.Id, t => t.Name);
    }

    public bool IsLockingStatus(uint statusId) => lockingStatuses.Contains(statusId);

    /// <summary>A debuff a cleanse takes off (Esuna).</summary>
    public bool IsCleansable(uint statusId) => cleansableStatuses.Contains(statusId);

    /// <summary>Nothing hurts whoever has it (<see cref="StatusRules.MakesImmune"/>).</summary>
    public bool IsImmunity(uint statusId) => immuneStatuses.Contains(statusId);

    /// <summary>Every action hurts whoever has it (<see cref="StatusRules.PunishesActing"/>).</summary>
    public bool PunishesActing(uint statusId) => punishingStatuses.Contains(statusId);

    /// <summary>Whoever has it must keep moving (<see cref="StatusRules.MustMove"/>).</summary>
    public bool MustMove(uint statusId) => movingStatuses.Contains(statusId);

    /// <summary>Acting as it runs out is punished (<see cref="StatusRules.PunishesActingAtEnd"/>).</summary>
    public bool PunishesActingAtEnd(uint statusId) => stopStatuses.Contains(statusId);

    /// <summary>
    /// The statuses (any of them) a player needs to hurt an enemy with this one (<see cref="StatusRules.HurtOnlyBy"/>); null
    /// when anyone can.
    /// </summary>
    public IReadOnlySet<uint>? HurtOnlyBy(uint statusId) => hurtOnlyBy.GetValueOrDefault(statusId);

    /// <summary>
    /// Which enemy a player with this status can't hurt, or the only one they can (<see cref="StatusRules.CantHurt"/>); null
    /// for any other status.
    /// </summary>
    public HurtLimit? LimitOf(uint statusId) => hurtLimits.TryGetValue(statusId, out var limit) ? limit : null;

    /// <summary>The name of the form an enemy with this status has taken, if it is one of those limits'; else null.</summary>
    public string? FormOf(uint statusId) => forms.GetValueOrDefault(statusId);

    /// <summary>An enemy's name (BNpcName row) in English, as the statuses' texts have it; empty when it has none.</summary>
    public string EnglishEnemyName(uint nameId) => enemyNames.GetOrAdd(nameId, static id =>
        Service.DataManager.GetExcelSheet<BNpcName>(ClientLanguage.English).GetRowOrDefault(id)?.Singular.ExtractText() ?? "");

    private static HashSet<uint> Described(List<StatusText> texts, Func<string, bool> rule) =>
        texts.Where(t => rule(t.Description)).Select(t => t.Id).ToHashSet();

    /// <summary>Every status's name and description, in English; none where the English sheet can't be read.</summary>
    private static List<StatusText> StatusTexts()
    {
        try {
            return Service.DataManager.GetExcelSheet<Status>(ClientLanguage.English)
                .Select(s => new StatusText(s.RowId, s.Name.ExtractText(), s.Description.ExtractText()))
                .Where(t => t.Description.Length > 0 || t.Name.Length > 0)
                .ToList();
        }
        catch (Exception e) {
            Service.Log.Warning(e, "Could not read the statuses' English descriptions");
            return [];
        }
    }

    private readonly record struct StatusText(uint Id, string Name, string Description);

    /// <summary>
    /// An enemy's action that makes players look away from it, or at it: a gaze by its cast effect, a shriek by its animation,
    /// or one of <see cref="FacingActions"/>.
    /// </summary>
    public bool IsLookAway(uint actionId) => lookAways.GetOrAdd(actionId, static id =>
        FacingActions.Contains(id)
        || (!GazeCastsForShow.Contains(id)
            && Service.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(id) is { } action
            && (action.VFX.RowId == GazeCastEffect || action.AnimationEnd.RowId == ShriekAnimation)));

    /// <summary>An action's cast effect (the Action sheet's VFX), 0 if none.</summary>
    public static uint CastEffect(uint actionId) =>
        Service.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(actionId)?.VFX.RowId ?? 0;

    public ActionInfo Action(byte kind, uint id)
    {
        if (actions.TryGetValue((kind, id), out var known)) {
            return known;
        }

        // A hidden name isn't kept: the game may have it later.
        var info = Load(kind, id);
        return IsHidden(info.Name) ? info : actions.GetOrAdd((kind, id), info);
    }

    /// <summary>
    /// An enemy's action's name; null where the game has none, or not yet: the newest ultimate's names are hidden until the
    /// server sends them to a player in the duty.
    /// </summary>
    public string? EnemyActionName(uint id) =>
        Action(KindAction, id).Name is { Length: > 0 } name && !IsHidden(name) ? name : null;

    /// <summary>A name the server hasn't sent yet: the sheet has a placeholder.</summary>
    private static bool IsHidden(string name) => name.StartsWith("_rsv_", StringComparison.Ordinal);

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
                    action.Cast100ms / 10.0,
                    action.DeadTargetBehaviour == RaisesTheDead);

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
/// <param name="Raise">It is used on the dead.</param>
internal sealed record ActionInfo(
    string Name, uint Icon, bool Gcd, bool LimitBreak, double BaseCast = 0, bool Raise = false);

internal sealed record StatusInfo(string Name, uint Icon);
