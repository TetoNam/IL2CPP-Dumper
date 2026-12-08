using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Il2CppDumper.App;

namespace Il2CppDumper.Gui;

/// <summary>The save editor; the view model is attached after the window exists so its dialogs are owned by this window.</summary>
public partial class SaveEditorWindow : Window
{
    private SaveEditorViewModel vm = null!;
    private WpfDialogs dialogs = null!;

    public SaveEditorWindow() => InitializeComponent();

    /// <summary>Creates the window and its view model; null when the opened game's saves are not supported.</summary>
    public static SaveEditorWindow? Create(MainViewModel main, Window owner)
    {
        var window = new SaveEditorWindow { Owner = owner };
        window.dialogs = new WpfDialogs(window);
        if (main.CreateSaveEditor(window.dialogs) is not { } editor)
        {
            return null;
        }
        window.vm = editor;
        window.DataContext = editor;
        window.Title = $"세이브 편집 — {main.Title}";
        window.Loaded += async (_, _) =>
        {
            if (editor.Files.FirstOrDefault(f => f.Exists) is { } first)
            {
                await editor.OpenAsync(first);
            }
        };
        return window;
    }

    private async void OnFileChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FilePicker.SelectedItem is SaveFileRow row && row != vm.Selected)
        {
            await vm.OpenAsync(row);
            FilePicker.SelectedItem = vm.Selected; // stays on the old file when switching was cancelled
        }
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        CommitFocusedEdit();
        await vm.SaveAsync();
    }

    private void OnDiscard(object sender, RoutedEventArgs e) => vm.Discard();

    private async void OnRestore(object sender, RoutedEventArgs e) => await vm.RestoreAsync();

    private void OnOpenBackups(object sender, RoutedEventArgs e)
    {
        if (!Directory.Exists(vm.BackupFolder))
        {
            dialogs.ShowError("아직 백업이 없습니다. 이 프로그램으로 저장하면 생깁니다.");
            return;
        }
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{vm.BackupFolder}\"") { UseShellExecute = false });
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SaveItemViewModel item })
        {
            return;
        }
        string? text;
        if (item.AddChoices is { } names)
        {
            text = dialogs.Choose("추가할 항목", names) is { } i ? names[i] : null;
        }
        else
        {
            text = dialogs.AskValue("항목 추가", item.Item.Value.Kind == Saves.SaveKind.Dictionary ? "추가할 키" : "추가할 값", "");
        }
        if (text != null)
        {
            item.Add(text);
            item.IsExpanded = true;
        }
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SaveItemViewModel item })
        {
            item.Remove();
        }
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SaveItemViewModel item })
        {
            item.Clear();
        }
    }

    private void OnChoose(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox { DataContext: SaveItemViewModel item, SelectedItem: string name } box)
        {
            item.ValueText = name;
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

    /// <summary>A value typed but not yet committed (focus still in the box) is applied before saving.</summary>
    private static void CommitFocusedEdit()
    {
        if (Keyboard.FocusedElement is TextBox box)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (vm != null && !vm.ConfirmClose())
        {
            e.Cancel = true;
        }
    }
}
