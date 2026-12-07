using System;
using System.IO;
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

    public void Add(FightReport report) => Enqueue("save the fight's report", () => Store.Add(report));

    public void Save(string id) => Enqueue("keep the report", () => Store.Save(id));

    public void Delete(string id) => Enqueue("delete the report", () => Store.Delete(id));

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
