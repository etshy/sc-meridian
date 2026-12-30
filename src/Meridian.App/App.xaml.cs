using System.Windows;
namespace Meridian.App;

public partial class App : Application
{
    SingleInstance? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _instance = new(AppFiles.Folder);
        if (!_instance.IsFirst) { _instance.RequestShow(); Shutdown(); return; }
        MainWindow = new MainWindow();
        _instance.ShowRequested += () => Dispatcher.BeginInvoke(() =>
        {
            if (MainWindow is not { } w) return;
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
        });
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e) { _instance?.Dispose(); base.OnExit(e); }
}
