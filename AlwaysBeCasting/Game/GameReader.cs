using System;
using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Analysis;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace AlwaysBeCasting.Game;

/// <summary>Why the player can't act, if they can't. Time like this is left out of GCD delays.</summary>
internal enum Downtime
{
    None,
    Dead,
    CantAct,
    Cutscene,
    BetweenAreas,
    NoTarget,
    LimitBreak,

    /// <summary>
    /// Any action would be a mistake: Pyretic, a debuff that punishes it as it runs out (Acceleration Bomb), or a mechanic of
    /// a fight the plugin knows (<see cref="StopMechanic"/>). Or the player must be moving, and their role casts.
    /// </summary>
    MustStop,
}

/// <summary>Whether an enemy there to fight counts as something to attack.</summary>
internal enum EnemyState
{
    Counts,

    /// <summary>Nothing hurts it now (<see cref="EnemyImmunity"/>).</summary>
    Immune,

    /// <summary>The fight's data says there is no point in attacking it (<see cref="Fight.Pointless"/>).</summary>
    Pointless,

    /// <summary>The player can't hurt it, though others may: a duel, or a pack to each group.</summary>
    NotYours,

    /// <summary>The group must not kill it yet, and little of it is left (<see cref="Fight.KeepAlive"/>).</summary>
    MustLive,
}

/// <summary>An enemy a scan found there to fight: targetable, hostile and in combat.</summary>
/// <param name="BaseId">What it is (BNpcBase row).</param>
/// <param name="NameId">Its name (BNpcName row).</param>
/// <param name="HpShare">The share of its HP it has left.</param>
internal readonly record struct EnemySeen(uint EntityId, uint BaseId, uint NameId, EnemyState State, float HpShare);

/// <summary>An enemy's cast in progress, as a scan saw it.</summary>
/// <param name="EntityId">The caster.</param>
/// <param name="Caster">The caster's name.</param>
/// <param name="Start">When the cast started, on the plugin's clock.</param>
/// <param name="Length">The cast's total time (seconds).</param>
/// <param name="Targetable">The caster can be targeted (Kefka's statue can't).</param>
internal readonly record struct EnemyCast(uint EntityId, string Caster, uint ActionId, double Start, float Length, bool Targetable);

