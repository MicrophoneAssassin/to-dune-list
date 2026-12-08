using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace ToDuneList;

/// <summary>
/// A list kept in a file on this PC (list.json next to the settings). No account, no internet;
/// only this computer sees it. Every change is saved to the file straight away.
/// </summary>
public sealed class LocalBackend : IListBackend
{
    /// <summary>The list link that means "the file on this PC".</summary>
    public const string Link = "local";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private readonly object _gate = new();
    private JsonObject _tree = new();

    public event Action<JsonObject>? Changed;
    public event Action<SyncState, string?>? StateChanged;
    public string LiveLabel => "Saved on this PC";

    public static string FilePath => Path.Combine(AppSettings.Folder, "list.json");

    public static bool IsLocal(string? url) => string.Equals(url?.Trim(), Link, StringComparison.OrdinalIgnoreCase);

    public void Start() => Task.Run(Load);

    /// <summary>Read the file again, e.g. after editing it by hand or restoring a backup.</summary>
    public void Resync() => Task.Run(Load);

    private void Load()
    {
        JsonObject tree;
        try
        {
            tree = File.Exists(FilePath) ? JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject ?? new JsonObject() : new JsonObject();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Don't overwrite a file we couldn't read: the user may want to fix it by hand.
            StateChanged?.Invoke(SyncState.Denied, $"Couldn't read {FilePath}. Fix or delete it, then click Resync.");
            return;
        }
        JsonObject copy;
        lock (_gate) { _tree = tree; copy = (JsonObject)tree.DeepClone(); }
        Changed?.Invoke(copy);
        StateChanged?.Invoke(SyncState.Live, null);
    }

    public Task<JsonNode?> GetAsync(string path)
    {
        lock (_gate)
        {
            JsonNode? node = _tree;
            foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries)) node = node?[part];
            return Task.FromResult(node?.DeepClone());
        }
    }

    public Task PutAsync(string path, JsonNode value) => Write("put", path, value);
    public Task PatchAsync(string path, JsonNode value) => Write("patch", path, value);
    public Task DeleteAsync(string path) => Write("delete", path, null);

    private Task Write(string op, string path, JsonNode? value)
    {
        JsonObject copy;
        string json;
        lock (_gate)
        {
            SheetBackend.ApplyLocal(_tree, op, path, value?.DeepClone());
            copy = (JsonObject)_tree.DeepClone();
            json = _tree.ToJsonString(Indented);
            // Save inside the lock so two quick changes can't land in the file out of order.
            try
            {
                Directory.CreateDirectory(AppSettings.Folder);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, FilePath, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Changed?.Invoke(copy);
                return Task.FromException(new IOException($"Couldn't save {FilePath}: {ex.Message}", ex));
            }
        }
        Changed?.Invoke(copy);
        return Task.CompletedTask;
    }

    public void Dispose() { }
}
