using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using CASCLib;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CascKit;

/// <summary>
/// An opened CASC storage: a directory (usually containing a <c>.build.info</c> file and a
/// <c>Data</c> subfolder) holding content-addressed, encoded/compressed file data plus an index
/// ("root") mapping some form of name or ID to that data.
///
/// Two broad root shapes exist. Self-describing roots embed their own name database inside the
/// storage - <see cref="Open"/> resolves these with no extra input. ID-indexed roots only know
/// files by a numeric ID; recovering human-readable paths requires an external listfile (a simple
/// <c>id;path/to/file.ext</c> CSV) passed as its <c>listFile</c> argument to <see cref="Open"/> -
/// without one, <see cref="NamesResolved"/> is <c>false</c> and entries stay addressable only by
/// numeric ID (<see cref="CASCHandler.OpenFile(int)"/> on <see cref="Handler"/>), not by name.
///
/// This type never writes to <see cref="Console"/>. Pass an <see cref="ILogger"/> to <see cref="Open"/>
/// if you want diagnostic messages (what cascctl's own console output is built on); without one,
/// the only observable output is this type's return values, events, and the files an extract
/// writes into its own output directory.
/// </summary>
public sealed class CascStorage
{
    /// <summary>The underlying CascLib handle - exposed directly so callers can do anything the
    /// underlying library supports (open by ID/hash/name, inspect encoding info, etc.) without
    /// this type having to wrap every method.</summary>
    public CASCHandler Handler { get; }

    /// <summary>The storage's root folder, as a navigable tree of named entries.</summary>
    public CASCFolder Root { get; }

    /// <summary>Whether entries have resolved names/paths - <c>false</c> for an ID-indexed root
    /// opened without a listfile.</summary>
    public bool NamesResolved { get; }

    /// <summary>Raised once per entry during <see cref="Extract"/>/<see cref="ExtractAsync"/>.
    /// May fire from a background worker thread - see <see cref="FileOperationEventArgs"/>.</summary>
    public event EventHandler<FileOperationEventArgs>? FileProcessed;

    private readonly ILogger _logger;

    private CascStorage(CASCHandler handler, CASCFolder root, bool namesResolved, ILogger logger)
    {
        Handler = handler;
        Root = root;
        NamesResolved = namesResolved;
        _logger = logger;
    }

