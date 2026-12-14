using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace Avrora.PC;
public partial class App : Application
{
    private bool smoke;
    private static readonly string LogPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Avrora-PC", "startup.log");
    internal static void Log(string message)
    {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        } catch { }
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        smoke = e.Args.Contains("--smoke-test");
        DispatcherUnhandledException += (_, args) => { args.Handled = true; Fail(args.Exception); };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log("Fatal: " + args.ExceptionObject);
        try {
            base.OnStartup(e);
            Log("Starting Avrora PC 0.1.5; OS " + Environment.OSVersion.Version + "; CLR " + Environment.Version + "; x64 process " + Environment.Is64BitProcess);
            var window = new MainWindow();
            MainWindow = window;
            if (smoke)
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
                timer.Tick += (_, _) => { timer.Stop(); Fail(new TimeoutException("Main window did not render")); };
                window.ContentRendered += (_, _) => {
                    timer.Stop();
                    Log("Smoke test: main window rendered");
                    Shutdown(0);
                };
                timer.Start();
            }
            window.Show();
            Log("Main window shown");
        } catch (Exception ex) { Fail(ex); }
    }
    private void Fail(Exception ex)
    {
        Log("Startup/UI error: " + ex);
        if (!smoke)
            MessageBox.Show("Avrora PC: ошибка запуска или интерфейса.\n" + ex.Message + "\n\nЖурнал: " + LogPath, "Avrora PC", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }
}
