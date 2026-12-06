using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ToDuneList;

public sealed class ItemVM : INotifyPropertyChanged
{
    public ItemVM(string id) => Id = id;

    public string Id { get; }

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

    public string ByLine => Done
        ? $"done by {(string.IsNullOrWhiteSpace(DoneBy) ? "someone" : DoneBy)}"
        : $"added by {(string.IsNullOrWhiteSpace(By) ? "someone" : By)}";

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
