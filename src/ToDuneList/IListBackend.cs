using System;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace ToDuneList;

public enum SyncState { Connecting, Live, Offline, Denied }

/// <summary>
/// Where a list lives: a file on this PC, a Google Sheet or Firebase. The list is a small JSON tree:
/// { "items": { id: { text, done, by, at, doneBy?, doneAt? } }, "notes": { text, by, at } }
/// </summary>
public interface IListBackend : IDisposable
{
    /// <summary>Raised (on a worker thread) with a private copy of the whole list after every change.</summary>
    event Action<JsonObject>? Changed;
    event Action<SyncState, string?>? StateChanged;

    /// <summary>Short words for the status line once synced, e.g. "Synced".</summary>
    string LiveLabel { get; }

    void Start();
    /// <summary>Drop what's cached and fetch the whole list again now.</summary>
    void Resync();
    /// <summary>Reads one value straight from the server (null if it isn't there).</summary>
    Task<JsonNode?> GetAsync(string path);
    Task PutAsync(string path, JsonNode value);
    Task PatchAsync(string path, JsonNode value);
    Task DeleteAsync(string path);
}

public static class ListBackends
{
    public static string Normalize(string url)
    {
        url = url.Trim();
        if (LocalBackend.IsLocal(url)) return LocalBackend.Link;
        return SheetBackend.IsSheetUrl(url) ? SheetBackend.Normalize(url) : SyncClient.Normalize(url);
    }

    public static bool LooksValid(string url) => LocalBackend.IsLocal(url) || SheetBackend.LooksValid(url) || SyncClient.LooksValid(url);

    public static IListBackend Create(string url) =>
        LocalBackend.IsLocal(url) ? new LocalBackend() :
        SheetBackend.IsSheetUrl(url) ? new SheetBackend(url) : new SyncClient(url);
}
