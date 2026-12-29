namespace ItrqTool.Tasks.QuestionnaireValidation;

using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;  // AlignmentEngine, IAlignmentIdentity
using ItrqTool.Tasks.QuestionnaireValidation.Config;     // CatalogueValidation, ConfigException
using ItrqTool.Tasks.QuestionnaireValidation.Findings;   // FindingCatalogue, FindingEmitter
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;    // QuestionParser, DvPatcher

public static class ValidationPipeline
{
    public static IReadOnlyList<ValidationFinding> Run<T>(
        IExcelStructureReader reader,
        string currentPath,
        string templatePath,
        string previousPath,
        ValidationPipelineProfile<T> profile,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        ICollection<TaskMessage> messages,
        CancellationToken ct)
        where T : class, IAlignmentIdentity
        => Run(reader, currentPath, templatePath, previousPath,
               profile, previousProfile: profile, severityOverrides, messages, ct);

    /// <summary>
    /// <see cref="Run{T}(IExcelStructureReader, string, string, string, ValidationPipelineProfile{T}, IReadOnlyDictionary{string, FindingEvaluation}, ICollection{TaskMessage}, CancellationToken)"/>
    /// with the previous response read in its own geometry: it is read, parsed and DV-patched with
    /// <paramref name="previousProfile"/>'s sheet name, layout, record factory and DV roles (the previous year's
    /// structure file); the current response and the template use <paramref name="profile"/>. Alignment and every
    /// check run with <paramref name="profile"/> only. Passing the same profile twice is the single-profile run.
    /// </summary>
    public static IReadOnlyList<ValidationFinding> Run<T>(
        IExcelStructureReader reader,
        string currentPath,
        string templatePath,
        string previousPath,
        ValidationPipelineProfile<T> profile,
        ValidationPipelineProfile<T> previousProfile,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        ICollection<TaskMessage> messages,
        CancellationToken ct)
        where T : class, IAlignmentIdentity
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(currentPath);
        ArgumentNullException.ThrowIfNull(templatePath);
        ArgumentNullException.ThrowIfNull(previousPath);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(previousProfile);

        // Read rows (×3). Reader exceptions propagate (the task converts to Succeeded:false).
        var currentRows  = reader.ReadRows(currentPath,  profile.SheetName);
        var templateRows = reader.ReadRows(templatePath, profile.SheetName);
        var previousRows = reader.ReadRows(previousPath, previousProfile.SheetName);
        ct.ThrowIfCancellationRequested();

