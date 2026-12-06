using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace ToDuneList;

/// <summary>
/// Talks to one list in a Firebase Realtime Database over its REST API:
/// a long-lived event stream for live changes, plain HTTP calls for writes.
/// The list is everything under ListUrl, e.g. https://x-default-rtdb.firebaseio.com/lists/abc123...
/// </summary>
public sealed class SyncClient : IListBackend
{
    public string LiveLabel => "Synced";

    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private readonly string _base;
    private readonly CancellationTokenSource _stop = new();
    private volatile CancellationTokenSource _kick = new();
    private JsonObject _tree = new();

    /// <summary>Raised (on a worker thread) with a private copy of the whole list after every change.</summary>
    public event Action<JsonObject>? Changed;
    public event Action<SyncState, string?>? StateChanged;

    public SyncClient(string listUrl) => _base = Normalize(listUrl);

    public static string Normalize(string url)
    {
        url = url.Trim().TrimEnd('/');
        if (url.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) url = url[..^5];
        return url;
    }

    /// <summary>True when the text looks like a list link this app can use.</summary>
    public static bool LooksValid(string url)
    {
        url = Normalize(url);
#if DEBUG
        // Debug builds may point at a local test server.
        if (Uri.TryCreate(url, UriKind.Absolute, out var dev) && dev.IsLoopback && dev.AbsolutePath.StartsWith("/lists/")) return true;
#endif
        return Uri.TryCreate(url, UriKind.Absolute, out var u)
            && u.Scheme == "https"
            && (u.Host.EndsWith(".firebaseio.com") || u.Host.EndsWith(".firebasedatabase.app"))
            && u.AbsolutePath.StartsWith("/lists/")
            && u.AbsolutePath.Length >= "/lists/".Length + 20;
    }

    public void Start() => _ = Task.Run(RunAsync);

    /// <summary>Close the stream and open a new one; Firebase starts every stream with the whole list.</summary>
    public void Resync()
    {
        _kick.Cancel();
    }

    private async Task RunAsync()
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!_stop.IsCancellationRequested)
        {
            using var cycle = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, _kick.Token);
            StateChanged?.Invoke(SyncState.Connecting, null);
            try
            {
                await StreamOnceAsync(cycle.Token);
                delay = TimeSpan.FromSeconds(1);
            }
            catch (Exception) when (_kick.IsCancellationRequested && !_stop.IsCancellationRequested)
            {
                // Resync asked for: reconnect at once.
            }
            catch (UnauthorizedAccessException ex)
            {
                StateChanged?.Invoke(SyncState.Denied, ex.Message);
                delay = TimeSpan.FromSeconds(30);
            }
            catch (Exception) when (!_stop.IsCancellationRequested)
            {
                StateChanged?.Invoke(SyncState.Offline, null);
            }
            if (!_kick.IsCancellationRequested)
            {
                try { await Task.Delay(delay, cycle.Token); }
                catch (OperationCanceledException) when (!_stop.IsCancellationRequested) { }
                catch (OperationCanceledException) { return; }
            }
            if (_kick.IsCancellationRequested) { _kick = new(); delay = TimeSpan.FromSeconds(1); continue; }
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
        }
    }

    private async Task StreamOnceAsync(CancellationToken token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, _base + ".json");
        req.Headers.Accept.ParseAdd("text/event-stream");
        using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(token);
        watchdog.CancelAfter(TimeSpan.FromSeconds(30));
        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, watchdog.Token);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new UnauthorizedAccessException("The database refused this list link. Check the link and the database rules.");
        res.EnsureSuccessStatusCode();

        using var stream = await res.Content.ReadAsStreamAsync(watchdog.Token);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        string? evt = null;
        while (true)
        {
            // Firebase sends keep-alive about every 30s; reconnect if the line goes quiet for 90s.
            watchdog.CancelAfter(TimeSpan.FromSeconds(90));
            var line = await reader.ReadLineAsync(watchdog.Token);
            if (line is null) throw new IOException("Stream closed");
            if (line.StartsWith("event:")) { evt = line[6..].Trim(); continue; }
            if (!line.StartsWith("data:")) continue;
            var payload = line[5..].Trim();
            switch (evt)
            {
                case "put":
                case "patch":
                    Apply(evt, payload);
                    StateChanged?.Invoke(SyncState.Live, null);
                    break;
                case "cancel":
                case "auth_revoked":
                    throw new UnauthorizedAccessException("The database stopped sharing this list. Check the database rules.");
            }
        }
    }

    private void Apply(string evt, string payload)
    {
        var msg = JsonNode.Parse(payload)?.AsObject();
        if (msg is null) return;
        var path = msg["path"]?.GetValue<string>() ?? "/";
        var data = msg["data"];
        lock (_tree)
        {
            if (evt == "put") SetAt(path, data?.DeepClone());
            else if (data is JsonObject patch)
                foreach (var kv in patch)
                    SetAt(path.TrimEnd('/') + "/" + kv.Key, kv.Value?.DeepClone());
        }
        JsonObject copy;
        lock (_tree) copy = (JsonObject)_tree.DeepClone();
        Changed?.Invoke(copy);
    }

    private void SetAt(string path, JsonNode? value)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            _tree = value as JsonObject ?? new JsonObject();
            return;
        }
        JsonObject node = _tree;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (node[parts[i]] is not JsonObject child)
            {
                if (value is null) return; // deleting under something that isn't there
                child = new JsonObject();
                node[parts[i]] = child;
            }
            node = child;
        }
        if (value is null) node.Remove(parts[^1]);
        else node[parts[^1]] = value;
    }

    // ---- writes ----

    public static string NewId()
    {
        // Time-ordered id so new items sort after old ones even before 'at' arrives.
        return DateTime.UtcNow.Ticks.ToString("x") + Convert.ToHexString(Guid.NewGuid().ToByteArray(), 0, 4).ToLowerInvariant();
    }

    public async Task<JsonNode?> GetAsync(string path)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var res = await Http.GetAsync($"{_base}/{path}.json", cts.Token);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new UnauthorizedAccessException("The database refused this list link. Check the link and the database rules.");
        res.EnsureSuccessStatusCode();
        return JsonNode.Parse(await res.Content.ReadAsStringAsync(cts.Token));
    }

    public Task PutAsync(string path, JsonNode value) => SendAsync(HttpMethod.Put, path, value);
    public Task PatchAsync(string path, JsonNode value) => SendAsync(HttpMethod.Patch, path, value);
    public Task DeleteAsync(string path) => SendAsync(HttpMethod.Delete, path, null);

    private async Task SendAsync(HttpMethod method, string path, JsonNode? body)
    {
        using var req = new HttpRequestMessage(method, $"{_base}/{path}.json?print=silent");
        if (body is not null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var res = await Http.SendAsync(req, cts.Token);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new UnauthorizedAccessException("The database refused that change.");
        res.EnsureSuccessStatusCode();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
