using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Il2CppDumper.Saves;

namespace Il2CppDumper.App;

/// <summary>One row of the save editor: a field or a collection element. Children are made when the row is expanded.</summary>
public partial class SaveItemViewModel : ObservableObject
{
    private readonly SaveEditorViewModel owner;

    internal SaveItemViewModel(SaveEditorViewModel owner, SaveItem item, int depth, SaveItemViewModel? parent)
    {
        this.owner = owner;
        Item = item;
        Depth = depth;
        Parent = parent;
    }

    public SaveItem Item { get; }
    public int Depth { get; }
    public SaveItemViewModel? Parent { get; }

    public string Label => Item.Label;
    public string TypeText => Item.Type.Display;

    /// <summary>Setting it edits the save; refused text leaves the value and sets <see cref="Error"/>.</summary>
    public string ValueText
    {
        get => Item.ValueText;
        set
        {
            if (!owner.IsIdle)
            {
                OnPropertyChanged();
                return;
            }
            if (value == Item.ValueText)
            {
                // Back to the shown value (e.g. after a refused edit): nothing to change, nothing refused.
                if (Error != null)
                {
                    Error = null;
                    owner.OnEdited(this);
                }
                OnPropertyChanged();
                return;
            }
            Error = owner.Document!.SetValue(Item, value);
            OnPropertyChanged();
            owner.OnEdited(this);
        }
    }

    [ObservableProperty]
    public partial string? Error { get; private set; }

    public bool IsChanged => Item.IsChanged;
    public bool IsReadOnly => !Item.CanEdit;
    public string? ReadOnlyReason => Item.ReadOnly;
    public bool CanClear => Item.CanClear;
    public bool CanAdd => Item.CanAdd;
    public bool CanRemove => Item.CanRemove;
    public bool IsBool => Item.CanEdit && Item.Value.Kind == SaveKind.Bool;

    /// <summary>For a checkbox: the bool value (false when null); setting it edits like typing "true"/"false".</summary>
    public bool BoolValue
    {
        get => Item.Node is { Kind: MsgKind.Bool, Bool: true };
        set => ValueText = value ? "true" : "false";
    }
    public IReadOnlyList<string>? Choices => Item.CanEdit ? Item.Choices : null;

    /// <summary>Names to pick a new element or key from (enum element/key types), else null (typed in).</summary>
    public IReadOnlyList<string>? AddChoices => Item.CanAdd && Item.Value.Args[0].Enum is { } e ? e.Members.Select(m => m.Name).ToList() : null;

    public bool HasChildren => Item.ReadOnly == null && Item.Node is { Kind: MsgKind.Array or MsgKind.Map, Items.Count: > 0 }
        && Item.Value.Kind is SaveKind.Set or SaveKind.List or SaveKind.Dictionary or SaveKind.Tuple;

    public ObservableCollection<SaveItemViewModel> Children { get; } = [];

    public bool IsExpanded
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }
            field = value;
            OnPropertyChanged();
            FillChildren();
            owner.UpdateRows(this);
        }
    }

    public void Add(string text)
    {
        if (!owner.IsIdle)
        {
            return;
        }
        // A refused add changes nothing: its reason is shown on the row but does not block saving.
        Error = owner.Document!.Add(Item, text);
        if (Error == null)
        {
            Refresh();
        }
        owner.OnEdited(this, blocksSaving: false);
    }

    public void Remove()
    {
        if (!owner.IsIdle || Parent == null || !CanRemove)
        {
            return;
        }
        owner.Document!.Remove(Item);
        Parent.Refresh();
        owner.OnEdited(Parent);
    }

    public void Clear()
    {
        if (!owner.IsIdle)
        {
            return;
        }
        Error = owner.Document!.SetNull(Item);
        IsExpanded = false;
        Refresh();
        owner.OnEdited(this);
    }

    /// <summary>After a structural edit: new value text, flags and (when expanded) children.</summary>
    internal void Refresh()
    {
        FillChildren();
        OnPropertyChanged(string.Empty);
        owner.UpdateRows(this);
    }

    internal void NotifyChanged() => OnPropertyChanged(nameof(IsChanged));

    private void FillChildren()
    {
        foreach (var old in Children)
        {
            owner.Forget(old);
        }
        Children.Clear();
        if (IsExpanded)
        {
            foreach (var child in Item.Children)
            {
                Children.Add(new SaveItemViewModel(owner, child, Depth + 1, this));
            }
        }
    }
}
