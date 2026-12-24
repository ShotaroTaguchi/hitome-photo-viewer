using System.Windows;

namespace Hitome;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, a) =>
        {
            try { File.AppendAllText(Path.Combine(Settings.DataDir, "error.log"), $"{DateTime.Now:s} {a.Exception}\n"); } catch { }
            MessageBox.Show(a.Exception.Message, "Hitome", MessageBoxButton.OK, MessageBoxImage.Error);
            a.Handled = true;
        };
        new MainWindow().Show();
    }
}
