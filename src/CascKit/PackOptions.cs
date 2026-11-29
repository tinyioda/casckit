namespace CascKit;

/// <summary>Options for <see cref="PackArchive.Pack"/>/<see cref="PackArchive.PackAsync"/>.</summary>
public sealed record PackOptions(
    string Mask = "*",
    ExistingPolicy Existing = ExistingPolicy.Skip,
    int Jobs = 1);

/// <summary>Result of a completed pack call. <see cref="Errors"/> holds the same information
/// that's also appended to <c>_errors.log</c> in the output directory.</summary>
public sealed record PackResult(
    long Total,
    long Packed,
    long Failed,
    TimeSpan Duration,
    IReadOnlyList<OperationError> Errors);

/// <summary>Options for <see cref="PackArchive.Unpack"/>/<see cref="PackArchive.UnpackAsync"/>.</summary>
public sealed record UnpackOptions(
    string Mask = "*",
    ExistingPolicy Existing = ExistingPolicy.Skip,
    int Jobs = 1);

/// <summary>Result of a completed unpack call. <see cref="Errors"/> holds the same information
/// that's also appended to <c>_errors.log</c> in the output directory.</summary>
public sealed record UnpackResult(
    long Total,
    long Unpacked,
    long Skipped,
    long Failed,
    TimeSpan Duration,
    IReadOnlyList<OperationError> Errors);
