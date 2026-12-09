using System.Windows.Threading;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Xunit;
using ItrqTool.Presentation.Services;

namespace ItrqTool.Integration.Tests;

public sealed class UnexpectedErrorHandlerTests
{
    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, Exception? Exception, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, exception, formatter(state, exception)));
    }

    private readonly RecordingLogger _logger = new();
    private readonly List<(string Title, string Text)> _shown = [];

    private UnexpectedErrorHandler Make(string? logs = @"C:\logs")
        => new(_logger, (title, text) => _shown.Add((title, text)), logs);

    [Fact]
    public void Handle_LogsTheError_AndShowsWhatHappenedAndWhereTheLogIs()
    {
        var error = new InvalidOperationException("Something broke.");

        Make().Handle(error);

        _logger.Entries.Should().ContainSingle().Which.Should().Match<(LogLevel Level, Exception? Exception, string Message)>(
            e => e.Level == LogLevel.Error && ReferenceEquals(e.Exception, error));
        _shown.Should().ContainSingle();
        _shown[0].Title.Should().Be("Unexpected error");
        _shown[0].Text.Should().Contain("The application keeps running")
            .And.Contain("InvalidOperationException: Something broke.")
            .And.Contain(@"The details are in the application log in C:\logs.");
    }

    [Fact]
    public void Message_WithoutALogFolder_SaysTheLogIsNotAvailable()
    {
        Make(logs: null).Message(new InvalidOperationException("x")).Should().EndWith("The application log is not available.");
    }

    [Fact]
    public void Handle_AnErrorWhileTheMessageIsShown_IsOnlyLogged()
    {
        UnexpectedErrorHandler? handler = null;
        var shown = 0;
        handler = new UnexpectedErrorHandler(_logger, (_, _) =>
        {
            shown++;
            handler!.Handle(new InvalidOperationException("nested"));
        }, null);

        handler.Handle(new InvalidOperationException("first"));

        shown.Should().Be(1);
        _logger.Entries.Should().HaveCount(2);
    }

    [Fact]
    public void Handle_WhenTheMessageCannotBeShown_DoesNotThrow_AndTheNextErrorIsShownAgain()
    {
        var calls = 0;
        var handler = new UnexpectedErrorHandler(_logger, (_, _) =>
        {
            calls++;
            if (calls == 1) throw new InvalidOperationException("no message box");
        }, null);

        var act = () => handler.Handle(new InvalidOperationException("first"));

        act.Should().NotThrow();
        handler.Handle(new InvalidOperationException("second"));
        calls.Should().Be(2);
    }

    [Fact]
    public void LogOnly_LogsWithTheSource_AndShowsNothing()
    {
        Make().LogOnly(new InvalidOperationException("x"), "background thread");

        _logger.Entries.Should().ContainSingle().Which.Message.Should().Contain("background thread");
        _shown.Should().BeEmpty();
    }

    [Fact]
    public void Attach_AnExceptionOnTheUiThread_IsHandled_AndTheDispatcherKeepsRunning()
    {
        var ranAfterwards = false;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                Make().Attach(dispatcher);
                var frame = new DispatcherFrame();
                dispatcher.BeginInvoke(() => throw new InvalidOperationException("from a click handler"));
                dispatcher.BeginInvoke(() =>
                {
                    ranAfterwards = true;
                    frame.Continue = false;
                });
                Dispatcher.PushFrame(frame);
                dispatcher.InvokeShutdown();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        failure.Should().BeNull();
        ranAfterwards.Should().BeTrue();
        _shown.Should().ContainSingle().Which.Text.Should().Contain("from a click handler");
    }
}
