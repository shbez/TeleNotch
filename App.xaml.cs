using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace NativeTele;

public partial class App : System.Windows.Application
{
    private readonly string _logDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NativeTele",
        "logs");

    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog("DispatcherUnhandledException", e.Exception);
    }

    private void OnAppDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            WriteCrashLog("AppDomainUnhandledException", ex);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog("UnobservedTaskException", e.Exception);
        e.SetObserved();
    }

    private void WriteCrashLog(string source, Exception exception)
    {
        try
        {
            Directory.CreateDirectory(_logDirectory);
            var fileName = $"crash-{DateTime.Now:yyyyMMdd-HHmmss-fff}.log";
            var path = Path.Combine(_logDirectory, fileName);

            var content = new StringBuilder()
                .AppendLine($"Timestamp: {DateTime.Now:O}")
                .AppendLine($"Source: {source}")
                .AppendLine($"Message: {exception.Message}")
                .AppendLine("Exception:")
                .AppendLine(exception.ToString())
                .ToString();

            File.WriteAllText(path, content);
        }
        catch
        {
            // Swallow to avoid recursive failures in global exception paths.
        }
    }
}
