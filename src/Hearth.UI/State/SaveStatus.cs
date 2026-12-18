namespace Hearth.UI.State;

/// <summary>
/// "Saving…", "Saved" or a problem, shown in the top bar while pages save themselves (<see cref="Components.AutoSave"/>).
/// One per window, shared by every page and card in it.
/// </summary>
public sealed class SaveStatus
{
    public enum Phase { Idle, Saving, Saved, Failed }

    private int _generation;

    public Phase Now { get; private set; }
    public string? Problem { get; private set; }
    /// <summary>Tries the save that failed again.</summary>
    public Func<Task>? Retry { get; private set; }

    public event Action? Changed;

    public void Saving()
    {
        _generation++;
        Set(Phase.Saving, null, null);
    }

    public void Saved()
    {
        var generation = ++_generation;
        Set(Phase.Saved, null, null);
        // "Saved" fades after a moment, unless something else happened since.
        _ = Task.Delay(2500).ContinueWith(_ => { if (generation == _generation) Set(Phase.Idle, null, null); }, TaskScheduler.Default);
    }

    public void Failed(string problem, Func<Task> retry)
    {
        _generation++;
        Set(Phase.Failed, problem, retry);
    }

    public void Clear()
    {
        _generation++;
        Set(Phase.Idle, null, null);
    }

    private void Set(Phase phase, string? problem, Func<Task>? retry)
    {
        Now = phase;
        Problem = problem;
        Retry = retry;
        try { Changed?.Invoke(); } catch { /* a listener's problem */ }
    }
}
