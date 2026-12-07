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
        Assert.True(store.Save(keep));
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
    public void ReloadsWhatWasWritten()
    {
        var store = new ReportStore(root);
        var report = Report(3);
        report.Gaps.Add(RulesTests.Gap(delay: 0.4, weaves: 2, time: 12));
        report.Gaps[0].Clipping = 0.3;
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
        report.DebugLog = ["0:12.000  USE Glare III", "0:12.050  ANSWER Glare III"];
        report.Gaps[0].RangeFlags.Add(new RangeFlag { Time = 13, MessageId = 565 });
        store.Add(report);
        store.Add(Report(4));
        store.Save(report.Id);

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
        Assert.Equal(["0:12.000  USE Glare III", "0:12.050  ANSWER Glare III"], saved.DebugLog!);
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
        report.Gaps.Add(cut);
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
        var gap = Assert.Single(mine.Gaps);
        Assert.True(gap.BeforeDowntime);
        Assert.Equal(0.6, gap.Actions[0].Lock!.Value, 9);
        Assert.Equal(2.41, gap.Actions[0].Recast!.Value, 9);

        var upgraded = reloaded.Recent.Single(r => r.Report.Id == old.Id).Report;
        Assert.Equal(FightReport.CurrentFormat, upgraded.Format);
        Assert.Equal(0.3, Assert.Single(upgraded.Gaps).Delay, 9);
    }

    [Fact]
    public void DeletesRecentAndSaved()
    {
        var store = new ReportStore(root);
        var a = Report(1);
        var b = Report(2);
        store.Add(a);
        store.Add(b);
        store.Save(a.Id);

        Assert.True(store.Delete(a.Id));
        Assert.True(store.Delete(b.Id));
        Assert.False(store.Delete("nope"));
        Assert.Empty(store.Recent);
        Assert.Empty(store.Saved);
        Assert.Empty(Directory.GetFiles(root, "*.json", SearchOption.AllDirectories));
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

    private static FightReport Report(int index) => new()
    {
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
