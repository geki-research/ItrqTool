using System.IO;
using System.Windows;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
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

        // The configuration reader would silently garble the umlauts of a path in a file that is not UTF-8.
        var settingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        try
        {
            if (File.Exists(settingsPath)) JsonTextFile.Read(settingsPath);
        }
        catch (NotUtf8Exception ex)
        {
            MessageBox.Show(ex.Message, "ItrqTool", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .Build();

        var workflowsPath = Path.Combine(AppContext.BaseDirectory, "workflows");

        var configuredRoot = config["ItrqTool:WorkflowDataRoot"];
        var workflowDataRoot = Environment.ExpandEnvironmentVariables(
            string.IsNullOrWhiteSpace(configuredRoot)
                ? @"%USERPROFILE%\Documents\ItrqTool"
                : configuredRoot);
        Directory.CreateDirectory(workflowDataRoot);

        var configuredLogs = config["ItrqTool:LogsDirectory"];
        var logsDirectory = Environment.ExpandEnvironmentVariables(
            string.IsNullOrWhiteSpace(configuredLogs)
                ? @"%USERPROFILE%\Documents\ItrqTool\logs"
                : configuredLogs);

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
        services.AddItrqToolServices(workflowsPath, workflowDataRoot);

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

        var mainWindow = _services.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