/// <summary>What the game reports in one framework update.</summary>
internal readonly record struct GameSnapshot
{
    public double Time { get; init; }
    public bool LoggedIn { get; init; }
    public uint EntityId { get; init; }
    public uint ClassJobId { get; init; }

    /// <summary>The player's level (synced, in a synced duty).</summary>
    public int Level { get; init; }
    public uint TerritoryId { get; init; }

    /// <summary>The kind of duty the place is (<see cref="GameData.DutyKindOf"/>), whether or not the player is in it.</summary>
    public DutyKind DutyKind { get; init; }
    public bool InDuty { get; init; }
    public bool InCombat { get; init; }
    public bool PvP { get; init; }
    public bool Dead { get; init; }
    public bool CantAct { get; init; }
    public bool Cutscene { get; init; }
    public bool BetweenAreas { get; init; }
    public int EnemiesInCombat { get; init; }

    /// <summary>A training dummy the player targets, or that is in combat: outside duties, its fights are recorded.</summary>
    public bool DummyFight { get; init; }

    /// <summary>The enemy with the most HP among those fighting (the boss, or the biggest in a pull), and that HP.</summary>
    public string? MainEnemy { get; init; }

    public uint MainEnemyMaxHp { get; init; }

    public bool LimitBreak { get; init; }

    /// <summary>
    /// The last scan (enemies, statuses) that saw the player able to act. Downtime the scans find started after it.
    /// </summary>
    public double UptimeScanAt { get; init; }

    /// <summary>When the last scan ran.</summary>
    public double ScanAt { get; init; }

    /// <summary>
    /// The enemies' casts the last scan saw, in combat (every battle NPC but allies, targetable or not); null before the
    /// first.
    /// </summary>
    public IReadOnlyList<EnemyCast>? EnemyCasts { get; init; }

    /// <summary>The enemies the last scan found there to fight, whether or not they count as something to attack.</summary>
    public IReadOnlyList<EnemySeen>? Enemies { get; init; }

    /// <summary>The debuffs a cleanse takes off that the last scan found new on the party (Status rows), for a job with one.</summary>
    public IReadOnlyList<uint>? DebuffsLanded { get; init; }

    /// <summary>Every action hurts the player (Pyretic).</summary>
    public bool Punished { get; init; }

    /// <summary>The player must keep moving (Freezing Up), and their role casts, so they can't act.</summary>
    public bool MustMove { get; init; }

    /// <summary>
    /// The player's debuff about to run out that punishes any action then (a Status row), 0 for none
    /// (<see cref="StatusRules.PunishesActingAtEnd"/>).
    /// </summary>
    public uint StopDebuff { get; init; }

    /// <summary>The fight punishes any action now, or standing still in a role that casts (<see cref="FightState.MustStop"/>).</summary>
    public bool MustStop { get; init; }

    public float AnimationLock { get; init; }
    public bool GcdActive { get; init; }
    public uint GcdActionId { get; init; }
    public float GcdElapsed { get; init; }
    public float GcdTotal { get; init; }

    /// <summary>The ActionManager's cast is running (the client's own cast bar).</summary>
    public bool Casting { get; init; }

    /// <summary>The player character's cast, for the debug window.</summary>
    public bool PlayerCasting { get; init; }

    public uint CastActionId { get; init; }
    public float CastElapsed { get; init; }
    public float CastTotal { get; init; }

    public Downtime Downtime =>
        Dead ? Downtime.Dead
        : BetweenAreas ? Downtime.BetweenAreas
        : Cutscene ? Downtime.Cutscene
        : CantAct ? Downtime.CantAct
        : LimitBreak ? Downtime.LimitBreak
        : Punished || MustMove || StopDebuff != 0 || MustStop ? Downtime.MustStop
        : InCombat && EnemiesInCombat == 0 ? Downtime.NoTarget
        : Downtime.None;
}

/// <summary>
/// Reads the player's state once per framework update: animation lock, GCD recast, cast, and whatever stops them
/// acting. Only reads.
/// </summary>
internal sealed unsafe class GameReader(GameData data)
{
    /// <summary>How often to look for enemies and the player's statuses (seconds): it walks lists of objects.</summary>
    private const double ScanInterval = 0.1;

    private double lastScan = double.NegativeInfinity;
    private double lastUptimeScan = double.NegativeInfinity;
    private EnemyScan enemies;
    private List<EnemyCast> casts = [];
    private List<EnemySeen> seen = [];
    private List<uint> debuffsLanded = [];

    /// <summary>The cleansable debuffs on the party at the last scan; null when it wasn't looked at.</summary>
    private HashSet<(uint Entity, uint Status)>? partyDebuffs;

    private bool cantAct;
    private bool punished;
    private bool mustMove;

    /// <summary>
    /// The first of the player's debuffs that punish acting as they run out to do so, at the last scan, and when.
    /// </summary>
    private (uint Status, double Ends)? stopDebuff;
    private float lastCastElapsed;
    private double limitBreakSince = double.NaN;
    private uint kindTerritory = uint.MaxValue;
    private DutyKind dutyKind;

    public GameSnapshot Current { get; private set; }

    /// <summary>Which enemies nothing can hurt, from their statuses and the hits they take.</summary>
    public EnemyImmunity Immunity { get; } = new();

    /// <summary>The fight in progress, when the plugin knows it: some of its enemies don't count.</summary>
    public FightState? Fight { get; set; }

    /// <summary>A limit break was used: its cast and lock count as downtime until the player can act again.</summary>
    public void LimitBreakUsed(double time) => limitBreakSince = time;

