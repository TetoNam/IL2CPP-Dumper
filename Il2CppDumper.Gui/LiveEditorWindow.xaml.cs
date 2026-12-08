using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Il2CppDumper.App;

namespace Il2CppDumper.Gui;

/// <summary>The live editor; it connects when shown, refreshes values every 2 seconds, and releases everything when closed.</summary>
public partial class LiveEditorWindow : Window
{
    private LiveEditorViewModel vm = null!;
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromSeconds(2) };

    public LiveEditorWindow() => InitializeComponent();

    /// <summary>Creates the window and its view model; null when live editing is not available for the opened game.</summary>
    public static LiveEditorWindow? Create(MainViewModel main, Window owner)
    {
        var window = new LiveEditorWindow { Owner = owner };
        if (main.CreateLiveEditor(new WpfDialogs(window)) is not { } editor)
        {
            return null;
        }
        window.vm = editor;
        window.DataContext = editor;
        window.Title = $"실행 중 편집 — {main.Title}";
        window.Loaded += async (_, _) => await editor.ConnectAsync();
        window.refresh.Tick += async (_, _) => await editor.RefreshAsync();
        window.refresh.Start();
        return window;
    }

    private async void OnConnect(object sender, RoutedEventArgs e) => await vm.ConnectAsync();

    private async void OnProgress(object sender, RoutedEventArgs e) => await vm.ShowProgressAsync();

    private async void OnFind(object sender, RoutedEventArgs e) => await vm.FindAsync();

    private void OnCancelFind(object sender, RoutedEventArgs e) => vm.CancelFind();

    private async void OnClassKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            await vm.FindAsync();
        }
    }

    private async void OnObjectSelected(object sender, SelectionChangedEventArgs e)
    {
        if (ObjectList.SelectedItem is FoundRow row)
        {
            await vm.OpenAsync(row);
        }
    }

    private async void OnOpenReference(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LiveValueViewModel row })
        {
            await row.OpenAsync();
        }
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LiveValueViewModel row })
        {
            row.Clear();
        }
    }

    private void OnChoose(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { DataContext: LiveValueViewModel row, SelectedItem: string name } box)
        {
            row.ValueText = name;
            box.SelectedItem = null;
        }
    }

    private void OnValueKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
    }

    private void OnValueFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LiveValueViewModel row })
        {
            row.IsEditing = true;
        }
    }

    private void OnValueBlur(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LiveValueViewModel row })
        {
            row.IsEditing = false;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        refresh.Stop();
        vm?.Close();
    }
}
