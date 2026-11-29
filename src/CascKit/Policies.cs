namespace CascKit;

/// <summary>What to do when an entry is indexed but its data isn't actually available locally
/// (e.g. an uninstalled optional component).</summary>
public enum OnMissingPolicy
{
    /// <summary>Record it as skipped and continue.</summary>
    Skip,

    /// <summary>Record it as a failure.</summary>
    Fail,
}

/// <summary>What to do when a destination file (or content blob, for <see cref="PackOptions"/>)
/// already exists.</summary>
public enum ExistingPolicy
{
    /// <summary>Leave the existing file alone.</summary>
    Skip,

    /// <summary>Replace the existing file.</summary>
    Overwrite,

    /// <summary>Record it as a failure.</summary>
    Fail,
}
