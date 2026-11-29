namespace CascKit;

/// <summary>Metadata about an opened <see cref="CascStorage"/>: entry counts and whether names
/// are resolvable. Reading this doesn't require an extract - just <see cref="CascStorage.Open"/>.</summary>
/// <param name="Product">The product code passed to <see cref="CascStorage.Open"/> (or <c>null</c> if auto-detected).</param>
/// <param name="RootEntryCount">Entry count as reported directly by the underlying CascLib root handler.</param>
/// <param name="RootTotalCount">Total entry count (including ones not currently resolvable), as reported by the root handler.</param>
/// <param name="NamesResolved">Whether entries have resolved names/paths - see <see cref="CascStorage.NamesResolved"/>.</param>
/// <param name="FileCount">Number of named files actually present in the built entry tree.</param>
/// <param name="FolderCount">Number of named folders actually present in the built entry tree.</param>
public sealed record StorageInfo(
    string? Product,
    int RootEntryCount,
    int RootTotalCount,
    bool NamesResolved,
    int FileCount,
    int FolderCount);

/// <summary>One product/build row found in a storage's <c>.build.info</c>, as returned by
/// <see cref="CascStorage.ListProducts"/> - usable before calling <see cref="CascStorage.Open"/>
/// at all, e.g. to show a picker when a storage hosts more than one product.</summary>
/// <param name="Product">The product code - pass this to <see cref="CascStorage.Open"/>. Often
/// empty for a single-product storage, meaning <c>Open</c> should be called with <c>product: null</c>.</param>
/// <param name="Branch">The build's branch/region (e.g. a locale code), if present.</param>
/// <param name="Version">The build's version string, if present.</param>
public sealed record StorageProduct(string Product, string? Branch, string? Version);
