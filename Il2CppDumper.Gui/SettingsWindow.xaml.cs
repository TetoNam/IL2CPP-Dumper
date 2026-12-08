using System.Windows;
using Il2CppDumper.App;

namespace Il2CppDumper.Gui;

public partial class SettingsWindow : Window
{
    private readonly SettingsStore store;
    private readonly Config config;

    public SettingsWindow(SettingsStore store)
    {
        InitializeComponent();
        this.store = store;
        config = store.Load();
        DataContext = config;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        store.Save(config);
        DialogResult = true;
    }
}
