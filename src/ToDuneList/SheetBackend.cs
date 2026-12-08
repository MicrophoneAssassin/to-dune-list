using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace ToDuneList;

/// <summary>
/// A list kept in a Google Sheet, through the Apps Script web app in google-sheet/Code.gs.
/// Sheets can't push changes, so this checks every few seconds; your own changes show at once.
/// </summary>
public sealed class SheetBackend : IListBackend
{
    // Apps Script answers with a redirect to googleusercontent.com; following it (as a GET) returns the result.
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(4);

    private readonly string _url;
    private readonly CancellationTokenSource _stop = new();
    private volatile CancellationTokenSource _kick = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly object _gate = new();
    private JsonObject _tree = new();
    private string _published = "";
    private int _pendingWrites;
    private int _writeGeneration;

    public event Action<JsonObject>? Changed;
    public event Action<SyncState, string?>? StateChanged;
    public string LiveLabel => "Synced via Sheet";

    public SheetBackend(string url) => _url = Normalize(url);

    public static bool IsSheetUrl(string url) =>
        Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) && u.Host.Equals("script.google.com", StringComparison.OrdinalIgnoreCase)
#if DEBUG
        || (Uri.TryCreate(url.Trim(), UriKind.Absolute, out var d) && d.IsLoopback && d.AbsolutePath.EndsWith("/exec"))
