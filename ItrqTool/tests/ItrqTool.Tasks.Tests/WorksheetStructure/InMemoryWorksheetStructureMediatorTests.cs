using FluentAssertions;
using ItrqTool.Domain;
using ItrqTool.Tasks.WorksheetStructure;
using NSubstitute;
using Xunit;

namespace ItrqTool.Tasks.Tests.WorksheetStructure;

public sealed class InMemoryWorksheetStructureMediatorTests : IDisposable
{
    private readonly string _baseDir;
    private readonly IExcelStructureReader _reader = Substitute.For<IExcelStructureReader>();
    private static readonly WorksheetSchemaRef Syn = new("syn", "v01");

    // The same schema twice: once as a file for the legacy mediator, once in memory.
    private const string SynSchemaJson = """
        {
          "schemaFormatVersion": 1,
          "questionnaire": "syn",
          "questionnaireVersion": "v01",
          "sheetName": "Synthetic",
          "headerRow": 2,
          "columns": [
            { "column": "C", "canonicalHeader": "" },
            { "column": "H", "canonicalHeader": "↓ Answer ↓" },
            { "column": "AA", "row": 3, "canonicalHeader": "Extra", "acceptedVariants": ["Extra (old)"] }
          ]
        }
        """;

    private static readonly WorksheetStructureSchema SynSchema = new(
        SchemaFormatVersion: 1, Questionnaire: "syn", QuestionnaireVersion: "v01", SheetName: "Synthetic", HeaderRow: 2,
        Columns:
        [
            new WorksheetSchemaColumn("C", null, "", null),
            new WorksheetSchemaColumn("H", null, "↓ Answer ↓", null),
            new WorksheetSchemaColumn("AA", 3, "Extra", ["Extra (old)"]),
        ]);

    public InMemoryWorksheetStructureMediatorTests()
    {
        _baseDir = Path.Combine(Path.GetTempPath(), "itrq-inmem-mediator-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_baseDir, "schemas"));
        File.WriteAllText(Path.Combine(_baseDir, "schemas", "syn-v01.structure.json"), SynSchemaJson);
    }

    public void Dispose()
    {
        try { Directory.Delete(_baseDir, recursive: true); } catch { /* best effort */ }
    }

    private InMemoryWorksheetStructureMediator NewMediator(IEnumerable<ISchemaVerificationStrategy>? strategies = null) =>
        new(_reader, strategies ?? [new SchemaVerificationStrategyV1()],
            new Dictionary<WorksheetSchemaRef, WorksheetStructureSchema> { [Syn] = SynSchema });

    private WorksheetStructureMediator LegacyMediator() =>
        new(_reader, new WorksheetStructureSchemaLoader(), [new SchemaVerificationStrategyV1()], _baseDir);

    private void HeaderCells(string c2, string h2, string aa3) =>
        _reader.ReadCells("book.xlsx", "Synthetic", Arg.Any<IReadOnlyList<string>>())
            .Returns(new Dictionary<string, ExcelCellStructure>
            {
                ["C2"]  = new(c2, null, null, null),
                ["H2"]  = new(h2, null, null, null),
                ["AA3"] = new(aa3, null, null, null),
            });

    [Fact]
    public void MatchingWorkbook_ReturnsMatch()
    {
        HeaderCells("", "↓ Answer ↓", "Extra (old)");

        NewMediator().Verify("book.xlsx", Syn).Outcome.Should().Be(WorksheetStructureOutcome.Match);
    }

    [Fact]
    public void WrongHeaders_ReturnTheSameMismatchAsTheSchemaFileMediator()
    {
        HeaderCells("x", "Response", "Other");

        var inMemory = NewMediator().Verify("book.xlsx", Syn);
        var legacy   = LegacyMediator().Verify("book.xlsx", Syn);

        inMemory.Outcome.Should().Be(WorksheetStructureOutcome.Mismatch);
        inMemory.Findings.Should().BeEquivalentTo(legacy.Findings, o => o.WithStrictOrdering());
        inMemory.Findings.Single().CellAddresses.Should().Be("C2, H2, AA3");
    }

    [Fact]
    public void ReadsTheDeclaredHeaderAddressesFromTheSchemaSheet()
    {
        HeaderCells("", "↓ Answer ↓", "Extra");

        NewMediator().Verify("book.xlsx", Syn);

        _reader.Received(1).ReadCells("book.xlsx", "Synthetic",
            Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "C2", "H2", "AA3" })));
    }

    [Fact]
    public void UnknownReference_ReturnsAssetErrorWithoutReading()
    {
        var result = NewMediator().Verify("book.xlsx", new WorksheetSchemaRef("syn", "v02"));

        result.Outcome.Should().Be(WorksheetStructureOutcome.AssetError);
        result.AssetErrorReason.Should().Be("No structure definition supplied for syn-v02.");
        _reader.DidNotReceiveWithAnyArgs().ReadCells(default!, default!, default!);
    }

    [Fact]
    public void NoStrategyForTheFormatVersion_ReturnsTheSameAssetErrorAsTheSchemaFileMediator()
    {
        var result = NewMediator(strategies: []).Verify("book.xlsx", Syn);

        result.Outcome.Should().Be(WorksheetStructureOutcome.AssetError);
        result.AssetErrorReason.Should().Be("Unsupported schemaFormatVersion 1 for syn-v01.");
    }
}
