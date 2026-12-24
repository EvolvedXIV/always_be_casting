using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AlwaysBeCasting.Analysis;
using AlwaysBeCasting.Reports;
using Xunit;

namespace AlwaysBeCasting.Tests;

public sealed class ReportStoreTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "abc-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root)) {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void KeepsTheLastTwentyNewestFirst()
    {
        var store = new ReportStore(root);
        for (var i = 0; i < 25; i++) {
            store.Add(Report(i));
        }

        Assert.Equal(ReportStore.RecentLimit, store.Recent.Count);
        Assert.Equal(24, store.Recent[0].Report.GcdCount);
        Assert.Equal(5, store.Recent[^1].Report.GcdCount);
        Assert.Equal(ReportStore.RecentLimit, Directory.GetFiles(Path.Combine(root, "recent")).Length);
    }

    [Fact]
    public void SavedReportsDoNotCountTowardTheTwenty()
    {
        var store = new ReportStore(root);
        for (var i = 0; i < 20; i++) {
            store.Add(Report(i));
        }

        var keep = store.Recent[^1].Report.Id; // the oldest
        Assert.True(store.SaveRun(keep));
        Assert.Equal(19, store.Recent.Count);

        for (var i = 20; i < 30; i++) {
            store.Add(Report(i));
        }

        Assert.Equal(ReportStore.RecentLimit, store.Recent.Count);
        var saved = Assert.Single(store.Saved);
        Assert.Equal(keep, saved.Report.Id);
        Assert.True(saved.Saved);
        Assert.True(File.Exists(Path.Combine(root, "saved", keep + ".json")));
    }

    [Fact]
    public void AReportCanGoStraightToTheSavedOnes()
    {
        // A fight in a kind of duty with no Report tick, saved from the overlay's button: no recent one makes room for it.
        var store = new ReportStore(root);
        for (var i = 0; i < 20; i++) {
            store.Add(Report(i, "run" + i));
        }

        var fight = Report(20, "unkept");
        fight.DebugLog = ["a line"];
        store.Add(fight, keep: true);
        Assert.Equal(20, store.Recent.Count);
        Assert.Equal(fight.Id, Assert.Single(store.Saved).Report.Id);
        Assert.Equal(["a line"], store.ReadLog(fight.Id));

        // The next fight of that duty goes with it, as with any saved duty.
        store.Add(Report(21, "unkept"));
        Assert.Equal(2, store.Saved.Count);
        var reloaded = new ReportStore(root);
        reloaded.Load();
        Assert.Equal((20, 2), (reloaded.Recent.Count, reloaded.Saved.Count));
    }

    [Fact]
    public void ReloadsWhatWasWritten()
    {
        var store = new ReportStore(root);
        var report = Report(3);
        report.Gaps.Add(RulesTests.Gap(delay: 0.4, weaves: 2, time: 12));
        report.Gaps[0].Clipping = 0.3;
        report.Gaps[0].RecastLag = 0.085;
        report.Gaps[0].RecastRestart = 0.08;
        report.Gaps[0].Actions[0].Response = 0.12;
        report.Gaps[0].Actions[0].AnsweredAt = 12.12;
        report.Gaps[0].Actions[0].LockedUntil = 12.72;
        report.Gaps[0].Actions[0].Buffs = [167, 157];
        report.Gaps[0].Actions[0].PressedAt = 11.9;
        report.Gaps[0].Actions[0].Press = PressKind.Queued;
        report.Gaps[0].Actions[0].CastConfirmedAt = 12.05;
        report.Gaps[0].Actions[1].RejectedAt = 12.9;
        report.Gaps[0].Actions[1].ServerCancelledAt = 12.95;
        report.Gaps[0].Actions[1].CancelCause = CancelCause.Knockback;
        report.Gaps[0].Actions[1].CastByServerOnly = true;
        report.DebugLog = ["0:12.000  USE Glare III", "0:12.050  ANSWER Glare III"];
        report.RunId = "20261207-100000-abcdef";
        report.Enemy = "Scathach";
        report.Gaps[0].RangeFlags.Add(new RangeFlag { Time = 13, MessageId = 565 });
        store.Add(report);
        store.Add(Report(4));
        store.SaveRun(report.RunKey);

        var reloaded = new ReportStore(root);
        reloaded.Load();

        Assert.Single(reloaded.Recent);
        var saved = Assert.Single(reloaded.Saved).Report;
        Assert.Equal(report.Id, saved.Id);
        Assert.Equal("Test Duty", saved.Duty);
        Assert.Equal(Role.Healer, saved.Role);
        Assert.Equal(report.StartedUtc, saved.StartedUtc);
        var gap = Assert.Single(saved.Gaps);
        Assert.Equal(0.4, gap.Delay, 9);
        Assert.Equal(0.085, gap.RecastLag, 9);
        Assert.Equal(0.08, gap.RecastRestart!.Value, 9);
        Assert.Equal(WeaveCategory.Double, gap.Category);
        Assert.Equal(report.Gaps[0].Lag, gap.Lag, 9);
        Assert.Equal(565u, Assert.Single(gap.RangeFlags).MessageId);
        Assert.Equal(0.12, gap.Actions[0].Response!.Value, 9);
        Assert.Equal(12.12, gap.Actions[0].AnsweredAt!.Value, 9);
        Assert.Equal(12.72, gap.Actions[0].LockedUntil!.Value, 9);
        Assert.Equal([167u, 157u], gap.Actions[0].Buffs!);
        Assert.Null(gap.Actions[1].Buffs);
        Assert.Equal(11.9, gap.Actions[0].PressedAt!.Value, 9);
        Assert.Equal(PressKind.Queued, gap.Actions[0].Press);
        Assert.Equal(12.05, gap.Actions[0].CastConfirmedAt!.Value, 9);
        Assert.Equal(12.9, gap.Actions[1].RejectedAt!.Value, 9);
        Assert.Equal(12.95, gap.Actions[1].ServerCancelledAt!.Value, 9);
        Assert.Equal(PressKind.None, gap.Actions[1].Press);
        Assert.Equal(CancelCause.Knockback, gap.Actions[1].CancelCause);
        Assert.Equal(CancelCause.None, gap.Actions[0].CancelCause);
        Assert.True(gap.Actions[1].CastByServerOnly);
        Assert.False(gap.Actions[0].CastByServerOnly);
        Assert.Equal("20261207-100000-abcdef", saved.RunId);
        Assert.Equal("Scathach", saved.Enemy);

        // The log is in a file of its own, read when asked for.
        Assert.Null(saved.DebugLog);
        Assert.True(saved.HasDebugLog);
        Assert.Equal(["0:12.000  USE Glare III", "0:12.050  ANSWER Glare III"], reloaded.ReadLog(saved.Id)!);
        Assert.False(reloaded.Recent[0].Report.HasDebugLog);
        Assert.Null(reloaded.ReadLog(reloaded.Recent[0].Report.Id));
    }

    [Fact]
    public void KeepsTheNewFieldsAndUpgradesOldReports()
    {
        var store = new ReportStore(root);
        var report = Report(5);
        report.Level = 100;
        report.GcdRecast = 2.41;
        report.Downtime = 12.5;
        var cut = RulesTests.Gap(delay: 1.59, weaves: 0);
        cut.Actions.RemoveAt(1);
        cut.BeforeDowntime = true;
        cut.Actions[0].Lock = 0.6;
        cut.Actions[0].Recast = 2.41;
        cut.LookAways.Add(new LookAwayFlag { Time = 1.25, ActionId = 49434, Name = "Death Shriek" });
        report.Gaps.Add(cut);
        var after = RulesTests.Gap(delay: 0.3, weaves: 0, time: 30, expected: 1.0);
        after.Actions.RemoveAt(0);
        after.AfterDowntime = true;
        after.ReturnGrace = 1.0;
        report.Gaps.Add(after);
        store.Add(report);

        // A report from 0.1.0.0: a gap across 18s of downtime.
        var old = Report(6);
        old.Format = 1;
        var across = RulesTests.Gap(delay: 2.0, weaves: 0);
        across.Downtime = 18;
        old.Gaps.Add(across);
        old.Gaps.Add(RulesTests.Gap(delay: 0.3, weaves: 0));
        store.Add(old);

        var reloaded = new ReportStore(root);
        reloaded.Load();
        var mine = reloaded.Recent.Single(r => r.Report.Id == report.Id).Report;
        Assert.Equal(100, mine.Level);
        Assert.Equal(2.41, mine.GcdRecast, 9);
        Assert.Equal(12.5, mine.Downtime, 9);
        Assert.Equal(2, mine.Gaps.Count);
        var gap = mine.Gaps[0];
        Assert.True(gap.BeforeDowntime);
        Assert.Equal(0.6, gap.Actions[0].Lock!.Value, 9);
        Assert.Equal(2.41, gap.Actions[0].Recast!.Value, 9);
        Assert.Equal((1.25, 49434u, "Death Shriek"), (Assert.Single(gap.LookAways).Time, gap.LookAways[0].ActionId, gap.LookAways[0].Name));
        Assert.Equal(0, gap.ReturnGrace);
        Assert.Equal(1.0, mine.Gaps[1].ReturnGrace, 9);

        var upgraded = reloaded.Recent.Single(r => r.Report.Id == old.Id).Report;
        Assert.Equal(FightReport.CurrentFormat, upgraded.Format);
        Assert.Equal(0.3, Assert.Single(upgraded.Gaps).Delay, 9);
        Assert.Null(upgraded.Gaps[0].RecastRestart);
    }

    [Fact]
    public void DeletesRecentAndSaved()
    {
        var store = new ReportStore(root);
        var a = Report(1);
        var b = Report(2);
        store.Add(a);
        store.Add(b);
        store.SaveRun(a.Id);

        Assert.True(store.Delete(a.Id));
        Assert.True(store.Delete(b.Id));
        Assert.False(store.Delete("nope"));
        Assert.Empty(store.Recent);
        Assert.Empty(store.Saved);
        Assert.Empty(Directory.GetFiles(root, "*.json", SearchOption.AllDirectories));
    }

    [Fact]
    public void KeepsTheLastTwentyRunsWithAllTheirFights()
    {
        var store = new ReportStore(root);
        for (var run = 0; run < 25; run++) {
            for (var fight = 0; fight < 3; fight++) {
                var report = Report(run * 10 + fight, $"run{run:D2}");
                report.DebugLog = run == 0 ? ["0:00.000  FIGHT STARTED"] : null;
                store.Add(report);
            }
        }

        Assert.Equal(ReportStore.RecentLimit, store.RecentRuns.Count);
        Assert.Equal(3 * ReportStore.RecentLimit, store.Recent.Count);
        Assert.Equal("run24", store.RecentRuns[0].Key);
        Assert.Equal("run05", store.RecentRuns[^1].Key);
        Assert.Equal(3 * ReportStore.RecentLimit, Directory.GetFiles(Path.Combine(root, "recent"), "*.json").Length);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "recent"), "*.log")); // run 0's went with it
    }

    [Fact]
    public void GroupsRunsNewestFirstAndTheirFightsOldestFirst()
    {
        var store = new ReportStore(root);
        store.Add(Report(1, "a"));
        store.Add(Report(2)); // from before runs: alone
        store.Add(Report(3, "a"));
        store.Add(Report(4, "b"));

        var runs = store.RecentRuns;
        Assert.Equal(3, runs.Count);
        Assert.Equal("b", runs[0].Key);
        Assert.Equal("a", runs[1].Key);
        Assert.Equal([1, 3], runs[1].Fights.Select(f => f.Report.GcdCount));
        Assert.Equal(runs[2].First.Id, runs[2].Key);
        Assert.Equal(120, runs[1].FightTime, 9);
    }

    [Fact]
    public void ASavedRunKeepsItsNewFights()
    {
        var store = new ReportStore(root);
        var first = Report(1, "a");
        first.DebugLog = ["0:00.000  FIGHT STARTED"];
        store.Add(first);
        store.Add(Report(2, "b"));
        Assert.True(store.SaveRun("a"));
        Assert.False(store.SaveRun("a"));
        Assert.True(File.Exists(Path.Combine(root, "saved", first.Id + ".log")));
        Assert.Equal(["0:00.000  FIGHT STARTED"], store.ReadLog(first.Id)!);

        // The duty goes on after it was saved.
        var later = Report(3, "a");
        store.Add(later);
        var run = Assert.Single(store.SavedRuns);
        Assert.Equal(2, run.Fights.Count);
        Assert.True(run.Saved);
        Assert.True(File.Exists(Path.Combine(root, "saved", later.Id + ".json")));
        Assert.Equal("b", Assert.Single(store.RecentRuns).Key);

        Assert.True(store.DeleteRun("a"));
        Assert.Empty(store.Saved);
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "saved")));
        Assert.Single(store.Recent);
    }

    [Fact]
    public void SkipsUnreadableFiles()
    {
        Directory.CreateDirectory(Path.Combine(root, "recent"));
        File.WriteAllText(Path.Combine(root, "recent", "broken.json"), "{ not json");
        var errors = new List<string>();
        var store = new ReportStore(root, (message, _) => errors.Add(message));
        store.Add(Report(1));

        var reloaded = new ReportStore(root, (message, _) => errors.Add(message));
        reloaded.Load();

        Assert.Single(reloaded.Recent);
        Assert.Contains(errors, e => e.Contains("broken.json"));
    }

    [Fact]
    public void RefusesIdsThatLeaveTheFolder()
    {
        var store = new ReportStore(root);
        store.Add(Report(1));
        Assert.False(store.Delete("../recent/x"));
        Assert.Throws<ArgumentException>(() => store.Add(new FightReport { Id = "../escape" }));
    }

    private static FightReport Report(int index, string? runId = null) => new()
    {
        RunId = runId,
        Id = FightReport.NewId(new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc).AddMinutes(index)),
        StartedUtc = new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc).AddMinutes(index),
        Duration = 60,
        Duty = "Test Duty",
        Job = "WHM",
        JobId = 24,
        Role = Role.Healer,
        GcdCount = index,
    };
}
