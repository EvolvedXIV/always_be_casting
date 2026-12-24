using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AlwaysBeCasting.Analysis;

namespace AlwaysBeCasting.Reports;

/// <summary>A report and where it is kept.</summary>
public sealed record StoredReport(FightReport Report, bool Saved);

/// <summary>A duty run's fights as kept, oldest first: one entry in the report list.</summary>
public sealed record ReportRun(string Key, IReadOnlyList<StoredReport> Fights, bool Saved)
{
    public FightReport First => Fights[0].Report;

    public FightReport Last => Fights[^1].Report;

    /// <summary>The duty's name (the first fight's).</summary>
    public string Duty => First.Duty;

    public DateTime StartedUtc => First.StartedUtc;

    /// <summary>The jobs played, in order (more than one only at training dummies).</summary>
    public IEnumerable<string> Jobs => Fights.Select(f => f.Report.Job).Distinct();

    /// <summary>Time in combat, the fights' lengths added up (seconds).</summary>
    public double FightTime => Fights.Sum(f => f.Report.Duration);

    /// <summary>Reports grouped by run (<see cref="FightReport.RunKey"/>), the newest run first.</summary>
    public static List<ReportRun> Group(IEnumerable<StoredReport> reports, bool saved) =>
        reports.GroupBy(r => r.Report.RunKey)
            .Select(g => new ReportRun(
                g.Key,
                g.OrderBy(r => r.Report.StartedUtc).ThenBy(r => r.Report.Id, StringComparer.Ordinal).ToList(),
                saved))
            .OrderByDescending(r => r.Last.StartedUtc)
            .ThenByDescending(r => r.Key, StringComparer.Ordinal)
            .ToList();
}

/// <summary>
/// Fight reports on disk: those of the last <see cref="RecentLimit"/> duty runs in <c>recent/</c>, the oldest run's
/// deleted as new ones come, and the runs the player saved in <c>saved/</c>, kept until they delete them. One JSON file
/// per fight, and its debug log (testing builds) next to it in a <c>.log</c> file, read only when asked for.
///
/// The lists can be read from any thread (they are snapshots). Changes do file IO: make them from one thread at a
/// time, off the game's thread.
/// </summary>
public sealed class ReportStore
{
    public const int RecentLimit = 20;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly object gate = new();
    private readonly string recentDir;
    private readonly string savedDir;
    private readonly Action<string, Exception>? onError;

    private IReadOnlyList<StoredReport> recent = [];
    private IReadOnlyList<StoredReport> saved = [];
    private IReadOnlyList<ReportRun> recentRuns = [];
    private IReadOnlyList<ReportRun> savedRuns = [];
    private int version;

    public ReportStore(string root, Action<string, Exception>? onError = null)
    {
        recentDir = Path.Combine(root, "recent");
        savedDir = Path.Combine(root, "saved");
        this.onError = onError;
    }

    /// <summary>The last runs' fights, newest first.</summary>
    public IReadOnlyList<StoredReport> Recent
    {
        get {
            lock (gate) {
                return recent;
            }
        }
    }

    /// <summary>Reports the player saved, newest first.</summary>
    public IReadOnlyList<StoredReport> Saved
    {
        get {
            lock (gate) {
                return saved;
            }
        }
    }

    /// <summary>The last runs, newest first.</summary>
    public IReadOnlyList<ReportRun> RecentRuns
    {
        get {
            lock (gate) {
                return recentRuns;
            }
        }
    }

    /// <summary>The saved runs, newest first.</summary>
    public IReadOnlyList<ReportRun> SavedRuns
    {
        get {
            lock (gate) {
                return savedRuns;
            }
        }
    }

    /// <summary>Changes whenever the lists change.</summary>
    public int Version
    {
        get {
            lock (gate) {
                return version;
            }
        }
    }

    /// <summary>Reads both folders. Unreadable files are reported and skipped.</summary>
    public void Load()
    {
        var loadedRecent = ReadAll(recentDir).Select(r => new StoredReport(r, false)).ToList();
        var loadedSaved = ReadAll(savedDir).Select(r => new StoredReport(r, true)).ToList();
        lock (gate) {
            Set(loadedRecent, loadedSaved);
        }

        Prune();
    }

    /// <summary>
    /// Writes a new fight: with the saved ones when its run was saved, else with the recent ones, deleting the oldest
    /// runs beyond the limit. Its debug log goes to a file of its own.
    /// </summary>
    /// <param name="keep">Straight to the saved ones.</param>
    public void Add(FightReport report, bool keep = false)
    {
        if (string.IsNullOrEmpty(report.Id)) {
            report.Id = FightReport.NewId(report.StartedUtc);
        }

        var toSaved = keep || (!string.IsNullOrEmpty(report.RunId) && Saved.Any(r => r.Report.RunKey == report.RunKey));
        var dir = toSaved ? savedDir : recentDir;
        Directory.CreateDirectory(dir);
        if (report.DebugLog is { Count: > 0 } log) {
            File.WriteAllLines(LogPathFor(dir, report.Id), log);
            report.HasDebugLog = true;
        }

        report.DebugLog = null;
        File.WriteAllText(PathFor(dir, report.Id), JsonSerializer.Serialize(report, JsonOptions));

        lock (gate) {
            var entry = new StoredReport(report, toSaved);
            Set(toSaved ? recent : recent.Append(entry), toSaved ? saved.Append(entry) : saved);
        }

        if (!toSaved) {
            Prune();
        }
    }

