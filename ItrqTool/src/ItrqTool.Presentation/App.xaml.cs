using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ItrqTool.Presentation.Services;
using ItrqTool.Presentation.Views;
using Serilog;

namespace ItrqTool.Presentation;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // The editor window has no owner; the application ends with the main window (MainWindow asks about unsaved tabs).
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        StartupSettings settings;
        try
        {
            settings = StartupSettings.Load(AppContext.BaseDirectory);
        }
        catch (StartupException ex)
        {
            EndWith(ex.Message);
            return;
        }
        var logsDirectory = settings.LogsDirectory;

        string? logFolder = null;
        try
        {
            Directory.CreateDirectory(logsDirectory);

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                .Enrich.FromLogContext()
                .WriteTo.File(
                    Path.Combine(logsDirectory, "itrqtool-.log"),
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 14,
                    outputTemplate:
                        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}",
                    flushToDiskInterval: TimeSpan.FromSeconds(1))
                .CreateLogger();
            logFolder = logsDirectory;
        }
        catch
        {
            // file logging unavailable — app continues without it
        }

        var services = new ServiceCollection();
        services.AddItrqToolServices(settings.WorkflowsFolder, settings.WorkflowDataRoot);

        _services = services.BuildServiceProvider();

        // Unexpected errors are logged and shown, and the application keeps running.
        var errors = new UnexpectedErrorHandler(
            _services.GetRequiredService<ILoggerFactory>().CreateLogger("ItrqTool.UnexpectedError"),
            (title, message) => _services.GetRequiredService<IFileDialogService>().ShowMessage(title, message),
            logFolder);
        errors.Attach(Dispatcher);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) errors.LogOnly(ex, "background thread");
            Log.CloseAndFlush();
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            errors.LogOnly(args.Exception, "unobserved task");
            args.SetObserved();
        };

        try
        {
            var mainWindow = _services.GetRequiredService<MainWindow>();
            MainWindow = mainWindow;
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            // Without a window the application would keep running where nobody can see or close it.
            errors.LogOnly(ex, "creating the main window");
            EndWith($"ItrqTool can't open its window and will close.\n\n{ex.GetBaseException().Message}" +
                    (logFolder is null ? "" : $"\n\nDetails are in the log file in\n{logFolder}"));
        }
    }

    private void EndWith(string message)
    {
        MessageBox.Show(message, "ItrqTool", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