    /// <summary>Opens a local CASC storage and builds its full named entry tree.</summary>
    /// <param name="storagePath">Path to the storage root (the folder containing <c>.build.info</c>).</param>
    /// <param name="product">Product code, for storage that hosts multiple products under one
    /// shared <c>Data</c> folder - see <see cref="ListProducts"/>. Pass <c>null</c> to auto-detect
    /// (works for any storage that only hosts one product).</param>
    /// <param name="listFile">Path to an external listfile CSV, for an ID-indexed root. Pass
    /// <c>null</c> if the root is self-describing or names aren't needed.</param>
    /// <param name="logger">Optional diagnostic sink. Never required - this library never writes
    /// to <see cref="Console"/> on its own.</param>
    public static CascStorage Open(string storagePath, string? product = null, string? listFile = null, ILogger? logger = null)
    {
        logger ??= NullLogger.Instance;

        CASCConfig.ThrowOnFileNotFound = false;
        CASCConfig.ThrowOnMissingDecryptionKey = false;
        CASCConfig.ValidateData = false;

        logger.LogDebug("Opening storage: {StoragePath} (product: {Product})", storagePath, product ?? "(auto)");

        // CascLib writes unconditional timing diagnostics straight to Console.Out (a PerfCounter
        // type with no public option to disable it), which would corrupt a caller's own stdout -
        // this library has no business touching Console at all, by design. Swallow it.
        CASCHandler handler;
        TextWriter realOut = Console.Out;
        try
        {
            Console.SetOut(TextWriter.Null);
            handler = CASCHandler.OpenLocalStorage(storagePath, product ?? "", null);
        }
        finally
        {
            Console.SetOut(realOut);
        }

        // LoadListFile() must always be called, even with no caller-supplied listfile: some root
        // formats are self-describing, and this call is what parses the storage's own embedded
        // name database (its `path` argument is ignored entirely in that case). For ID-indexed
        // roots, a real external listfile path is required to resolve any names at all.
        bool namesResolved = true;
        try
        {
            Console.SetOut(TextWriter.Null);
            handler.Root.LoadListFile(listFile ?? string.Empty, null);
        }
        catch (Exception) when (listFile is null)
        {
            namesResolved = false;
        }
        finally
        {
            Console.SetOut(realOut);
        }

        // RootHandlerBase.GetAllEntries() / CreateStorageTree() silently filter by the Locale
        // property, but its setter is `protected`, and CreateStorageTree() itself is `protected`
        // rather than public in this package version (1.0.23). The public SetFlags() helper does
        // both, but only populates correctly for an ID-indexed, locale-based root - it was
        // confirmed to return an empty tree against a self-describing root in testing. Reach both
        // protected members via reflection; this is simply exercising functionality the library
        // already implements but doesn't expose publicly, not working around broken behavior.
        var localeSetter = typeof(RootHandlerBase).GetProperty("Locale")!.GetSetMethod(nonPublic: true)
            ?? throw new MissingMethodException("CASCLib.RootHandlerBase.Locale setter not found");
        localeSetter.Invoke(handler.Root, new object[] { LocaleFlags.All });

        var createTreeMethod = typeof(RootHandlerBase).GetMethod(
            "CreateStorageTree", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingMethodException("CASCLib.RootHandlerBase.CreateStorageTree not found");
        var root = (CASCFolder)createTreeMethod.Invoke(handler.Root, null)!;

        logger.LogDebug("Root entry count: {Count}, names resolved: {NamesResolved}", handler.Root.Count, namesResolved);

        return new CascStorage(handler, root, namesResolved, logger);
    }

    /// <summary>Async wrapper for <see cref="Open"/> - opening is CPU/disk-bound, not naturally
    /// asynchronous, so this just moves the work off the caller's thread via <see cref="Task.Run{TResult}(Func{TResult})"/>.</summary>
    public static Task<CascStorage> OpenAsync(string storagePath, string? product = null, string? listFile = null, ILogger? logger = null, CancellationToken ct = default)
        => Task.Run(() => Open(storagePath, product, listFile, logger), ct);

    /// <summary>Reads the product/build rows out of a storage's <c>.build.info</c> without
    /// opening it - useful to show a picker when a storage might host more than one product
    /// before committing to <see cref="Open"/>. Most storages host exactly one product and this
    /// returns a single entry; an empty <see cref="StorageProduct.Product"/> there means
    /// <see cref="Open"/> should be called with <c>product: null</c> (auto-detect) - it does
    /// <em>not</em> necessarily mean the storage has no product identity at all. A storage can
    /// still require an explicit, non-empty <c>product</c> argument to <see cref="Open"/> even
    /// when this reports an empty column here, if that identifier lives outside <c>.build.info</c>
    /// (observed in practice); this method only ever reflects what's actually in that file.</summary>
    public static IReadOnlyList<StorageProduct> ListProducts(string storagePath)
    {
        string buildInfoPath = Path.Combine(storagePath, ".build.info");
        if (!File.Exists(buildInfoPath))
        {
            return Array.Empty<StorageProduct>();
        }

        using var reader = new StreamReader(buildInfoPath);
        string? headerLine = reader.ReadLine();
        if (headerLine is null)
        {
            return Array.Empty<StorageProduct>();
        }

        // ".build.info" is a simple pipe-delimited table: a header of "Name!TYPE:SIZE" columns,
        // then one pipe-delimited data row per hosted product/build.
        string[] columns = headerLine.Split('|').Select(c => c.Split('!')[0]).ToArray();
        int productCol = Array.IndexOf(columns, "Product");
        int branchCol = Array.IndexOf(columns, "Branch");
        int versionCol = Array.IndexOf(columns, "Version");
        if (productCol < 0)
        {
            return Array.Empty<StorageProduct>();
        }

        var results = new List<StorageProduct>();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length == 0) continue;
            string[] fields = line.Split('|');
            if (fields.Length <= productCol) continue;

            string product = fields[productCol];
            string? branch = branchCol >= 0 && fields.Length > branchCol ? fields[branchCol] : null;
            string? version = versionCol >= 0 && fields.Length > versionCol ? fields[versionCol] : null;
            results.Add(new StorageProduct(product, string.IsNullOrEmpty(branch) ? null : branch, string.IsNullOrEmpty(version) ? null : version));
        }
        return results;
    }

    /// <summary>Flattens the folder tree into a sequence of (path, file) pairs, depth-first.</summary>
    public IEnumerable<(string Path, CASCFile File)> Walk() => Walk(Root);

    /// <summary>Async/streaming form of <see cref="Walk()"/>, for a caller (e.g. a UI) that wants to
    /// start displaying entries before the whole tree has been enumerated, or that wants to
    /// observe <paramref name="ct"/> for a storage large enough that enumeration itself is worth
    /// cancelling.</summary>
    public async IAsyncEnumerable<(string Path, CASCFile File)> WalkAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        int i = 0;
        foreach (var entry in Walk(Root))
        {
            ct.ThrowIfCancellationRequested();
            if (++i % 4096 == 0)
            {
                await Task.Yield();
            }
            yield return entry;
        }
    }

    private static IEnumerable<(string Path, CASCFile File)> Walk(CASCFolder folder)
    {
        foreach (var kvp in folder.Files)
        {
            yield return (kvp.Value.FullName.Replace('/', Path.DirectorySeparatorChar), kvp.Value);
        }

        foreach (var kvp in folder.Folders)
        {
            foreach (var entry in Walk(kvp.Value))
            {
                yield return entry;
            }
        }
    }

    /// <summary>Opens a file by its exact enumerated hash (content/encoding key), not by name, so
    /// the specific variant that was enumerated is the one read back - re-resolving by name can
    /// silently pick a different locale/region copy when multiple entries share a name. Returns
    /// <c>null</c> if the underlying data isn't actually available (common for entries that are
    /// indexed but were never downloaded, e.g. an uninstalled optional component).</summary>
    public Stream? OpenByHash(CASCFile file)
    {
        try
        {
            return Handler.OpenFile(file.Hash);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (Exception) when (Handler.FileExists(file.Hash) is false)
        {
            return null;
        }
    }

    /// <summary>Returns storage metadata: product, entry counts, and whether names are resolvable.
    /// Only needs an open storage, not an extract.</summary>
    public StorageInfo GetInfo(string? product = null)
    {
        int fileCount = 0, folderCount = 0;
        void CountTree(CASCFolder f)
        {
            fileCount += f.Files.Count;
            foreach (var sub in f.Folders.Values)
            {
                folderCount++;
                CountTree(sub);
            }
        }
        CountTree(Root);

        return new StorageInfo(product, Handler.Root.Count, Handler.Root.CountTotal, NamesResolved, fileCount, folderCount);
    }

    /// <summary>Async wrapper for <see cref="GetInfo"/>.</summary>
    public Task<StorageInfo> GetInfoAsync(string? product = null, CancellationToken ct = default)
        => Task.Run(() => GetInfo(product), ct);

    /// <summary>Bulk-extracts files matching <paramref name="options"/>'s mask to <paramref name="outputDir"/>,
    /// preserving their original relative paths. Writes <c>_errors.log</c> and <c>_skipped.log</c>
    /// into <paramref name="outputDir"/> (appended, not overwritten) in addition to returning the
    /// same information in the result. <paramref name="progress"/> and the <see cref="FileProcessed"/>
    /// event both fire once per entry processed - from whichever worker thread processed it, so a
    /// caller that isn't already thread-safe should synchronize inside its handler. Cancelling
    /// <paramref name="ct"/> stops further entries from starting; entries already mid-copy still
    /// finish (or fail) rather than being torn mid-write.</summary>
    public ExtractResult Extract(string outputDir, ExtractOptions options, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        var stopwatch = Stopwatch.StartNew();
        Directory.CreateDirectory(outputDir);
        using var errLog = new StreamWriter(Path.Combine(outputDir, "_errors.log"), append: true) { AutoFlush = false };
        using var skipLog = new StreamWriter(Path.Combine(outputDir, "_skipped.log"), append: true) { AutoFlush = false };
        var logLock = new object();
        var errors = new ConcurrentQueue<OperationError>();
        var skippedPaths = new ConcurrentQueue<string>();

        // CASC trees are typically dominated by a modest number of distinct directories shared
        // across many files; Directory.CreateDirectory() already no-ops quickly when a directory
        // exists, but that's still a filesystem round trip on every single file. Track which
        // output directories are already known to exist so each one only hits the filesystem once.
        // Must be GetOrAdd, not TryAdd-then-create: GetOrAdd only returns once some thread's call
        // to the factory (the actual CreateDirectory) has completed, so every caller is guaranteed
        // the directory exists before it proceeds. TryAdd-then-create races under concurrency - a
        // second thread could see the key added and skip creation before the first thread's
        // CreateDirectory call had actually finished, hitting DirectoryNotFoundException on write.
        var knownDirs = new ConcurrentDictionary<string, bool>();
        void EnsureDirectory(string dir)
        {
            knownDirs.GetOrAdd(dir, d => { Directory.CreateDirectory(d); return true; });
        }

        var maskRegex = Glob.ToRegex(options.Mask);
        var entries = Walk().Where(e => maskRegex.IsMatch(e.Path)).ToList();

        long total = entries.Count, processed = 0, extracted = 0, skipped = 0, failed = 0, bytesDone = 0;
        _logger.LogDebug("Extract: {Total} entries matched mask {Mask}", total, options.Mask);

        void ProcessOne((string Path, CASCFile File) entry)
        {
            ct.ThrowIfCancellationRequested();
            string outPath = LongPath.Resolve(Path.Combine(outputDir, entry.Path));
            OperationOutcome outcome;
            string? detail = null;
            long entryBytes = 0;

            if (!options.DryRun && options.Existing != ExistingPolicy.Overwrite && File.Exists(outPath))
            {
                if (options.Existing == ExistingPolicy.Skip)
                {
                    Interlocked.Increment(ref skipped);
                    outcome = OperationOutcome.Skipped;
                    detail = "already exists";
                    skippedPaths.Enqueue(entry.File.FullName);
                }
                else
                {
                    lock (logLock) { errLog.WriteLine($"{entry.File.FullName}\tALREADY_EXISTS"); }
                    Interlocked.Increment(ref failed);
                    outcome = OperationOutcome.Failed;
                    detail = "already exists";
                    errors.Enqueue(new OperationError(entry.File.FullName, detail));
                }
            }
            else
            {
                Stream? stream = OpenByHash(entry.File);
                if (stream is null)
                {
                    detail = "data unavailable";
                    if (options.OnMissing == OnMissingPolicy.Fail)
                    {
                        lock (logLock) { errLog.WriteLine($"{entry.File.FullName}\tMISSING_DATA"); }
                        Interlocked.Increment(ref failed);
                        outcome = OperationOutcome.Failed;
                        errors.Enqueue(new OperationError(entry.File.FullName, detail));
                    }
                    else
                    {
                        lock (logLock) { skipLog.WriteLine(entry.File.FullName); }
                        Interlocked.Increment(ref skipped);
                        outcome = OperationOutcome.Skipped;
                        skippedPaths.Enqueue(entry.File.FullName);
                    }
                }
                else if (options.DryRun)
                {
                    using (stream)
                    {
                        Interlocked.Increment(ref extracted);
                        try { entryBytes = entry.File.GetSize(Handler); Interlocked.Add(ref bytesDone, entryBytes); } catch { /* best-effort */ }
                        outcome = OperationOutcome.Succeeded;
                    }
                }
                else
                {
                    using (stream)
                    {
                        try
                        {
                            EnsureDirectory(Path.GetDirectoryName(outPath)!);
                            using var outFile = File.Create(outPath, CopyBufferSize);
                            stream.CopyTo(outFile, CopyBufferSize);
                            entryBytes = outFile.Length;
                            Interlocked.Add(ref bytesDone, entryBytes);
                            Interlocked.Increment(ref extracted);
                            outcome = OperationOutcome.Succeeded;
                        }
                        catch (Exception ex)
                        {
                            detail = $"{ex.GetType().Name}: {ex.Message}";
                            lock (logLock) { errLog.WriteLine($"{entry.File.FullName}\t{detail}"); }
                            Interlocked.Increment(ref failed);
                            outcome = OperationOutcome.Failed;
                            errors.Enqueue(new OperationError(entry.File.FullName, detail));
                        }
                    }
                }
            }

            long p = Interlocked.Increment(ref processed);
            progress?.Report(new OperationProgress(p, total, Interlocked.Read(ref extracted), Interlocked.Read(ref skipped), Interlocked.Read(ref failed), Interlocked.Read(ref bytesDone)));
            FileProcessed?.Invoke(this, new FileOperationEventArgs(entry.File.FullName, outcome, detail, entryBytes));
        }

        if (options.Jobs <= 1)
        {
            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                ProcessOne(entry);
            }
        }
        else
        {
            Parallel.ForEach(entries, new ParallelOptions { MaxDegreeOfParallelism = options.Jobs, CancellationToken = ct }, ProcessOne);
        }

        errLog.Flush();
        skipLog.Flush();

        return new ExtractResult(total, extracted, skipped, failed, bytesDone, stopwatch.Elapsed, errors.ToArray(), skippedPaths.ToArray());
    }

    /// <summary>Async wrapper for <see cref="Extract"/>. <paramref name="ct"/> is observed inside
    /// the per-file work loop (via <see cref="ParallelOptions.CancellationToken"/> when <c>Jobs
    /// &gt; 1</c>, or a per-entry check otherwise), so cancelling stops further entries from
    /// starting promptly rather than only refusing to begin.</summary>
    public Task<ExtractResult> ExtractAsync(string outputDir, ExtractOptions options, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        => Task.Run(() => Extract(outputDir, options, progress, ct), ct);

    // Matches a reasonably large chunk size that comfortably amortizes per-call overhead for
    // large files without over-buffering small ones (CopyTo still only reads/writes what's
    // actually available per call). Measured ~2% faster end to end than the BCL's ~80 KiB default
    // against a real 164k-file/~19GB storage.
    private const int CopyBufferSize = 256 * 1024;
}
