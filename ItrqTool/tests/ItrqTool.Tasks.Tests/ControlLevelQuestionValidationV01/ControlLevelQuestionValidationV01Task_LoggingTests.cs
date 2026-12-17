using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using static ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01.ClqTaskTestSupport;

namespace ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01;

/// <summary>
/// Verifies that an unexpected exception in the outer catch block is forwarded to
/// ctx.Logger.LogError (representative for the whole inject+validation family).
/// </summary>
public sealed class ControlLevelQuestionValidationV01Task_LoggingTests
{
    // ── Unexpected exception is forwarded to ctx.Logger at Error level ───────────

    [Fact]
    public Task ExecuteAsync_ReaderThrows_LogsErrorAndFails() => InTempDir("ItrqTool-clqv01-logging-tests", async dir =>
    {
        var i = WriteInputs(dir, "v01");

        // The structure gate's header read is the first reader call; a missing sheet throws there.
        var reader = Substitute.For<IExcelStructureReader>();
        reader.ReadCells(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>())
              .Returns(_ => throw new ArgumentException(
                  "Worksheet 'CLQ' was not found in 'previous.xlsx'. Available sheets: 'OtherSheet'."));

        var ctxLogger = Substitute.For<ILogger>();
        var result = await MakeTask("v01", reader)
            .ExecuteAsync(Ctx(dir, "v01", i, out _, logger: ctxLogger), CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        ctxLogger.ReceivedCalls()
                 .Should().Contain(call =>
                     call.GetMethodInfo().Name == "Log" &&
                     (LogLevel)call.GetArguments()[0]! == LogLevel.Error);
    });
}
