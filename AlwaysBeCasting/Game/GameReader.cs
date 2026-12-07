using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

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
    public bool InDuty { get; init; }
    public bool InCombat { get; init; }
    public bool PvP { get; init; }
    public bool Dead { get; init; }
    public bool CantAct { get; init; }
    public bool Cutscene { get; init; }
    public bool BetweenAreas { get; init; }
    public int EnemiesInCombat { get; init; }
    public bool LimitBreak { get; init; }

    /// <summary>
    /// The last scan (enemies, statuses) that saw the player able to act. Downtime the scans find started after it.
    /// </summary>
    public double UptimeScanAt { get; init; }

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

    public bool InFight => InDuty && InCombat && !PvP;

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
    private int enemiesInCombat;
    private bool cantAct;
    private float lastCastElapsed;
    private double limitBreakSince = double.NaN;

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
            enemiesInCombat = inCombat ? CountEnemiesInCombat() : 0;
            cantAct = player is not null && player.StatusList.Any(s => s.StatusId != 0 && data.IsLockingStatus(s.StatusId));
            if ((enemiesInCombat > 0 || !inCombat) && !cantAct) {
                lastUptimeScan = time;
            }
        }

        var snapshot = new GameSnapshot
        {
            Time = time,
            LoggedIn = player is not null,
            EntityId = player?.EntityId ?? 0,
            ClassJobId = player?.ClassJob.RowId ?? 0,
            Level = player?.Level ?? 0,
            TerritoryId = Service.ClientState.TerritoryType,
            InDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95],
            InCombat = inCombat,
            PvP = Service.ClientState.IsPvP,
            Dead = player is not null && (player.IsDead || player.CurrentHp == 0) || condition[ConditionFlag.Unconscious],
            CantAct = cantAct,
            Cutscene = condition[ConditionFlag.OccupiedInCutSceneEvent] || condition[ConditionFlag.WatchingCutscene]
                || condition[ConditionFlag.WatchingCutscene78],
            BetweenAreas = condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51],
            EnemiesInCombat = enemiesInCombat,
            UptimeScanAt = lastUptimeScan,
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

    /// <summary>Enemies that can be targeted and are fighting.</summary>
    private static int CountEnemiesInCombat()
    {
        var count = 0;
        foreach (var obj in Service.ObjectTable) {
            if (obj is IBattleNpc npc
                && npc.BattleNpcKind is BattleNpcSubKind.Combatant or BattleNpcSubKind.BNpcPart
                && npc.IsTargetable && !npc.IsDead
                && (npc.StatusFlags & (StatusFlags.Hostile | StatusFlags.InCombat)) == (StatusFlags.Hostile | StatusFlags.InCombat)) {
                count++;
            }
        }

        return count;
    }
}
