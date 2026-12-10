using System;
using System.Collections.Generic;
using System.Linq;
using AlwaysBeCasting.Analysis;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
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
}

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
    private bool cantAct;
    private float lastCastElapsed;
    private double limitBreakSince = double.NaN;
    private uint kindTerritory = uint.MaxValue;
    private DutyKind dutyKind;

    public GameSnapshot Current { get; private set; }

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
            enemies = inCombat ? ScanEnemies(time, casts) : default;
            cantAct = player is not null && player.StatusList.Any(s => s.StatusId != 0 && data.IsLockingStatus(s.StatusId));
            if ((enemies.Count > 0 || !inCombat) && !cantAct) {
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
    /// Enemies that can be targeted and are fighting, and whether one is a training dummy. A dummy fights the player
    /// while it is on their enmity list (seen in game by the user: attacking one puts it there and the player in
    /// combat, until it is reset from its menu), or has the in-combat flag. Also every enemy's cast into
    /// <paramref name="casts"/>, targetable or not (the user: Kefka's look-aways come from a statue in the back).
    /// </summary>
    private static EnemyScan ScanEnemies(double time, List<EnemyCast> casts)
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