    /// <summary>Keeps a recent run's fights for good. They no longer count toward the recent ones.</summary>
    public bool SaveRun(string runKey)
    {
        var fights = Recent.Where(r => r.Report.RunKey == runKey).ToList();
        if (fights.Count == 0) {
            return false;
        }

        Directory.CreateDirectory(savedDir);
        foreach (var fight in fights) {
            MoveIfThere(PathFor(recentDir, fight.Report.Id), PathFor(savedDir, fight.Report.Id));
            MoveIfThere(LogPathFor(recentDir, fight.Report.Id), LogPathFor(savedDir, fight.Report.Id));
        }

        lock (gate) {
            Set(recent.Where(r => !fights.Contains(r)), saved.Concat(fights.Select(f => f with { Saved = true })));
        }

        return true;
    }

    /// <summary>Deletes a fight's report, recent or saved.</summary>
    public bool Delete(string id) => DeleteWhere(r => r.Report.Id == id);

    /// <summary>Deletes every fight of a run, recent or saved.</summary>
    public bool DeleteRun(string runKey) => DeleteWhere(r => r.Report.RunKey == runKey);

    /// <summary>A fight's debug log, when it has one.</summary>
    public List<string>? ReadLog(string id)
    {
        StoredReport? entry;
        lock (gate) {
            entry = recent.Concat(saved).FirstOrDefault(r => r.Report.Id == id);
        }

        if (entry is null) {
            return null;
        }

        var path = LogPathFor(entry.Saved ? savedDir : recentDir, id);
        return File.Exists(path) ? [.. File.ReadAllLines(path)] : null;
    }

    private bool DeleteWhere(Func<StoredReport, bool> which)
    {
        List<StoredReport> entries;
        lock (gate) {
            entries = recent.Concat(saved).Where(which).ToList();
        }

        if (entries.Count == 0) {
            return false;
        }

        foreach (var entry in entries) {
            var dir = entry.Saved ? savedDir : recentDir;
            DeleteIfThere(PathFor(dir, entry.Report.Id));
            DeleteIfThere(LogPathFor(dir, entry.Report.Id));
        }

        lock (gate) {
            Set(recent.Where(r => !entries.Contains(r)), saved.Where(r => !entries.Contains(r)));
        }

        return true;
    }

    /// <summary>New lists and their runs. Call with the lock held.</summary>
    private void Set(IEnumerable<StoredReport> newRecent, IEnumerable<StoredReport> newSaved)
    {
        recent = Sorted(newRecent);
        saved = Sorted(newSaved);
        recentRuns = ReportRun.Group(recent, false);
        savedRuns = ReportRun.Group(saved, true);
        version++;
    }

    /// <summary>Deletes the fights of the runs beyond the newest <see cref="RecentLimit"/>.</summary>
    private void Prune()
    {
        var runs = RecentRuns;
        if (runs.Count <= RecentLimit) {
            return;
        }

        var old = runs.Skip(RecentLimit).SelectMany(r => r.Fights).ToList();
        foreach (var entry in old) {
            try {
                DeleteIfThere(PathFor(recentDir, entry.Report.Id));
                DeleteIfThere(LogPathFor(recentDir, entry.Report.Id));
            }
            catch (Exception e) {
                onError?.Invoke($"Could not delete the old report {entry.Report.Id}", e);
            }
        }

        lock (gate) {
            Set(recent.Where(r => !old.Contains(r)), saved);
        }
    }

    private static void MoveIfThere(string from, string to)
    {
        if (File.Exists(from)) {
            File.Move(from, to, overwrite: true);
        }
    }

    private static void DeleteIfThere(string path)
    {
        if (File.Exists(path)) {
            File.Delete(path);
        }
    }

    private IEnumerable<FightReport> ReadAll(string dir)
    {
        if (!Directory.Exists(dir)) {
            yield break;
        }

        foreach (var path in Directory.EnumerateFiles(dir, "*.json")) {
            FightReport? report = null;
            try {
                report = JsonSerializer.Deserialize<FightReport>(File.ReadAllText(path), JsonOptions);
            }
            catch (Exception e) {
                onError?.Invoke($"Could not read the report {Path.GetFileName(path)}", e);
            }

            if (report is null) {
                continue;
            }

            // The file name is the id: a renamed file must still delete the right file.
            report.Id = Path.GetFileNameWithoutExtension(path);
            report.Upgrade();
            yield return report;
        }
    }

    private static List<StoredReport> Sorted(IEnumerable<StoredReport> reports) =>
        reports.OrderByDescending(r => r.Report.StartedUtc)
            .ThenByDescending(r => r.Report.Id, StringComparer.Ordinal)
            .ToList();

    private static string LogPathFor(string dir, string id) => Path.ChangeExtension(PathFor(dir, id), ".log");

    private static string PathFor(string dir, string id)
    {
        // Ids come from file names or from NewId; never let one leave the folder.
        if (id.Length == 0 || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || id.Contains("..", StringComparison.Ordinal)) {
            throw new ArgumentException($"Not a report id: {id}", nameof(id));
        }

        return Path.Combine(dir, id + ".json");
    }
}
