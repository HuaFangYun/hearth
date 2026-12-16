using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Hearth.Core.Llm;
using Hearth.Core.Models;

namespace Hearth.Core.Services;

/// <summary>
/// Downloads models into Ollama from inside Hearth (Ollama's /api/pull), with progress. Ollama itself fetches the model
/// from its library. A download keeps going when the page that started it closes; one per model per server at a time.
/// </summary>
public sealed partial class ModelDownloads(IHttpClientFactory http)
{
    public sealed class Download
    {
        public required string Model { get; init; }
        public required string Server { get; init; }
        /// <summary>What Ollama is doing, in plain words ("Downloading", "Checking"…).</summary>
        public string Status { get; set; } = "Starting";
        public long Completed { get; set; }
        public long Total { get; set; }
        public string? Error { get; set; }
        public bool Finished { get; set; }
        public bool Succeeded => Finished && Error is null;
        internal CancellationTokenSource Cts { get; } = new();
        public double? Share => Total > 0 ? Math.Clamp((double)Completed / Total, 0, 1) : null;
    }

    /// <summary>Good first models, with their rough download size (default tag; ollama.com has the exact one).</summary>
    public static readonly (string Model, string Size, string About)[] Suggestions =
    [
        ("llama3.2", "~2 GB", "Small and quick. A good first model."),
        ("gemma3", "~3 GB", "Understands images too."),
        ("qwen3", "~5 GB", "Strong at tools and reasoning. Needs about 8 GB of memory."),
        ("nomic-embed-text", "~270 MB", "For searching your documents by meaning."),
    ];

    private readonly ConcurrentDictionary<string, Download> _downloads = new();

    /// <summary>Raised as downloads progress (a few times a second at most) and when they finish.</summary>
    public event Action? Changed;

    public IReadOnlyList<Download> For(ProviderProfile server) =>
        _downloads.Values.Where(d => d.Server == Key(server)).OrderBy(d => d.Model).ToList();

    /// <summary>Starts downloading <paramref name="model"/> on <paramref name="server"/>. Returns a problem to show, or null.</summary>
    public string? Start(ProviderProfile server, string model)
    {
        model = model.Trim();
        if (server.Kind != ProviderKind.Ollama) return "Downloading models works with Ollama servers.";
        if (!ValidName().IsMatch(model)) return "Type a model name from ollama.com/library, like llama3.2 or qwen3:4b.";
        var key = Key(server) + "|" + model.ToLowerInvariant();
        if (_downloads.TryGetValue(key, out var running) && !running.Finished) return null; // already downloading
        var d = new Download { Model = model, Server = Key(server) };
        _downloads[key] = d;
        _ = Task.Run(() => RunAsync(server, d));
        Changed?.Invoke();
        return null;
    }

    public void Cancel(Download d) => d.Cts.Cancel();

    /// <summary>Clears finished downloads from the list.</summary>
    public void ClearFinished(ProviderProfile server)
    {
        foreach (var (key, d) in _downloads)
            if (d.Finished && d.Server == Key(server)) _downloads.TryRemove(key, out _);
        Changed?.Invoke();
    }

    private async Task RunAsync(ProviderProfile server, Download d)
    {
        var lastRaise = DateTime.MinValue;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, server.BaseUrl.TrimEnd('/') + "/api/pull")
            {
                Content = new StringContent(new JsonObject { ["model"] = d.Model, ["name"] = d.Model, ["stream"] = true }.ToJsonString(),
                    Encoding.UTF8, "application/json"),
            };
            if (!string.IsNullOrWhiteSpace(server.ApiKey)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", server.ApiKey);
            using var res = await http.CreateClient(LlmClientFactory.HttpClientName)
                .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, d.Cts.Token);
            if (!res.IsSuccessStatusCode)
            {
                d.Error = ErrorFrom(await res.Content.ReadAsStringAsync(d.Cts.Token)) ?? $"The server said {(int)res.StatusCode} {res.ReasonPhrase}.";
                return;
            }
            using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(d.Cts.Token));
            string? sawStatus = null;
            while (await reader.ReadLineAsync(d.Cts.Token) is { } line)
            {
                if (line.Trim().Length == 0) continue;
                JsonObject? msg;
                try { msg = JsonNode.Parse(line) as JsonObject; } catch { continue; }
                if (msg is null) continue;
                if (msg["error"]?.ToString() is { Length: > 0 } error) { d.Error = Friendly(error); return; }
                sawStatus = msg["status"]?.ToString() ?? sawStatus;
                d.Status = Plain(sawStatus);
                if (msg["total"]?.GetValue<long>() is > 0 and var total)
                {
                    d.Total = total;
                    d.Completed = msg["completed"]?.GetValue<long>() ?? 0;
                }
                if (DateTime.UtcNow - lastRaise > TimeSpan.FromMilliseconds(250))
                {
                    lastRaise = DateTime.UtcNow;
                    Changed?.Invoke();
                }
            }
            if (sawStatus != "success") d.Error = "The download stopped before it finished. Try again.";
            else d.Status = "Done";
        }
        catch (OperationCanceledException) { d.Error = "Cancelled."; }
        catch (HttpRequestException ex) { d.Error = $"Couldn't reach Ollama at {server.BaseUrl}: {ex.Message}"; }
        catch (Exception ex) { d.Error = ex.Message; }
        finally
        {
            d.Finished = true;
            d.Cts.Dispose();
            Changed?.Invoke();
        }
    }

    private static string Key(ProviderProfile server) => server.BaseUrl.TrimEnd('/').ToLowerInvariant();

    private static string Plain(string? status) => status switch
    {
        null or "" => "Starting",
        "pulling manifest" => "Starting",
        "success" => "Done",
        "writing manifest" or "removing any unused layers" => "Finishing",
        _ when status.StartsWith("verifying") => "Checking the download",
        _ when status.StartsWith("pulling") || status.StartsWith("downloading") => "Downloading",
        _ => status,
    };

    private static string Friendly(string error) =>
        error.Contains("file does not exist", StringComparison.OrdinalIgnoreCase) || error.Contains("not found", StringComparison.OrdinalIgnoreCase)
            ? "Ollama has no model by that name. Check the spelling on ollama.com/library."
            : error;

    private static string? ErrorFrom(string body)
    {
        try { return JsonNode.Parse(body)?["error"]?.ToString() is { Length: > 0 } e ? Friendly(e) : null; }
        catch { return body.Length is > 0 and < 300 ? body : null; }
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-/]*(:[A-Za-z0-9._\-]+)?$")]
    private static partial Regex ValidName();
}
