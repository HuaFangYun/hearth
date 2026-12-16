using Hearth.Core.Models;

namespace Hearth.Core.Services.Workflows;

/// <summary>
/// Workflows (workflows.json) and each one's recent runs (workflow-runs/{id}.json, newest first). Runs in progress
/// live in memory too, so the Workflows page can show them step by step.
/// </summary>
public sealed class WorkflowStore(IAppPaths paths)
{
    /// <summary>Runs kept per workflow; older ones (and their behind-the-scenes chats) are removed.</summary>
    public const int MaxRuns = 50;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly SemaphoreSlim _runsLock = new(1, 1);
    private List<Workflow>? _cache;
    private readonly Dictionary<string, List<WorkflowRun>> _runs = [];

    private string FilePath => Path.Combine(paths.DataDirectory, "workflows.json");
    private string RunsFile(string workflowId) => Path.Combine(paths.DataDirectory, "workflow-runs", Path.GetFileName(workflowId) + ".json");

    /// <summary>A workflow was added, changed or removed.</summary>
    public event Action? Changed;
    /// <summary>A run started, moved on a step, or ended.</summary>
    public event Action<WorkflowRun>? RunChanged;

    public async Task<List<Workflow>> ListAsync()
    {
        await _lock.WaitAsync();
        try { return (await LoadAsync()).ToList(); }
        finally { _lock.Release(); }
    }

    public async Task<Workflow?> GetAsync(string id) => (await ListAsync()).FirstOrDefault(w => w.Id == id);

    /// <summary>The workflow that a trigger (by its id) starts.</summary>
    public async Task<Workflow?> FindByTriggerAsync(string triggerId) =>
        (await ListAsync()).FirstOrDefault(w => w.Trigger?.Id == triggerId);

    public async Task SaveAsync(Workflow workflow)
    {
        await _lock.WaitAsync();
        try
        {
            var list = await LoadAsync();
            var i = list.FindIndex(w => w.Id == workflow.Id);
            if (i < 0 && list.Count >= Workflow.MaxWorkflows) throw new InvalidOperationException($"You can have up to {Workflow.MaxWorkflows} workflows.");
            // A copy edited on the page doesn't know when its trigger last fired: keep that, so a schedule doesn't fire twice.
            if (i >= 0 && workflow.Trigger is { } t && list[i].Trigger is { } old && old.Id == t.Id && old.LastRun > t.LastRun)
                t.LastRun = old.LastRun;
            Normalize(workflow);
            workflow.Updated = DateTimeOffset.Now;
            if (i >= 0) list[i] = workflow; else list.Add(workflow);
            await Json.WriteAtomicAsync(FilePath, list);
        }
        finally { _lock.Release(); }
        Changed?.Invoke();
    }

    public async Task DeleteAsync(string id)
    {
        await _lock.WaitAsync();
        try
        {
            var list = await LoadAsync();
            list.RemoveAll(w => w.Id == id);
            await Json.WriteAtomicAsync(FilePath, list);
        }
        finally { _lock.Release(); }
        await _runsLock.WaitAsync();
        try
        {
            _runs.Remove(id);
            if (File.Exists(RunsFile(id))) File.Delete(RunsFile(id));
        }
        finally { _runsLock.Release(); }
        Changed?.Invoke();
    }

    /// <summary>Records that the trigger fired, without clobbering edits to the rest of the workflow.</summary>
    public async Task MarkTriggeredAsync(string workflowId, DateTimeOffset when)
    {
        await _lock.WaitAsync();
        try
        {
            var w = (await LoadAsync()).FirstOrDefault(x => x.Id == workflowId);
            if (w?.Trigger is null) return;
            w.Trigger.LastRun = when;
            await Json.WriteAtomicAsync(FilePath, _cache);
        }
        finally { _lock.Release(); }
    }

    /// <summary>The trigger runs as a routine of its own: it carries the workflow's name and on/off.</summary>
    private static void Normalize(Workflow w)
    {
        w.Name = w.Name.Trim();
        foreach (var s in w.Steps) s.Name = s.Name.Trim();
        if (w.Trigger is { } t)
        {
            t.Name = w.Name;
            t.Prompt = "workflow"; // routines skip an empty prompt; a workflow's steps are its prompt
            t.Enabled = w.Enabled;
            t.NotifyChannels = false;
            t.Conversational = false;
            t.QuietWhenNothingNew = false;
            t.ApprovalWaitHours = 0;
            t.HandOffBotId = null;
        }
    }

    private async Task<List<Workflow>> LoadAsync() => _cache ??= await Json.ReadAsync<List<Workflow>>(FilePath) ?? [];

    // ------------------------------------------------------------------ runs

    /// <summary>Its runs, newest first.</summary>
    public async Task<IReadOnlyList<WorkflowRun>> RunsAsync(string workflowId)
    {
        await _runsLock.WaitAsync();
        try { return (await LoadRunsAsync(workflowId)).ToList(); }
        finally { _runsLock.Release(); }
    }

    public async Task<WorkflowRun?> GetRunAsync(string workflowId, string runId) =>
        (await RunsAsync(workflowId)).FirstOrDefault(r => r.Id == runId);

    /// <summary>Adds or updates a run. Returns runs dropped to keep the last <see cref="MaxRuns"/>.</summary>
    public async Task<IReadOnlyList<WorkflowRun>> SaveRunAsync(WorkflowRun run)
    {
        // A run that ends after its workflow was deleted has nowhere to go.
        if (await GetAsync(run.WorkflowId) is null) return [];
        List<WorkflowRun> dropped;
        await _runsLock.WaitAsync();
        try
        {
            var list = await LoadRunsAsync(run.WorkflowId);
            var i = list.FindIndex(r => r.Id == run.Id);
            if (i >= 0) list[i] = run; else list.Insert(0, run);
            // Never drop a run that's still going.
            dropped = list.Skip(MaxRuns).Where(r => !r.Active).ToList();
            foreach (var d in dropped) list.Remove(d);
            await Json.WriteAtomicAsync(RunsFile(run.WorkflowId), list);
        }
        finally { _runsLock.Release(); }
        RunChanged?.Invoke(run);
        return dropped;
    }

    private async Task<List<WorkflowRun>> LoadRunsAsync(string workflowId)
    {
        if (_runs.TryGetValue(workflowId, out var cached)) return cached;
        var list = await Json.ReadAsync<List<WorkflowRun>>(RunsFile(workflowId)) ?? [];
        // Read for the first time since Hearth started: anything still marked as going was cut off by a restart.
        var changed = false;
        foreach (var r in list.Where(r => r.Active))
        {
            r.Status = WorkflowRunStatus.Stopped;
            r.Ended ??= DateTimeOffset.Now;
            r.Summary = "Hearth closed while this was running. Retry from the step it stopped at.";
            foreach (var s in r.Steps.Where(s => s.Status is StepRunStatus.Running or StepRunStatus.Waiting))
            {
                s.Status = StepRunStatus.Failed;
                s.Error = "Hearth closed while this step was running.";
                s.Ended ??= r.Ended;
            }
            changed = true;
        }
        if (changed) await Json.WriteAtomicAsync(RunsFile(workflowId), list);
        _runs[workflowId] = list;
        return list;
    }
}
