namespace CascKit;

/// <summary>What happened to the single entry a progress report or <see cref="FileOperationEventArgs"/>
/// is about.</summary>
public enum OperationOutcome
{
    /// <summary>The entry was successfully extracted, packed, or unpacked (or, under a dry run,
    /// would have been).</summary>
    Succeeded,

    /// <summary>The entry was left alone - already existed, or its data wasn't available.</summary>
    Skipped,

    /// <summary>The entry failed.</summary>
    Failed,
}

/// <summary>Aggregate progress, reported once per entry as <see cref="CascStorage.Extract"/>,
/// <see cref="PackArchive.Pack"/>, or <see cref="PackArchive.Unpack"/> processes it, via the
/// optional <c>IProgress&lt;OperationProgress&gt;</c> parameter on those methods. Callers that
/// only need periodic/aggregate progress (a progress bar) should use this; callers that want a
/// live per-file list should subscribe to the operation's <c>FileProcessed</c> event instead (see
/// <see cref="FileOperationEventArgs"/>) - both are driven from the same per-file completions, so
/// use whichever shape fits, or both together.</summary>
/// <param name="Processed">Entries processed so far (success, skip, or failure all count).</param>
/// <param name="Total">Total entries the operation matched; <paramref name="Processed"/> reaches this at completion.</param>
/// <param name="Succeeded">Entries that succeeded so far.</param>
/// <param name="Skipped">Entries skipped so far.</param>
/// <param name="Failed">Entries that failed so far.</param>
/// <param name="BytesDone">Rough running total of bytes written/read so far.</param>
public sealed record OperationProgress(
    long Processed,
    long Total,
    long Succeeded,
    long Skipped,
    long Failed,
    long BytesDone);

/// <summary>A single entry's outcome, raised via an operation's <c>FileProcessed</c> event.
/// <para>These events are raised from whichever thread completed that entry - when an operation's
/// <c>Jobs</c> option is greater than 1, that means arbitrary worker threads, not necessarily the
/// thread that started the operation. This library has no UI-framework dependency and does not
/// marshal these calls anywhere; a UI subscriber is responsible for dispatching to its own UI
/// thread before touching UI state.</para></summary>
public sealed class FileOperationEventArgs(string path, OperationOutcome outcome, string? detail, long bytes) : EventArgs
{
    /// <summary>The entry's path (extract/pack) or manifest-relative path (unpack).</summary>
    public string Path { get; } = path;

    /// <summary>What happened to it.</summary>
    public OperationOutcome Outcome { get; } = outcome;

    /// <summary>Human-readable detail, set for skips and failures (e.g. "data unavailable",
    /// an exception message); <c>null</c> for an ordinary success.</summary>
    public string? Detail { get; } = detail;

    /// <summary>Bytes written/read for this entry; 0 if it didn't succeed.</summary>
    public long Bytes { get; } = bytes;
}

/// <summary>One entry that failed, as recorded in an operation result's <c>Errors</c> list (the
/// same information that's also appended to that operation's <c>_errors.log</c> on disk).</summary>
/// <param name="Path">The failed entry's path.</param>
/// <param name="Reason">A human-readable reason - an exception message, or a fixed code like
/// <c>"already exists"</c>/<c>"data unavailable"</c>.</param>
public sealed record OperationError(string Path, string Reason);