        return Run(reader, currentPath, currentRows, templatePath, templateRows, previousPath, previousRows,
            profile, previousProfile, severityOverrides, messages, ct);
    }

    /// <summary>
    /// The same run on rows the caller has already read (from the profiles' sheets), so a check before the
    /// pipeline does not cost a second read of each workbook. The paths are still needed for the DV patching.
    /// </summary>
    public static IReadOnlyList<ValidationFinding> Run<T>(
        IExcelStructureReader reader,
        string currentPath,
        IReadOnlyList<ExcelRowStructure> currentRows,
        string templatePath,
        IReadOnlyList<ExcelRowStructure> templateRows,
        string previousPath,
        IReadOnlyList<ExcelRowStructure> previousRows,
        ValidationPipelineProfile<T> profile,
        ValidationPipelineProfile<T> previousProfile,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        ICollection<TaskMessage> messages,
        CancellationToken ct)
        where T : class, IAlignmentIdentity
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(currentRows);
        ArgumentNullException.ThrowIfNull(templateRows);
        ArgumentNullException.ThrowIfNull(previousRows);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(previousProfile);
        ArgumentNullException.ThrowIfNull(severityOverrides);
        ArgumentNullException.ThrowIfNull(messages);
        if (previousProfile.DvRoles.Count != profile.DvRoles.Count)
            throw new ArgumentException(
                "The previous profile must declare the same DV roles as the profile.", nameof(previousProfile));

        // Parse (×3).
        var current  = QuestionParser.Parse(currentRows,  profile.Layout,         profile.RecordFactory,         messages, profile.QuestionIdColumn);
        var template = QuestionParser.Parse(templateRows, profile.Layout,         profile.RecordFactory,         messages, profile.QuestionIdColumn);
        var previous = QuestionParser.Parse(previousRows, previousProfile.Layout, previousProfile.RecordFactory, messages, previousProfile.QuestionIdColumn);

        // Patch DV per role per workbook. Patch returns a NEW list — REASSIGN each time.
        //    Same order as before (role by role, current → template → previous); the previous workbook
        //    takes the column of the same-index role of its own profile.
        for (var i = 0; i < profile.DvRoles.Count; i++)
        {
            var (column, applyDv) = profile.DvRoles[i];
            var (previousColumn, previousApplyDv) = previousProfile.DvRoles[i];
            current  = DvPatcher.Patch(reader, currentPath,  profile.SheetName,         column,         current,  applyDv);
            template = DvPatcher.Patch(reader, templatePath, profile.SheetName,         column,         template, applyDv);
            previous = DvPatcher.Patch(reader, previousPath, previousProfile.SheetName, previousColumn, previous, previousApplyDv);
        }

        // 4+. Align-and-check half — shared, IO-free, reusable by multi-row validators.
        return RunFromParsed(current, template, previous, profile, severityOverrides, messages, ct);
    }

    /// <summary>
    /// IO-free align-and-check half of the pipeline: the three already-read,
    /// already-parsed, already-DV-patched question lists flow in, alignment and the
    /// full finding catalogue run, and the combined finding list flows out. Carries no
    /// <see cref="IExcelStructureReader"/> and no file paths — purely the post-DV-patch
    /// steps in their original order. Behaviour is identical to the tail of <see cref="Run{T}"/>.
    /// </summary>
    /// <remarks>
    /// Thin projection of <see cref="RunFromParsedGated{T}"/> to its findings, for callers
    /// (CLQ tasks) that do not consume the identity-integrity halt marker. With a profile
    /// that leaves the gate at its defaults this is byte-identical to the pre-gate body.
    /// </remarks>
    public static IReadOnlyList<ValidationFinding> RunFromParsed<T>(
        IReadOnlyList<T> currentResponse,
        IReadOnlyList<T> emptyTemplate,
        IReadOnlyList<T> previousResponse,
        ValidationPipelineProfile<T> profile,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        ICollection<TaskMessage> messages,
        CancellationToken ct)
        where T : class, IAlignmentIdentity
        => RunFromParsedGated(
            currentResponse, emptyTemplate, previousResponse,
            profile, severityOverrides, messages, ct).Findings;

    /// <summary>
    /// Gated variant of <see cref="RunFromParsed{T}"/> returning the combined findings PLUS
    /// the identity-integrity halt flag. When the profile opts in
    /// (<see cref="ValidationPipelineProfile{T}.HaltOnMalformedKeys"/>) and alignment surfaces
    /// any malformed XrefId key, only the profile's
    /// <see cref="ValidationPipelineProfile{T}.IdentityGateCheck"/> findings are emitted, the
    /// result is marked <c>Halted</c>, and the baseline/extension chain does NOT run. With the
    /// gate off (the default), the chain runs exactly as before and <c>Halted</c> is false.
    /// </summary>
    public static ValidationRunResult RunFromParsedGated<T>(
        IReadOnlyList<T> currentResponse,
        IReadOnlyList<T> emptyTemplate,
        IReadOnlyList<T> previousResponse,
        ValidationPipelineProfile<T> profile,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        ICollection<TaskMessage> messages,
        CancellationToken ct)
        where T : class, IAlignmentIdentity
    {
        ArgumentNullException.ThrowIfNull(currentResponse);
        ArgumentNullException.ThrowIfNull(emptyTemplate);
        ArgumentNullException.ThrowIfNull(previousResponse);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(severityOverrides);
        ArgumentNullException.ThrowIfNull(messages);

        ct.ThrowIfCancellationRequested();

        // 4. Align.
        var alignment = profile.CrossYearByXrefIdOnly
            ? XrefIdOnlyAligner.Align(currentResponse, emptyTemplate, previousResponse)
            : AlignmentEngine.Align(currentResponse, emptyTemplate, previousResponse);

        return RunFromAlignedGated(alignment, profile, severityOverrides, messages, ct);
    }

    /// <summary>
    /// IO-free, pre-aligned check half of the pipeline: a fully-constructed
    /// <see cref="AlignmentResult{T}"/> flows in, the catalogue/gate/baseline/extension
    /// chain runs, and the <see cref="ValidationRunResult"/> flows out. Carries no
    /// question lists and no file paths — purely the post-Align steps in their original
    /// order. Behaviour is identical to the tail of <see cref="RunFromParsedGated{T}"/>.
    /// </summary>
    public static ValidationRunResult RunFromAlignedGated<T>(
        AlignmentResult<T> alignment,
        ValidationPipelineProfile<T> profile,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        ICollection<TaskMessage> messages,
        CancellationToken ct)
        where T : class, IAlignmentIdentity
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(severityOverrides);
        ArgumentNullException.ThrowIfNull(messages);

        ct.ThrowIfCancellationRequested();

        // 5. Catalogue (baseline + extension + gate-check descriptors) → validate overrides → emitter.
        // The gate check's descriptors MUST join the catalogue: RLQ moves MalformedKeyCheck out of
        // Extensions into the gate slot, so without this concat its id would be unregistered and the
        // gate's Emit would throw. On the clean path the descriptor is registered-but-unused (harmless,
        // and a valid override key). For profiles with no gate check (CLQ) nothing is added.
        var allDescriptors = profile.BaselineDescriptors
            .Concat(profile.Extensions.SelectMany(e => e.Descriptors))
            .Concat(profile.IdentityGateCheck?.Descriptors ?? Enumerable.Empty<FindingDescriptor>());
        var catalogue = new FindingCatalogue(allDescriptors);   // throws on duplicate ids

        var unknownKeys = CatalogueValidation.UnknownOverrideKeys(severityOverrides, catalogue);
        if (unknownKeys.Count > 0)
            throw new ConfigException("Unknown SeverityOverrides keys: " + string.Join(", ", unknownKeys));

        var emitter = new FindingEmitter(severityOverrides, catalogue, profile.RequestedDataNotApplicable);

        // ── identity-integrity gate ──
        // Opt-in: when enabled and any malformed key exists in ANY of the three workbooks, emit ONLY
        // the gate-check's malformed-key findings, mark the run halted, and return without running the
        // baseline/extension chain. alignment.MalformedKeys already spans all three workbooks.
        if (profile.HaltOnMalformedKeys && alignment.MalformedKeys.Count > 0)
        {
            var gateFindings = profile.IdentityGateCheck?.Run(alignment, emitter)
                               ?? (IReadOnlyList<ValidationFinding>)[];
            return new ValidationRunResult(gateFindings, Halted: true);
        }

        // 6. Baseline findings first, then each extension's findings in profile order. No dedup.
        var findings = new List<ValidationFinding>(profile.RunBaseline(alignment, emitter));
        foreach (var ext in profile.Extensions)
            findings.AddRange(ext.Run(alignment, emitter));

        return new ValidationRunResult(findings, Halted: false);
    }
}
