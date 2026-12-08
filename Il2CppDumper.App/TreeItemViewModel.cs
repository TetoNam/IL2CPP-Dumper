using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Il2CppDumper.App;

public enum TreeItemKind { Image, Namespace, Type }

/// <summary>
/// A tree node whose children are created when it is first expanded (until then a single placeholder child shows the
/// expander), so tens of thousands of types do not become tree items up front.
/// </summary>
public partial class TreeItemViewModel : ObservableObject
{
    private Func<IEnumerable<TreeItemViewModel>>? childFactory;

    public TreeItemViewModel(TreeItemKind kind, string text, int? typeDefIndex, TreeItemViewModel? parent,
        Func<IEnumerable<TreeItemViewModel>>? childFactory)
    {
        Kind = kind;
        Text = text;
        TypeDefIndex = typeDefIndex;
        Parent = parent;
        this.childFactory = childFactory;
        if (childFactory != null)
        {
            Children.Add(new TreeItemViewModel());
        }
    }

    private TreeItemViewModel()
    {
        Text = "…";
        IsPlaceholder = true;
    }

    public TreeItemKind Kind { get; }
    public string Text { get; }
    public int? TypeDefIndex { get; }
    public TreeItemViewModel? Parent { get; }
    public bool IsPlaceholder { get; }
    public ObservableCollection<TreeItemViewModel> Children { get; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value)
        {
            Realize();
        }
    }

    /// <summary>Replaces the placeholder with the real children (once).</summary>
    public void Realize()
    {
        if (childFactory == null)
        {
            return;
        }
        var factory = childFactory;
        childFactory = null;
        Children.Clear();
        foreach (var c in factory())
        {
            Children.Add(c);
        }
    }
}
