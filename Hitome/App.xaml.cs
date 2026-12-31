using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;

namespace Hitome;

public partial class App : Application
{
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    static Mutex? _only;
    static EventWaitHandle? _call;
    bool _reporting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, a) => { a.Handled = true; Report(a.Exception); };

        // 2つ開くと、後から閉じた方が設定を上書きして、追加したフォルダが消える。2つ目は、開いている窓を前に出して終わる
        var id = "Hitome-" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Settings.DataDir.ToUpperInvariant())))[..16];
        _call = new EventWaitHandle(false, EventResetMode.AutoReset, id + "-show");
        _only = new Mutex(false, id, out bool first);
        if (!first)
        {
            AllowSetForegroundWindow(-1);
            _call.Set();
            Shutdown();
            return;
        }
        try
        {
            var w = new MainWindow();
            w.Closed += (_, _) => _only.Dispose(); // 閉じた直後に開き直せるように、終了を待たずに手放す
            ThreadPool.RegisterWaitForSingleObject(_call, (_, _) => Dispatcher.BeginInvoke(w.BringUp), null, Timeout.Infinite, false);
            w.Show();
            w.StartUpdates();
        }
        catch (Exception x)
        {
            // 窓のないまま残ると、次から起動できなくなる
            Report(x);
            Shutdown(1);
        }
    }

    void Report(Exception x)
    {
        try { Directory.CreateDirectory(Settings.DataDir); File.AppendAllText(Path.Combine(Settings.DataDir, "error.log"), $"{DateTime.Now:s} {x}\n"); } catch { }
        if (_reporting) return; // 同じ失敗が続いても、窓を積み重ねない
        _reporting = true;
        try { MessageBox.Show(x.Message, "Hitome", MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { _reporting = false; }
    }
}
