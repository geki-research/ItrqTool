using ItrqTool.Domain;

namespace ItrqTool.Tasks.WorksheetStructure;

/// <summary>
/// An <see cref="IWorksheetStructureMediator"/> whose schemas are supplied in memory instead of being
/// loaded from <c>schemas/&lt;q&gt;-&lt;v&gt;.structure.json</c>. Used by tasks whose structure file
/// already states the expected headers (GD validation: <c>configs/gd-vNN.json</c>), so the gate checks
/// exactly the headers the task was configured with. Verification is identical to
/// <see cref="WorksheetStructureMediator"/>: same strategy selection, same header addresses, same
/// findings and asset-error texts. Reader/IO exceptions propagate (a broken input file is the task's
/// concern, not an asset error).
/// </summary>
public sealed class InMemoryWorksheetStructureMediator : IWorksheetStructureMediator
{
    private readonly IExcelStructureReader _reader;
    private readonly IReadOnlyList<ISchemaVerificationStrategy> _strategies;
    private readonly IReadOnlyDictionary<WorksheetSchemaRef, WorksheetStructureSchema> _schemas;

    public InMemoryWorksheetStructureMediator(
        IExcelStructureReader reader,
        IEnumerable<ISchemaVerificationStrategy> strategies,
        IReadOnlyDictionary<WorksheetSchemaRef, WorksheetStructureSchema> schemas)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _strategies = (strategies ?? throw new ArgumentNullException(nameof(strategies))).ToList();
        _schemas = schemas ?? throw new ArgumentNullException(nameof(schemas));
    }

    public WorksheetStructureResult Verify(string filePath, WorksheetSchemaRef schema)
    {
        if (!_schemas.TryGetValue(schema, out var loaded))
            return WorksheetStructureResult.AssetError(
                $"No structure definition supplied for {schema.Questionnaire}-{schema.Version}.");

        var strategy = _strategies.SingleOrDefault(s => s.SchemaFormatVersion == loaded.SchemaFormatVersion);
        if (strategy is null)
            return WorksheetStructureResult.AssetError(
                $"Unsupported schemaFormatVersion {loaded.SchemaFormatVersion} " +
                $"for {schema.Questionnaire}-{schema.Version}.");

        var addresses = loaded.Columns
            .Select(c => $"{c.Column}{c.Row ?? loaded.HeaderRow}".ToUpperInvariant())
            .ToList();

        var headerCells = _reader.ReadCells(filePath, loaded.SheetName, addresses);
        return strategy.Verify(loaded, headerCells, filePath);
    }
}
