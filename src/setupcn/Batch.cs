namespace Com0com.Cli;

/// <summary>Progress lines and Ctrl+C for long batches (rm, loopback add/rm, serial remove).</summary>
internal static partial class Program
{
    /// <summary>
    /// Runs <paramref name="run"/> with Ctrl+C asking it to stop after the current entry (what is done by then
    /// stays done); a second Ctrl+C ends the program as usual.
    /// </summary>
    private static T StoppableBatch<T>(ConsoleUi ui, int count, Func<CancellationToken, T> run)
    {
        using var cts = new CancellationTokenSource();
        ConsoleCancelEventHandler onCtrlC = (_, e) =>
        {
            if (cts.IsCancellationRequested) return;
            e.Cancel = true;
            cts.Cancel();
            ui.Print("Stopping after the current entry…");
        };
        Console.CancelKeyPress += onCtrlC;
        if (count > 1) ui.Print("Press Ctrl+C to stop; what is done by then stays done.");
        try
        {
            return run(cts.Token);
        }
        finally
        {
            Console.CancelKeyPress -= onCtrlC;
        }
    }

    private static readonly string[] EntrySteps = ["Adding ", "Removing ", "Numbering ", "Releasing COM"];

    /// <summary>Prints "[3/10] Removing pair 5" for entry steps and other steps (waiting, ...) without a number.</summary>
    private static Action<int, int, string> PrintProgress(ConsoleUi ui) => (done, total, step) =>
    {
        if (step is "Done" or "Cancelled" or "Checking") return;
        if (EntrySteps.Any(p => step.StartsWith(p, StringComparison.Ordinal)))
            ui.Print($"[{Math.Min(done + 1, total)}/{total}] {step}");
        else
            ui.Print(step + "…");
    };
}
