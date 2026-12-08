using CommunityToolkit.Mvvm.ComponentModel;
using Il2CppDumper.Live;

namespace Il2CppDumper.App;

/// <summary>One row of the live editor: a field, a struct field or a collection element of a live object.</summary>
public partial class LiveValueViewModel : ObservableObject
{
    private readonly LiveEditorViewModel owner;
    private string text;

    internal LiveValueViewModel(LiveEditorViewModel owner, LiveValue value, int depth, LiveValueViewModel? parent, int? saveKey)
    {
        this.owner = owner;
        Value = value;
        Depth = depth;
        Parent = parent;
        text = value.Text;
        Label = saveKey is { } k ? $"({k}) {value.Field.Name}" : value.Field.Name;
    }

    public LiveValue Value { get; }
    public int Depth { get; }
    public LiveValueViewModel? Parent { get; }
    public string Label { get; }
    public string TypeText => Value.Field.Type.Display;
    public bool IsReadOnly => Value.ReadOnly != null;
    public string? ReadOnlyReason => Value.ReadOnly;
    public bool CanClear => Value.Field.Type.Kind == LiveKind.Nullable && Value.ReadOnly == null;
    public bool CanOpen => Value.Reference is > 0 && Value.Field.Type.Kind is LiveKind.Reference;
    public bool HasChildren => Value.Children is { Count: > 0 };
    public IReadOnlyList<string>? Choices => Value.ReadOnly == null && Value.Field.Type.Kind == LiveKind.Enum ? Value.Field.Type.Enum.Members.Select(m => m.Name).ToList() : null;

    /// <summary>True while the user types in the row (the 2-second refresh leaves it alone).</summary>
    public bool IsEditing { get; set; }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>Setting it writes to the game; a refused value leaves the shown value and sets <see cref="Error"/>.</summary>
    public string ValueText
    {
        get => text;
        set
        {
            if (value == text)
            {
                Error = null;
                OnPropertyChanged();
                return;
            }
            Error = owner.Write(this, value);
            Refresh();
        }
    }

    public bool IsFrozen
    {
        get => owner.IsFrozen(this);
        set
        {
            Error = value ? owner.Freeze(this, text) : owner.Unfreeze(this);
            OnPropertyChanged();
        }
    }

    public bool IsExpanded
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                OnPropertyChanged();
                owner.UpdateRows(this);
            }
        }
    }

    public IEnumerable<LiveValueViewModel> Children
        => IsExpanded && Value.Children != null ? childRows ??= Value.Children.Select(c => new LiveValueViewModel(owner, c, Depth + 1, this, null)).ToList() : [];

    private List<LiveValueViewModel>? childRows;

    public void Clear()
    {
        Error = owner.Clear(this);
        Refresh();
    }

    public Task OpenAsync() => owner.OpenReferenceAsync(this);

    /// <summary>Re-reads the shown value from the game.</summary>
    internal void Refresh()
    {
        if (owner.Read(this) is { } current && current != text)
        {
            text = current;
        }
        OnPropertyChanged(nameof(ValueText));
        OnPropertyChanged(nameof(IsFrozen));
    }
}
