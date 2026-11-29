namespace CascKit;

/// <summary>Options for <see cref="CascStorage.Extract"/>/<see cref="CascStorage.ExtractAsync"/>.</summary>
public sealed record ExtractOptions(
    string Mask = "*",
    OnMissingPolicy OnMissing = OnMissingPolicy.Skip,
    ExistingPolicy Existing = ExistingPolicy.Skip,
    bool DryRun = false,
    int Jobs = 1);

/// <summary>Result of a completed extract call. <see cref="Errors"/> and <see cref="SkippedPaths"/>
/// hold the same information that's also appended to <c>_errors.log</c>/<c>_skipped.log</c> in the
/// output directory, as structured data a caller (e.g. a UI binding to a results list) can use
/// directly instead of re-parsing those files.</summary>
public sealed record ExtractResult(
    long Total,
    long Extracted,
    long Skipped,
    long Failed,
    long BytesDone,
    TimeSpan Duration,
    IReadOnlyList<OperationError> Errors,
    IReadOnlyList<string> SkippedPaths);
