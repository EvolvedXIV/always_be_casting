using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AlwaysBeCasting.Analysis;

namespace AlwaysBeCasting.Reports;

/// <summary>A report and where it is kept.</summary>
public sealed record StoredReport(FightReport Report, bool Saved);

/// <summary>
/// Fight reports on disk: the last <see cref="RecentLimit"/> fights in <c>recent/</c>, the oldest deleted as new ones
/// come, and reports the player saved in <c>saved/</c>, kept until they delete them. One JSON file per report.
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
    private int version;

    public ReportStore(string root, Action<string, Exception>? onError = null)
    {
        recentDir = Path.Combine(root, "recent");
        savedDir = Path.Combine(root, "saved");
        this.onError = onError;
    }

    /// <summary>The last fights, newest first.</summary>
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
        var loadedRecent = Sorted(ReadAll(recentDir).Select(r => new StoredReport(r, false)));
        var loadedSaved = Sorted(ReadAll(savedDir).Select(r => new StoredReport(r, true)));
        Publish(loadedRecent, loadedSaved);
        Prune();
    }

    /// <summary>Writes a new fight to the recent ones, deleting the oldest beyond the limit.</summary>
    public void Add(FightReport report)
    {
        if (string.IsNullOrEmpty(report.Id)) {
            report.Id = FightReport.NewId(report.StartedUtc);
        }

        Directory.CreateDirectory(recentDir);
        File.WriteAllText(PathFor(recentDir, report.Id), JsonSerializer.Serialize(report, JsonOptions));

        lock (gate) {
            recent = Sorted(recent.Append(new StoredReport(report, false)));
            version++;
        }

        Prune();
    }

    /// <summary>Keeps a recent report for good. It no longer counts toward the recent ones.</summary>
    public bool Save(string id)
    {
        var entry = Recent.FirstOrDefault(r => r.Report.Id == id);
        if (entry is null) {
            return false;
        }

        Directory.CreateDirectory(savedDir);
        File.Move(PathFor(recentDir, id), PathFor(savedDir, id), overwrite: true);

        lock (gate) {
            recent = recent.Where(r => r.Report.Id != id).ToList();
            saved = Sorted(saved.Append(entry with { Saved = true }));
            version++;
        }

        return true;
    }

    /// <summary>Deletes a report, recent or saved.</summary>
    public bool Delete(string id)
    {
        StoredReport? entry;
        lock (gate) {
            entry = recent.Concat(saved).FirstOrDefault(r => r.Report.Id == id);
        }

        if (entry is null) {
            return false;
        }

        var path = PathFor(entry.Saved ? savedDir : recentDir, id);
        if (File.Exists(path)) {
            File.Delete(path);
        }

        lock (gate) {
            if (entry.Saved) {
                saved = saved.Where(r => r.Report.Id != id).ToList();
            }
            else {
                recent = recent.Where(r => r.Report.Id != id).ToList();
            }

            version++;
        }

        return true;
    }

    private void Publish(IReadOnlyList<StoredReport> newRecent, IReadOnlyList<StoredReport> newSaved)
    {
        lock (gate) {
            recent = newRecent;
            saved = newSaved;
            version++;
        }
    }

    private void Prune()
    {
        var current = Recent;
        if (current.Count <= RecentLimit) {
            return;
        }

        var old = current.Skip(RecentLimit).ToList();
        foreach (var entry in old) {
            try {
                var path = PathFor(recentDir, entry.Report.Id);
                if (File.Exists(path)) {
                    File.Delete(path);
                }
            }
            catch (Exception e) {
                onError?.Invoke($"Could not delete the old report {entry.Report.Id}", e);
            }
        }

        lock (gate) {
            recent = recent.Where(r => !old.Contains(r)).ToList();
            version++;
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

    private static string PathFor(string dir, string id)
    {
        // Ids come from file names or from NewId; never let one leave the folder.
        if (id.Length == 0 || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || id.Contains("..", StringComparison.Ordinal)) {
            throw new ArgumentException($"Not a report id: {id}", nameof(id));
        }

        return Path.Combine(dir, id + ".json");
    }
}
