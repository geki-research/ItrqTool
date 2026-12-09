using System.Windows.Threading;
using Microsoft.Extensions.Logging;

namespace ItrqTool.Presentation.Services;

/// <summary>
/// Catches exceptions nothing else handled: writes them to the application log, tells the user, and
/// keeps the application running. An exception on the UI thread is marked handled; one on another thread or in an
/// unobserved task is only logged, because the runtime decides what happens next.
/// </summary>
public sealed class UnexpectedErrorHandler
{
    private readonly ILogger _logger;
    private readonly Action<string, string> _showMessage;
    private readonly string? _logsDirectory;
    private bool _showing;

    /// <param name="logger">Where the error goes (the application log and the log panel).</param>
    /// <param name="showMessage">Shows a message box (title, text).</param>
    /// <param name="logsDirectory">The folder of the application log; null when the app runs without it.</param>
    public UnexpectedErrorHandler(ILogger logger, Action<string, string> showMessage, string? logsDirectory)
    {
        _logger = logger;
        _showMessage = showMessage;
        _logsDirectory = logsDirectory;
    }

    /// <summary>Handles the unexpected exceptions of <paramref name="dispatcher"/> (the UI thread).</summary>
    public void Attach(Dispatcher dispatcher)
        => dispatcher.UnhandledException += (_, e) =>
        {
            Handle(e.Exception);
            e.Handled = true;
        };

    /// <summary>Logs <paramref name="exception"/> and shows a message (one at a time; a nested error is only logged).</summary>
    public void Handle(Exception exception)
    {
        try
        {
            _logger.LogError(exception, "Unexpected error; the application keeps running.");
        }
        catch (Exception)
        {
            // logging failed: the message below still tells the user
        }

        if (_showing) return;
        _showing = true;
        try
        {
            _showMessage("Unexpected error", Message(exception));
        }
        catch (Exception)
        {
            // the message box could not be shown: the log has the error
        }
        finally
        {
            _showing = false;
        }
    }

    /// <summary>Logs an exception that cannot be marked handled (another thread, an unobserved task).</summary>
    public void LogOnly(Exception exception, string source)
    {
        try
        {
            _logger.LogError(exception, "Unexpected error ({Source}).", source);
        }
        catch (Exception)
        {
            // nothing more can be done
        }
    }

    /// <summary>The text of the message box.</summary>
    public string Message(Exception exception)
    {
        var where = string.IsNullOrEmpty(_logsDirectory)
            ? "The application log is not available."
            : $"The details are in the application log in {_logsDirectory}.";
        return "An unexpected error occurred. The application keeps running, but the last action may not have finished. "
               + "Save your work in the editor, then check the result of that action.\n\n"
               + $"{exception.GetType().Name}: {exception.Message}\n\n{where}";
    }
}