#endif
        ;

    public static string Normalize(string url)
    {
        url = url.Trim();
        int q = url.IndexOfAny(new[] { '?', '#' });
        if (q >= 0) url = url[..q];
        return url.TrimEnd('/');
    }

    /// <summary>A deployed web app link: https://script.google.com/macros/s/&lt;id&gt;/exec (or /a/macros/&lt;domain&gt;/s/...).</summary>
    public static bool LooksValid(string url)
    {
        if (!IsSheetUrl(url)) return false;
        var u = new Uri(Normalize(url));
        if (u.IsLoopback) return true; // debug builds only, see IsSheetUrl
        var path = u.AbsolutePath;
        return u.Scheme == "https" && path.EndsWith("/exec") && path.Contains("/macros/") && path.Contains("/s/");
    }

    public void Start() => _ = Task.Run(PollLoopAsync);

    /// <summary>Check the Sheet now instead of waiting for the next poll, and redraw even if nothing changed.</summary>
    public void Resync()
    {
        lock (_gate) _published = "";
        _kick.Cancel();
    }

    private async Task PollLoopAsync()
    {
        StateChanged?.Invoke(SyncState.Connecting, null);
        while (!_stop.IsCancellationRequested)
        {
            int generation = Volatile.Read(ref _writeGeneration);
            try
            {
                var tree = await FetchAsync(HttpMethod.Get, null);
                // Skip a read that raced with one of our writes; the write's own answer is newer.
                if (Volatile.Read(ref _pendingWrites) == 0 && generation == Volatile.Read(ref _writeGeneration))
                    Publish(tree);
                StateChanged?.Invoke(SyncState.Live, null);
            }
            catch (UnauthorizedAccessException ex) { StateChanged?.Invoke(SyncState.Denied, ex.Message); }
            catch (Exception) when (!_stop.IsCancellationRequested) { StateChanged?.Invoke(SyncState.Offline, null); }
            if (!_kick.IsCancellationRequested)
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, _kick.Token);
                try { await Task.Delay(PollEvery, wait.Token); }
                catch (OperationCanceledException) when (!_stop.IsCancellationRequested) { }
                catch (OperationCanceledException) { return; }
            }
            if (_kick.IsCancellationRequested) { _kick = new(); }
        }
    }

    private async Task<JsonObject> FetchAsync(HttpMethod method, string? body)
    {
        using var req = new HttpRequestMessage(method, method == HttpMethod.Get ? _url + "?action=get" : _url);
        if (body != null) req.Content = new StringContent(body, Encoding.UTF8, "text/plain");
        using var res = await Http.SendAsync(req, _stop.Token);
        var text = await res.Content.ReadAsStringAsync(_stop.Token);
        JsonObject? reply = null;
        try { reply = JsonNode.Parse(text) as JsonObject; } catch (JsonException) { }
        if (reply is null)
            // A Google sign-in or error page instead of JSON: the web app isn't open to "Anyone", or the link is wrong.
            throw new UnauthorizedAccessException("Couldn't open the Google Sheet. Check the link, and that the web app's access is set to Anyone.");
        if (reply["ok"]?.GetValue<bool>() != true)
            throw new InvalidOperationException(reply["error"]?.ToString() ?? "The Google Sheet script reported an error.");
        return reply["tree"] as JsonObject ?? new JsonObject();
    }

    private void Publish(JsonObject tree)
    {
        JsonObject copy;
        lock (_gate)
        {
            var json = tree.ToJsonString();
            if (json == _published) return;
            _published = json;
            _tree = (JsonObject)tree.DeepClone();
            copy = (JsonObject)tree.DeepClone();
        }
        Changed?.Invoke(copy);
    }

    // ---- writes: shown locally at once, then sent; the script's answer replaces the local guess ----

    public async Task<JsonNode?> GetAsync(string path)
    {
        JsonNode? node = await FetchAsync(HttpMethod.Get, null);
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries)) node = node?[part];
        return node?.DeepClone();
    }

    public Task PutAsync(string path, JsonNode value) => SendAsync("put", path, value);
    public Task PatchAsync(string path, JsonNode value) => SendAsync("patch", path, value);
    public Task DeleteAsync(string path) => SendAsync("delete", path, null);

    private async Task SendAsync(string op, string path, JsonNode? value)
    {
        Interlocked.Increment(ref _pendingWrites);
        try
        {
            JsonObject local;
            lock (_gate) { local = (JsonObject)_tree.DeepClone(); }
            ApplyLocal(local, op, path, value?.DeepClone());
            Publish(local);

            var body = new JsonObject
            {
                ["ops"] = new JsonArray(new JsonObject { ["op"] = op, ["path"] = path, ["value"] = value?.DeepClone() }),
            }.ToJsonString();

            await _writeLock.WaitAsync(_stop.Token);
            try
            {
                // Every op names its target (put/patch/delete by id), so sending it again after a network blip is safe.
                JsonObject tree;
                for (int attempt = 1; ; attempt++)
                {
                    try { tree = await FetchAsync(HttpMethod.Post, body); break; }
                    catch (Exception ex) when (attempt < 3 && !_stop.IsCancellationRequested
                                               && (ex is HttpRequestException || ex is TaskCanceledException))
                    {
                        await Task.Delay(TimeSpan.FromSeconds(attempt), _stop.Token);
                    }
                }
                if (Volatile.Read(ref _pendingWrites) == 1) Publish(tree);
            }
            finally { _writeLock.Release(); }
        }
        finally
        {
            Interlocked.Increment(ref _writeGeneration);
            Interlocked.Decrement(ref _pendingWrites);
        }
    }

    internal static void ApplyLocal(JsonObject tree, string op, string path, JsonNode? value)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;
        JsonObject parent = tree;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (parent[parts[i]] is not JsonObject child) { child = new JsonObject(); parent[parts[i]] = child; }
            parent = child;
        }
        var key = parts[^1];
        switch (op)
        {
            case "delete": parent.Remove(key); break;
            case "put": if (value is null) parent.Remove(key); else parent[key] = value; break;
            case "patch":
                var cur = parent[key] as JsonObject ?? new JsonObject();
                if (value is JsonObject patch)
                    foreach (var kv in new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, JsonNode?>>(patch))
                        if (kv.Value is null) cur.Remove(kv.Key); else cur[kv.Key] = kv.Value.DeepClone();
                parent[key] = cur;
                break;
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
