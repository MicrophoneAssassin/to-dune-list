using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ToDuneList;

public sealed class ItemVM : INotifyPropertyChanged
{
    public ItemVM(string id) => Id = id;

    public string Id { get; }

    /// <summary>Subtask ids are "parentId~ownId", so they work with any server setup without new fields.</summary>
    public const char SubSeparator = '~';
    public string? ParentId => Id.IndexOf(SubSeparator) is var i and > 0 ? Id[..i] : null;

    /// <summary>Shown indented under its parent (false for a subtask whose parent is gone).</summary>
    private bool _isSub;
    public bool IsSub { get => _isSub; set => Set(ref _isSub, value); }

    /// <summary>"2/3 done" on a parent; empty when it has no subtasks.</summary>
    private string _progress = "";
    public string Progress { get => _progress; set { if (Set(ref _progress, value)) Raise(nameof(ByLine)); } }

    /// <summary>Left out of the compact pinned view.</summary>
    private bool _hidden;
    public bool Hidden { get => _hidden; set => Set(ref _hidden, value); }

    /// <summary>Being dragged to a new place in the list.</summary>
    private bool _dragging;
    public bool Dragging { get => _dragging; set => Set(ref _dragging, value); }

    private bool _addingSub;
    public bool AddingSub { get => _addingSub; set => Set(ref _addingSub, value); }

    private string _text = "";
    public string Text { get => _text; set => Set(ref _text, value); }

    private bool _done;
    public bool Done { get => _done; set { if (Set(ref _done, value)) Raise(nameof(ByLine)); } }

    private string _by = "";
    public string By { get => _by; set { if (Set(ref _by, value)) Raise(nameof(ByLine)); } }

    private string _doneBy = "";
    public string DoneBy { get => _doneBy; set { if (Set(ref _doneBy, value)) Raise(nameof(ByLine)); } }

    public double At { get; set; }

    private bool _editing;
    public bool Editing { get => _editing; set => Set(ref _editing, value); }

    public string ByLine => (Done
        ? $"done by {(string.IsNullOrWhiteSpace(DoneBy) ? "someone" : DoneBy)}"
        : $"added by {(string.IsNullOrWhiteSpace(By) ? "someone" : By)}")
        + (Progress.Length > 0 ? " · " + Progress : "");

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value)) return false;
        field = value;
        Raise(name!);
        return true;
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