    public GameSnapshot Read(double time)
    {
        var player = Service.ObjectTable.LocalPlayer;
        var condition = Service.Condition;
        var inCombat = condition[ConditionFlag.InCombat];

        if (time - lastScan >= ScanInterval) {
            lastScan = time;
            casts = [];
            seen = [];
            debuffsLanded = [];
            enemies = inCombat ? ScanEnemies(time, player) : default;
            if (inCombat && player is not null && Cleansing.CanCleanse(player.ClassJob.RowId)) {
                ScanPartyDebuffs(player.EntityId);
            }
            else {
                partyDebuffs = null;
            }

            cantAct = player is not null && HasStatus(player, data.IsLockingStatus);
            punished = player is not null && HasStatus(player, data.PunishesActing);
            mustMove = player is not null && HasStatus(player, data.MustMove)
                && Categories.Casts(GameData.Job(player.ClassJob.RowId).Role);
            stopDebuff = player is null ? null : FindStopDebuff(player, time);
            if ((enemies.Count > 0 || !inCombat) && !cantAct && !punished && !mustMove) {
                lastUptimeScan = time;
            }
        }

        var territory = Service.ClientState.TerritoryType;
        if (territory != kindTerritory) {
            kindTerritory = territory;
            dutyKind = data.DutyKindOf(territory);
        }

        var snapshot = new GameSnapshot
        {
            Time = time,
            LoggedIn = player is not null,
            EntityId = player?.EntityId ?? 0,
            ClassJobId = player?.ClassJob.RowId ?? 0,
            Level = player?.Level ?? 0,
            TerritoryId = territory,
            DutyKind = dutyKind,
            InDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95],
            InCombat = inCombat,
            PvP = Service.ClientState.IsPvP,
            Dead = player is not null && (player.IsDead || player.CurrentHp == 0) || condition[ConditionFlag.Unconscious],
            CantAct = cantAct,
            Cutscene = condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.WatchingCutscene]
                || condition[ConditionFlag.WatchingCutscene78],
            BetweenAreas = condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51],
            EnemiesInCombat = enemies.Count,
            DummyFight = enemies.Dummy,
            MainEnemy = enemies.Main,
            MainEnemyMaxHp = enemies.MainMaxHp,
            UptimeScanAt = lastUptimeScan,
            ScanAt = lastScan,
            EnemyCasts = casts,
            Enemies = seen,
            DebuffsLanded = debuffsLanded,
            Punished = punished,
            MustMove = mustMove,
            StopDebuff = StatusRules.MustStop(time, stopDebuff?.Ends) ? stopDebuff!.Value.Status : 0,
        };

        var manager = ActionManager.Instance();
        if (manager != null) {
            var cooldowns = manager->Cooldowns;
            var gcd = cooldowns.Length > ActionHooks.GcdRecastGroup ? cooldowns[ActionHooks.GcdRecastGroup] : default;
            var castElapsed = manager->CastTimeElapsed;
            var castTotal = manager->CastTimeTotal;

            // Casting while the cast's clock moves: a cancelled cast may leave its fields behind, frozen.
            var casting = manager->CastActionId != 0 && castTotal > 0 && castElapsed < castTotal
                && (castElapsed > lastCastElapsed || castElapsed < 0.05f);
            lastCastElapsed = castElapsed;

            snapshot = snapshot with
            {
                AnimationLock = manager->AnimationLock,
                GcdActive = gcd.IsActive,
                GcdActionId = gcd.ActionId,
                GcdElapsed = gcd.Elapsed,
                GcdTotal = gcd.Total,
                Casting = casting,
                PlayerCasting = player?.IsCasting ?? false,
                CastActionId = manager->CastActionId,
                CastElapsed = castElapsed,
                CastTotal = castTotal,
            };
        }

        // A limit break: from its use until it no longer casts or locks (at least half a second).
        if (!double.IsNaN(limitBreakSince)) {
            if (time - limitBreakSince > 0.5 && !snapshot.Casting && snapshot.AnimationLock <= 0) {
                limitBreakSince = double.NaN;
            }
            else {
                snapshot = snapshot with { LimitBreak = true };
            }
        }

        Current = snapshot;
        return snapshot;
    }

    /// <summary>The entity ids on the player's enmity list, refilled by each scan.</summary>
    private static readonly HashSet<uint> Haters = [];

    /// <summary>
    /// Enemies there to attack: they can be targeted, are fighting, and the player can hurt them. And whether one is a
    /// training dummy: a dummy fights the player while it is on their enmity list (seen in game by the user: attacking one
    /// puts it there and the player in combat, until it is reset from its menu), or has the in-combat flag. Also every enemy
    /// there to fight, counted or not, into <see cref="seen"/>, and every enemy's cast into <see cref="casts"/>, targetable
    /// or not (the user: Kefka's look-aways come from a statue in the back).
    /// </summary>
    private EnemyScan ScanEnemies(double time, IBattleChara? player)
    {
        ReadEnmityList();
        var count = 0;
        var dummy = false;
        IBattleNpc? main = null;
        foreach (var obj in Service.ObjectTable) {
            if (obj is not IBattleNpc npc || npc.IsDead) {
                continue;
            }

            if (npc.IsCasting && npc.CastActionType == GameData.KindAction
                && npc.BattleNpcKind is not (BattleNpcSubKind.Pet or BattleNpcSubKind.Buddy or BattleNpcSubKind.NpcPartyMember)) {
                casts.Add(new EnemyCast(npc.EntityId, npc.Name.TextValue, npc.CastActionId, time - npc.CurrentCastTime,
                    npc.TotalCastTime, npc.IsTargetable));
            }

            if (!npc.IsTargetable) {
                continue;
            }

            var fighting = (npc.StatusFlags & StatusFlags.InCombat) != 0;
            bool counts;
            if (GameData.DummyNameIds.Contains(npc.NameId)) {
                counts = fighting || Haters.Contains(npc.EntityId);
                dummy |= counts;
            }
            else {
                counts = npc.BattleNpcKind is BattleNpcSubKind.Combatant or BattleNpcSubKind.BNpcPart
                    && fighting && (npc.StatusFlags & StatusFlags.Hostile) != 0;
                if (counts) {
                    var hpShare = npc.MaxHp > 0 ? (float)npc.CurrentHp / npc.MaxHp : 1;
                    var immune = EnemyImmunity.HasNothingToLose(npc.CurrentHp, npc.MaxHp) || HasStatus(npc, data.IsImmunity);
                    var state = Fight is { } fight && fight.IsPointless(npc.BaseId) ? EnemyState.Pointless
                        : Immunity.IsImmune(npc.EntityId, immune) ? EnemyState.Immune
                        : Immunity.IsImmuneToPlayer(npc.EntityId) || IsSomeoneElses(npc, player) ? EnemyState.NotYours
                        : Fight is { } known && known.MustLive(npc.BaseId, hpShare, id => HasStatus(npc, s => s == id), AnyPlayerHas)
                            ? EnemyState.MustLive
                        : EnemyState.Counts;
                    seen.Add(new EnemySeen(npc.EntityId, npc.BaseId, npc.NameId, state, hpShare));
                    counts = state == EnemyState.Counts;
                }
            }

            if (counts) {
                count++;
                if (main is null || npc.MaxHp > main.MaxHp) {
                    main = npc;
                }
            }
        }

        return new EnemyScan(count, dummy, main?.Name.TextValue, main?.MaxHp ?? 0);
    }

    /// <summary>
    /// The debuffs a cleanse takes off that are new on the party since the last scan, into <see cref="debuffsLanded"/>. The
    /// first look at a party finds nothing new: when its debuffs landed isn't known.
    /// </summary>
    private void ScanPartyDebuffs(uint playerId)
    {
        var found = new HashSet<(uint Entity, uint Status)>();
        foreach (var obj in Service.ObjectTable) {
            if (obj is not IBattleChara member || member.IsDead || !(member.EntityId == playerId
                || (member.StatusFlags & StatusFlags.PartyMember) != 0
                || member is IBattleNpc { BattleNpcKind: BattleNpcSubKind.NpcPartyMember })) {
                continue;
            }

            foreach (ref readonly var status in Statuses(member)) {
                if (status.StatusId != 0 && data.IsCleansable(status.StatusId)
                    && found.Add((member.EntityId, status.StatusId))
                    && partyDebuffs is not null && !partyDebuffs.Contains((member.EntityId, status.StatusId))) {
                    debuffsLanded.Add(status.StatusId);
                }
            }
        }

        partyDebuffs = found;
    }

    /// <summary>
    /// The enemy's status lets only those with another one hurt it (a duel), and the player has none; or the player's own
    /// keeps them from hurting it (a pack to each group).
    /// </summary>
    private bool IsSomeoneElses(IBattleNpc enemy, IBattleChara? player)
    {
        if (player is null) {
            return false;
        }

        foreach (ref readonly var status in Statuses(enemy)) {
            if (status.StatusId != 0 && data.HurtOnlyBy(status.StatusId) is { Count: > 0 } needed && !HasStatus(player, needed.Contains)) {
                return true;
            }
        }

        foreach (ref readonly var status in Statuses(player)) {
            if (status.StatusId != 0 && data.LimitOf(status.StatusId) is { } limit && limit.Stops(EnglishName(enemy))) {
                return true;
            }
        }

        return false;
    }

    /// <summary>What an enemy is called, in English: the form its status says it has taken, or its own name.</summary>
    private string EnglishName(IBattleNpc enemy)
    {
        foreach (ref readonly var status in Statuses(enemy)) {
            if (status.StatusId != 0 && data.FormOf(status.StatusId) is { } form) {
                return form;
            }
        }

        return data.EnglishEnemyName(enemy.NameId);
    }

    /// <summary>Any player there, dead or not, has a status.</summary>
    private static bool AnyPlayerHas(uint statusId)
    {
        foreach (var obj in Service.ObjectTable) {
            if (obj is IPlayerCharacter other && HasStatus(other, id => id == statusId)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The first of the player's debuffs to run out that punish acting as they do, and when that is. One whose time is up is
    /// there until the server takes it off; one that never had a time doesn't run out.
    /// </summary>
    private (uint Status, double Ends)? FindStopDebuff(IBattleChara player, double time)
    {
        (uint Status, double Ends)? first = null;
        foreach (ref readonly var status in Statuses(player)) {
            if (status.StatusId == 0 || !data.PunishesActingAtEnd(status.StatusId)) {
                continue;
            }

            // A time below 0 is one the server hasn't confirmed yet (a fact from BossMod).
            var left = Math.Abs(status.RemainingTime);
            var ends = left > 0 ? time + left
                : stopDebuff is { } last && last.Status == status.StatusId ? last.Ends
                : double.PositiveInfinity;
            if (ends < (first?.Ends ?? double.PositiveInfinity)) {
                first = (status.StatusId, ends);
            }
        }

        return first;
    }

    private static bool HasStatus(IBattleChara chara, Func<uint, bool> rule)
    {
        foreach (ref readonly var status in Statuses(chara)) {
            if (status.StatusId != 0 && rule(status.StatusId)) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A character's statuses, read where the game keeps them (Dalamud's list makes an object for each), up to the slots
    /// it has, as Dalamud's list does.
    /// </summary>
    private static ReadOnlySpan<Status> Statuses(IBattleChara chara)
    {
        if (chara.Address == nint.Zero) {
            return [];
        }

        ref var manager = ref ((BattleChara*)chara.Address)->StatusManager;
        return manager.Status[..Math.Min(manager.NumValidStatuses, manager.Status.Length)];
    }

    /// <summary>What a scan of the enemies found.</summary>
    private readonly record struct EnemyScan(int Count, bool Dummy, string? Main, uint MainMaxHp);

    /// <summary>The enemies on the player's enmity list (<see cref="UIState.Hater"/>), into <see cref="Haters"/>.</summary>
    private static void ReadEnmityList()
    {
        Haters.Clear();
        var state = UIState.Instance();
        if (state == null) {
            return;
        }

        ref var hater = ref state->Hater;
        var haters = hater.Haters;
        var count = Math.Clamp(hater.HaterCount, 0, haters.Length);
        for (var i = 0; i < count; i++) {
            Haters.Add(haters[i].EntityId);
        }
    }
}
