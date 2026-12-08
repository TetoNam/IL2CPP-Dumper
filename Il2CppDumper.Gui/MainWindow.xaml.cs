using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Il2CppDumper.App;
using Il2CppDumper.Browse;
using Il2CppDumper.Code;
using Microsoft.Win32;

namespace Il2CppDumper.Gui;

public partial class MainWindow : Window
{
    private readonly MainViewModel vm;
    private readonly WpfDialogs dialogs;

    public MainWindow()
    {
        InitializeComponent();
        dialogs = new WpfDialogs(this);
        vm = new MainViewModel(dialogs, new SettingsStore(AppPaths.Default), new RecentGamesStore(AppPaths.Default));
        DataContext = vm;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Title))
            {
                Title = vm.Title == null ? "Il2CppDumper" : $"{vm.Title} — Il2CppDumper";
            }
        };
        // A game folder dropped on the exe icon (or passed on the command line) opens right away.
        Loaded += async (_, _) =>
        {
            var args = Environment.GetCommandLineArgs();
            if (args.Length > 1)
            {
                await vm.OpenAsync(args[1]);
            }
        };
    }

    private BrowserViewModel? Browser => vm.Browser;

    private async void OnOpenGame(object sender, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = "게임 폴더 선택 (게임 .exe가 있는 폴더)" };
        if (d.ShowDialog(this) == true)
        {
            await vm.OpenAsync(d.FolderName);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths)
        {
            await vm.OpenAsync(paths[0]);
        }
    }

    private async void OnRecentOpen(object sender, SelectionChangedEventArgs e)
    {
        if (RecentList.SelectedItem is RecentGame r)
        {
            RecentList.SelectedItem = null; // clicking the same game again must reopen it
            await vm.OpenRecentAsync(r);
        }
    }

    private async void OnRedump(object sender, RoutedEventArgs e) => await vm.RedumpAsync();

    private void OnOpenOutput(object sender, RoutedEventArgs e)
    {
        if (vm.OutputDir != null)
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{vm.OutputDir}\"") { UseShellExecute = false });
        }
    }

    private void OnSaveLog(object sender, RoutedEventArgs e)
    {
        if (dialogs.PickSaveFile("로그 저장", "Il2CppDumper_log.txt") is { } path)
        {
            vm.SaveLog(path);
        }
    }

    private void OnEditSaves(object sender, RoutedEventArgs e) => SaveEditorWindow.Create(vm, this)?.Show();

    private void OnEditLive(object sender, RoutedEventArgs e) => LiveEditorWindow.Create(vm, this)?.Show();

    private void OnSettings(object sender, RoutedEventArgs e) => new SettingsWindow(vm.Settings) { Owner = this }.ShowDialog();

    private void OnCloseNotice(object sender, RoutedEventArgs e) => vm.Notice = null;

    private void OnLogChanged(object sender, TextChangedEventArgs e) => LogBox.ScrollToEnd();

    private void OnTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
        => Browser?.SelectItem(e.NewValue as TreeItemViewModel);

    /// <summary>Selecting a result (click or arrow keys) opens it; the result list stays until the search box is cleared.</summary>
    private void OnSearchOpen(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: SearchHit hit })
        {
            Browser?.Open(hit);
        }
    }

    private void OnShowCode(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MemberRow { Method: { } m } row })
        {
            Browser?.ShowCode(m, row.Instance);
        }
    }

    private void OnMemberOpen(object sender, SelectionChangedEventArgs e)
    {
        if (MemberList.SelectedItem is MemberRow { Method: { } m } row)
        {
            Browser?.ShowCode(m, row.Instance);
        }
    }

    // ---------------------------------------------------------------- game file edits

    private ModsViewModel? Mods => Browser?.Mods;

    private void OnReturnConstantRow(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MemberRow { Method: { } m } row } && Browser?.SelectedType is { } t)
        {
            Mods?.ReturnConstant(t, m, row.Instance);
        }
    }

    private void OnReturnConstantCode(object sender, RoutedEventArgs e)
    {
        if (Browser is { CodeMethod: { } m } b && b.Session.Model.Types.FirstOrDefault(t => t.Methods.Contains(m)) is { } t)
        {
            Mods?.ReturnConstant(t, m, b.CodeInstance);
        }
    }

    private void OnChangeNumber(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CodeRow row })
        {
            Mods?.ChangeImmediate(row.Line.Rva);
        }
    }

    private void OnBranchAlways(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CodeRow row })
        {
            Mods?.Branch(row.Line.Rva, true);
        }
    }

    private void OnBranchNever(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CodeRow row })
        {
            Mods?.Branch(row.Line.Rva, false);
        }
    }

    private void OnEditString(object sender, RoutedEventArgs e)
    {
        if (Browser?.OpenedString is { } s)
        {
            Mods?.EditString(s.LiteralIndex);
        }
    }

    private async void OnApplyMods(object sender, RoutedEventArgs e)
    {
        if (Mods is { } m)
        {
            await m.ApplyAsync();
        }
    }

    private async void OnRevertMods(object sender, RoutedEventArgs e)
    {
        if (Mods is { } m)
        {
            await m.RevertAsync();
        }
    }

    private void OnExportDialogue(object sender, RoutedEventArgs e) => Mods?.ExportTranslation(includeInternal: false);

    private void OnExportAll(object sender, RoutedEventArgs e) => Mods?.ExportTranslation(includeInternal: true);

    private void OnImportTranslation(object sender, RoutedEventArgs e) => Mods?.ImportTranslation();

    private void OnToggleMod(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PatchRow row })
        {
            Mods?.Toggle(row);
        }
    }

    private void OnRemoveMod(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PatchRow row })
        {
            Mods?.Remove(row);
        }
    }

    private void OnFollowRef(object sender, RoutedEventArgs e)
    {
        if (sender is Hyperlink { Tag: CodeRef r })
        {
            Browser?.Follow(r);
        }
    }

    private void OnGoMethod(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: MethodRefItem item })
        {
            Browser?.Go(item);
        }
    }
}
