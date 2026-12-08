using System.Windows;
using System.Windows.Threading;

namespace Il2CppDumper.Gui;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandled;
        base.OnStartup(e);
    }

    /// <summary>Unexpected errors are shown instead of closing the program.</summary>
    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show($"예상하지 못한 오류가 발생했습니다.\n{e.Exception.Message}\n\n로그를 저장해 개발자에게 보낼 수 있습니다.",
            "Il2CppDumper", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
