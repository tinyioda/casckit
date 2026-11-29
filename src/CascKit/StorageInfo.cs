namespace CascKit;

/// <summary>Metadata about an opened <see cref="CascStorage"/>: entry counts and whether names
/// are resolvable. Reading this doesn't require an extract - just <see cref="CascStorage.Open"/>.</summary>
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
public sealed record StorageProduct(string Product, string? Branch, string? Version);
