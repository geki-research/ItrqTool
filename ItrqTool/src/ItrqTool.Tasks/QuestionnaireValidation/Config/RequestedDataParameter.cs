namespace ItrqTool.Tasks.QuestionnaireValidation.Config;

/// <summary>
/// The <c>requestedDataNotApplicable</c> node parameter of every validation task: the text a finding
/// carries in its <c>RequestedData</c> field when that field does not apply. It does not apply when the
/// sheet has no requested-type column (CLQ, RLE) or when the finding is not about one question
/// (structure, identity-gate and config findings). Optional; absent means <see cref="Default"/>.
/// </summary>
/// <remarks>
/// Findings that DO apply (GD and RLQ question or answer findings) carry the source sheet's
/// requested-type cell as-is, so a blank requested type stays blank and never becomes this text.
/// </remarks>
public static class RequestedDataParameter
{
    public const string Key = "requestedDataNotApplicable";

    public const string Default = "N/A";

    /// <summary>
    /// Reads the parameter from <paramref name="parameters"/>: absent → <see cref="Default"/>;
    /// present → the value, trimmed.
    /// </summary>
    public static string Read(IReadOnlyDictionary<string, string> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        return parameters.TryGetValue(Key, out var raw) && raw is not null
            ? raw.Trim()
            : Default;
    }
}
