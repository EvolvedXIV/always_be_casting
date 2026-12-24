using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AlwaysBeCasting.Analysis;

namespace AlwaysBeCasting.Reports;

/// <summary>The report store, with its file work done in order on a background task, off the game's thread.</summary>
internal sealed class ReportService
{
    private readonly object gate = new();
    private Task queue = Task.CompletedTask;

    public ReportService(string configDirectory)
    {
        Store = new ReportStore(
            Path.Combine(configDirectory, "reports"),
            (message, e) => Service.Log.Warning(e, message));
        Enqueue("load the reports", Store.Load);
    }

    /// <summary>Read from any thread; change through this service.</summary>
    public ReportStore Store { get; }

    /// <summary>
    /// The last fight in a kind of duty with no Report tick: not in the list nor on the disk, but there for the overlay's
    /// Report button until the next one.
    /// </summary>
    public FightReport? Unkept { get; set; }

    public void Add(FightReport report) => Enqueue("save the fight's report", () => Store.Add(report));

    public void SaveRun(string runKey) => Enqueue("keep the duty's reports", () => Store.SaveRun(runKey));

    /// <summary>Keeps the <see cref="Unkept"/> fight for good after all; once, however often its button is clicked.</summary>
    public void SaveUnkept(FightReport report) => Enqueue("save the fight's report", () => {
        if (Store.Saved.All(r => r.Report.Id != report.Id)) {
            Store.Add(report, keep: true);
        }
    });

    public void Delete(string id) => Enqueue("delete the report", () => Store.Delete(id));

    public void DeleteRun(string runKey) => Enqueue("delete the duty's reports", () => Store.DeleteRun(runKey));

    /// <summary>A fight's debug log, read after the file work already asked for.</summary>
    public Task<List<string>?> ReadLog(string id)
    {
        var read = new TaskCompletionSource<List<string>?>();
        Enqueue("read the debug log", () => {
            try {
                read.SetResult(Store.ReadLog(id));
            }
            catch (Exception e) {
                read.SetException(e);
                throw;
            }
        });
        return read.Task;
    }

    /// <summary>Waits for pending file work (on unload).</summary>
    public void Flush(TimeSpan timeout)
    {
        Task pending;
        lock (gate) {
            pending = queue;
        }

        try {
            pending.Wait(timeout);
        }
        catch (Exception e) {
            Service.Log.Warning(e, "Report file work did not finish");
        }
    }

    private void Enqueue(string what, Action work)
    {
        lock (gate) {
            queue = queue.ContinueWith(_ => {
                try {
                    work();
                }
                catch (Exception e) {
                    Service.Log.Error(e, $"Could not {what}");
                }
            }, TaskScheduler.Default);
        }
    }
}
