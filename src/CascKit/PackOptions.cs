namespace CascKit;

/// <summary>Options for <see cref="PackArchive.Pack"/>/<see cref="PackArchive.PackAsync"/>.</summary>
/// <param name="Mask">Wildcard filter (<c>*</c>/<c>?</c>) applied to each file's path relative to the input directory.</param>
/// <param name="Existing">What to do when a content blob already exists in the destination pack
/// (matched by content hash). <see cref="ExistingPolicy.Fail"/> isn't meaningful here - the same
/// hash always means the same content, so re-writing it is always safe, never an error.</param>
/// <param name="Jobs">Number of files to process concurrently. <c>1</c> processes sequentially on
/// the calling thread/task.</param>
public sealed record PackOptions(
    string Mask = "*",
    ExistingPolicy Existing = ExistingPolicy.Skip,
    int Jobs = 1);

/// <summary>Result of a completed pack call. <see cref="Errors"/> holds the same information
/// that's also appended to <c>_errors.log</c> in the output directory.</summary>
/// <param name="Total">Number of files matched by the mask.</param>
/// <param name="Packed">Number successfully packed (including ones whose blob already existed).</param>
/// <param name="Failed">Number that failed.</param>
/// <param name="Duration">Wall-clock time the call took.</param>
/// <param name="Errors">One entry per failure, with a human-readable reason.</param>
public sealed record PackResult(
    long Total,
    long Packed,
    long Failed,
    TimeSpan Duration,
    IReadOnlyList<OperationError> Errors);

/// <summary>Options for <see cref="PackArchive.Unpack"/>/<see cref="PackArchive.UnpackAsync"/>.</summary>
/// <param name="Mask">Wildcard filter (<c>*</c>/<c>?</c>) applied to each manifest entry's relative path.</param>
/// <param name="Existing">What to do when the destination file already exists.</param>
/// <param name="Jobs">Number of files to process concurrently. <c>1</c> processes sequentially on
/// the calling thread/task.</param>
public sealed record UnpackOptions(
    string Mask = "*",
    ExistingPolicy Existing = ExistingPolicy.Skip,
    int Jobs = 1);

/// <summary>Result of a completed unpack call. <see cref="Errors"/> holds the same information
/// that's also appended to <c>_errors.log</c> in the output directory.</summary>
/// <param name="Total">Number of manifest entries matched by the mask.</param>
/// <param name="Unpacked">Number successfully written out.</param>
/// <param name="Skipped">Number skipped (destination already existed, under a skip policy).</param>
/// <param name="Failed">Number that failed.</param>
/// <param name="Duration">Wall-clock time the call took.</param>
/// <param name="Errors">One entry per failure, with a human-readable reason.</param>
public sealed record UnpackResult(
    long Total,
    long Unpacked,
    long Skipped,
    long Failed,
    TimeSpan Duration,
    IReadOnlyList<OperationError> Errors);
