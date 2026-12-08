using System.Windows;
using System.Windows.Controls;
using Il2CppDumper.App;
using Microsoft.Win32;

namespace Il2CppDumper.Gui;

/// <summary>Dialogs on the UI thread; safe to call from the engine's worker thread.</summary>
public sealed class WpfDialogs(Window owner) : IAppDialogs
{
    private const string Caption = "Il2CppDumper";

    private T OnUi<T>(Func<T> f) => owner.Dispatcher.CheckAccess() ? f() : owner.Dispatcher.Invoke(f);

    public bool Confirm(string message)
        => OnUi(() => MessageBox.Show(owner, message, Caption, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes);

    public void ShowError(string message)
        => OnUi(() => MessageBox.Show(owner, message, Caption, MessageBoxButton.OK, MessageBoxImage.Warning));

    public string? PickFolder(string title) => OnUi(() =>
    {
        var d = new OpenFolderDialog { Title = title };
        return d.ShowDialog(owner) == true ? d.FolderName : null;
    });

    public (string Binary, string Metadata)? PickFilesManually() => OnUi<(string, string)?>(() =>
    {
        var bin = new OpenFileDialog { Title = "GameAssembly.dll 선택", Filter = "GameAssembly|GameAssembly.dll|모든 파일|*.*" };
        if (bin.ShowDialog(owner) != true)
        {
            return null;
        }
        var meta = new OpenFileDialog { Title = "global-metadata.dat 선택", Filter = "global-metadata|global-metadata.dat|모든 파일|*.*" };
        return meta.ShowDialog(owner) == true ? (bin.FileName, meta.FileName) : null;
    });

    public string? PickSaveFile(string title, string defaultName) => OnUi(() =>
    {
        var d = new SaveFileDialog { Title = title, FileName = defaultName, Filter = "텍스트|*.txt|모든 파일|*.*" };
        return d.ShowDialog(owner) == true ? d.FileName : null;
    });

    public int? Choose(string title, IReadOnlyList<string> items) => OnUi<int?>(() =>
    {
        var list = new ListBox { ItemsSource = items, SelectedIndex = 0, MinHeight = 160, MaxHeight = 400 };
        var w = Prompt(title, list);
        list.MouseDoubleClick += (_, _) => w.DialogResult = true;
        return w.ShowDialog() == true && list.SelectedIndex >= 0 ? list.SelectedIndex : null;
    });

    public string? AskText(string title, string prompt) => OnUi(() =>
    {
        var box = new TextBox { MinWidth = 320 };
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), MaxWidth = 420 });
        panel.Children.Add(box);
        var w = Prompt(title, panel);
        w.Loaded += (_, _) => box.Focus();
        return w.ShowDialog() == true ? box.Text : null;
    });

    public string? EditText(string title, string original, string current) => OnUi(() =>
    {
        var box = new TextBox
        {
            Text = current, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinWidth = 520, MinHeight = 120,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "원문", FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBox { Text = original, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, MaxWidth = 520, Margin = new Thickness(0, 2, 0, 10) });
        panel.Children.Add(new TextBlock { Text = "새 문장 (Enter로 줄바꿈)", FontWeight = FontWeights.SemiBold });
        panel.Children.Add(box);
        var w = Prompt(title, panel);
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true ? box.Text.Replace("\r\n", "\n") : null;
    });

    public string? AskValue(string title, string prompt, string initial) => OnUi(() =>
    {
        var box = new TextBox { Text = initial, MinWidth = 240 };
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), MaxWidth = 420 });
        panel.Children.Add(box);
        var w = Prompt(title, panel);
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true ? box.Text : null;
    });

    public string? PickOpenFile(string title, string filter) => OnUi(() =>
    {
        var d = new OpenFileDialog { Title = title, Filter = filter };
        return d.ShowDialog(owner) == true ? d.FileName : null;
    });

    /// <summary>A small modal window with the content and OK/Cancel.</summary>
    private Window Prompt(string title, FrameworkElement content)
    {
        var ok = new Button { Content = "확인", IsDefault = true, MinWidth = 80, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "취소", IsCancel = true, MinWidth = 80 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(content);
        var w = new Window
        {
            Title = title,
            Owner = owner,
            Content = root,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
        };
        ok.Click += (_, _) => w.DialogResult = true;
        return w;
    }
}
