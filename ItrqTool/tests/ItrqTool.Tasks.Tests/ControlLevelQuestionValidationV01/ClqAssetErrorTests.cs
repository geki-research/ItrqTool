using FluentAssertions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using static ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01.ClqTaskTestSupport;

namespace ItrqTool.Tasks.Tests.ControlLevelQuestionValidationV01;

/// <summary>
/// Proves the CLQ validation tasks map a structure-gate AssetError to <c>Succeeded:false</c> with an Error
/// message containing the reason — before the pipeline even runs. The gate's schema comes from the structure
/// file, so the asset error here is a missing verification strategy for its format version.
/// </summary>
public sealed class ClqAssetErrorTests
{
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task ClqTask_NoVerificationStrategy_Fails_WithAssetErrorMessage(string version) =>
        InTempDir("ItrqTool-clq-asset-error", async dir =>
        {
            var i = WriteInputs(dir, version);
            var reader = Substitute.For<IExcelStructureReader>();

            var result = await MakeTask(version, reader, strategies: [])
                .ExecuteAsync(Ctx(dir, version, i, out _), CancellationToken.None);

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().ContainSingle().Which.Text.Should()
                .Be($"Worksheet-structure schema asset error: Unsupported schemaFormatVersion 1 for clq-{version}.");
            reader.DidNotReceive().ReadRows(Arg.Any<string>(), Arg.Any<string>());
        });
}
