namespace CascKit;

/// <summary>Options for <see cref="CascStorage.Extract"/>/<see cref="CascStorage.ExtractAsync"/>.</summary>
/// <param name="Mask">Wildcard filter (<c>*</c>/<c>?</c>) applied to each entry's full relative path.</param>
/// <param name="OnMissing">What to do when an entry is indexed but its data isn't actually
/// available locally (e.g. an uninstalled optional component).</param>
/// <param name="Existing">What to do when the destination file already exists.</param>
/// <param name="DryRun">If <c>true</c>, scan and report what would be extracted without writing
/// any files.</param>
/// <param name="Jobs">Number of entries to process concurrently. <c>1</c> processes sequentially
/// on the calling thread/task.</param>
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
/// <param name="Total">Number of entries matched by the mask.</param>
/// <param name="Extracted">Number successfully extracted (or, under <see cref="ExtractOptions.DryRun"/>, that would have been).</param>
/// <param name="Skipped">Number skipped (already existed, under a skip policy; or data unavailable, under a skip policy).</param>
/// <param name="Failed">Number that failed (a real I/O error, or a fail policy being hit).</param>
/// <param name="BytesDone">Rough total bytes written (or, under a dry run, that would have been).</param>
/// <param name="Duration">Wall-clock time the call took.</param>
/// <param name="Errors">One entry per failure, with a human-readable reason.</param>
/// <param name="SkippedPaths">One entry per skipped path.</param>
public sealed record ExtractResult(
    long Total,
    long Extracted,
    long Skipped,
    long Failed,
    long BytesDone,
    TimeSpan Duration,
    IReadOnlyList<OperationError> Errors,
    IReadOnlyList<string> SkippedPaths);
