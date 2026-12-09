using System.Windows.Threading;

namespace ItrqTool.Presentation.Services;

/// <summary>Debounces checks (about 300 ms after the last request) on the UI dispatcher.</summary>
public sealed class DispatcherCheckScheduler : ICheckScheduler
{
    private readonly TimeSpan _delay;
    private DispatcherTimer? _timer;

    public DispatcherCheckScheduler() : this(TimeSpan.FromMilliseconds(300))
    {
    }

    public DispatcherCheckScheduler(TimeSpan delay) => _delay = delay;

    /// <inheritdoc />
    public void Request(Action check)
    {
        _timer?.Stop();
        _timer = new DispatcherTimer { Interval = _delay };
        var timer = _timer;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            check();
        };
        timer.Start();
    }
}
