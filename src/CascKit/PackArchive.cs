using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CascKit;

/// <summary>
/// Reads and writes cascctl's own pack format: a plain folder of files turned into a
/// content-addressed archive (<c>data/&lt;hash[0..2]&gt;/&lt;hash&gt;.blte</c> blobs plus a flat
/// <c>manifest.csv</c>), round-trippable via <see cref="Unpack"/>.
///
/// <para><b>This is deliberately not a real CASC writer.</b> A real CASC storage also needs a
/// root/encoding/index layer that varies per hosting product and isn't publicly documented or
/// implemented by any known open-source project (including the CascLib dependency this library
/// itself only reads with, never writes) - producing something that merely *resembles* one but
/// isn't readable by real CASC tooling would be worse than not having the feature at all. This
/// format instead reuses real BLTE block encoding (see <see cref="Blte"/>) for its blobs, but is
/// its own simple, honestly-documented, round-trip-correct archive shape that only this library
/// (or cascctl) reads back - not a real CASC storage.</para>
/// </summary>
public sealed class PackArchive
{
    private const string MarkerFileName = "cascctl-pack.txt";
    private const string ManifestFileName = "manifest.csv";

    private readonly ILogger _logger;

    /// <summary>Creates a new pack/unpack session.</summary>
    /// <param name="logger">Optional diagnostic sink. Never required - this type never writes to
    /// <see cref="Console"/> on its own.</param>
    public PackArchive(ILogger? logger = null) => _logger = logger ?? NullLogger.Instance;

    /// <summary>Raised once per file during <see cref="Pack"/>/<see cref="Unpack"/> (and their
    /// async forms). May fire from a background worker thread - see <see cref="FileOperationEventArgs"/>.</summary>
    public event EventHandler<FileOperationEventArgs>? FileProcessed;

    /// <summary>Packs every file under <paramref name="inputDir"/> matching <paramref name="options"/>'s
    /// mask into a content-addressed archive at <paramref name="outputDir"/>.</summary>
    public PackResult Pack(string inputDir, string outputDir, PackOptions options, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        if (!Directory.Exists(inputDir))
        {
            throw new DirectoryNotFoundException($"Input directory not found: {inputDir}");
        }

        var stopwatch = Stopwatch.StartNew();
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(Path.Combine(outputDir, "data"));
        File.WriteAllText(Path.Combine(outputDir, MarkerFileName),
            "This is a cascctl pack - cascctl's own archive format, not a real CASC storage.\n" +
            "Read it back with: cascctl unpack <this directory> <output directory>\n");

        var maskRegex = Glob.ToRegex(options.Mask);
        var files = Directory.EnumerateFiles(inputDir, "*", SearchOption.AllDirectories)
            .Select(f => (Full: f, Rel: Path.GetRelativePath(inputDir, f)))
            .Where(f => maskRegex.IsMatch(f.Rel))
            .ToList();

        _logger.LogDebug("Pack: {Total} files matched mask {Mask}", files.Count, options.Mask);

        var knownDirs = new ConcurrentDictionary<string, bool>();
        var manifestLines = new ConcurrentQueue<string>();
        var errors = new ConcurrentQueue<OperationError>();
        long packed = 0, failed = 0, processed = 0;
        var errLock = new object();
        using var errLog = new StreamWriter(Path.Combine(outputDir, "_errors.log"), append: true) { AutoFlush = false };

        void ProcessOne((string Full, string Rel) file)
        {
            ct.ThrowIfCancellationRequested();
            OperationOutcome outcome;
            string? detail = null;
            long bytes = 0;
            try
            {
                byte[] content = File.ReadAllBytes(file.Full);
                bytes = content.Length;
                string hash = Convert.ToHexStringLower(SHA256.HashData(content));
                string blobDir = Path.Combine(outputDir, "data", hash[..2]);
                string blobPath = Path.Combine(blobDir, hash + ".blte");

                knownDirs.GetOrAdd(blobDir, d => { Directory.CreateDirectory(d); return true; });

                // Blobs are addressed by content hash, so a blob that already exists is - by
                // construction - already the right content; "skip" is always correct here (never
                // stale data to worry about), unlike extract's existing-file check.
                if (options.Existing == ExistingPolicy.Overwrite || !File.Exists(blobPath))
                {
                    using var outFile = File.Create(blobPath);
                    Blte.Encode(content, outFile);
                }

                manifestLines.Enqueue($"{file.Rel.Replace('\\', '/')};{hash};{content.Length}");
                Interlocked.Increment(ref packed);
                outcome = OperationOutcome.Succeeded;
            }
            catch (Exception ex)
            {
                detail = $"{ex.GetType().Name}: {ex.Message}";
                lock (errLock) { errLog.WriteLine($"{file.Rel}\t{detail}"); }
                Interlocked.Increment(ref failed);
                outcome = OperationOutcome.Failed;
                errors.Enqueue(new OperationError(file.Rel, detail));
            }

            long p = Interlocked.Increment(ref processed);
            progress?.Report(new OperationProgress(p, files.Count, Interlocked.Read(ref packed), 0, Interlocked.Read(ref failed), 0));
            FileProcessed?.Invoke(this, new FileOperationEventArgs(file.Rel, outcome, detail, bytes));
        }

        if (options.Jobs <= 1)
        {
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                ProcessOne(file);
            }
        }
        else
        {
            Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = options.Jobs, CancellationToken = ct }, ProcessOne);
        }

        string manifestPath = Path.Combine(outputDir, ManifestFileName);
        bool manifestExisted = File.Exists(manifestPath);
        using (var manifest = new StreamWriter(manifestPath, append: manifestExisted))
        {
            if (!manifestExisted) { manifest.WriteLine("path;hash;size"); }
            foreach (var line in manifestLines) { manifest.WriteLine(line); }
        }

        errLog.Flush();
        return new PackResult(files.Count, packed, failed, stopwatch.Elapsed, errors.ToArray());
    }

    /// <summary>Async wrapper for <see cref="Pack"/>, observing <paramref name="ct"/> inside the
    /// per-file work loop.</summary>
    public Task<PackResult> PackAsync(string inputDir, string outputDir, PackOptions options, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        => Task.Run(() => Pack(inputDir, outputDir, options, progress, ct), ct);

    /// <summary>Reads a pack produced by <see cref="Pack"/> back out to plain files at
    /// <paramref name="outputDir"/>, restoring their original relative paths.</summary>
    public UnpackResult Unpack(string packDir, string outputDir, UnpackOptions options, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        string manifestPath = Path.Combine(packDir, ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException($"Not a cascctl pack (missing {ManifestFileName}): {packDir}");
        }

        var stopwatch = Stopwatch.StartNew();
        var maskRegex = Glob.ToRegex(options.Mask);
        var entries = new List<(string Path, string Hash, long Size)>();
        foreach (var line in File.ReadLines(manifestPath).Skip(1))
        {
            if (line.Length == 0) continue;
            var parts = line.Split(';');
            if (parts.Length != 3) continue;
            string relPath = parts[0].Replace('/', Path.DirectorySeparatorChar);
            if (!maskRegex.IsMatch(relPath)) continue;
            entries.Add((relPath, parts[1], long.Parse(parts[2])));
        }

        _logger.LogDebug("Unpack: {Total} entries matched mask {Mask}", entries.Count, options.Mask);

        Directory.CreateDirectory(outputDir);
        using var errLog = new StreamWriter(Path.Combine(outputDir, "_errors.log"), append: true) { AutoFlush = false };
        var errLock = new object();
        var errors = new ConcurrentQueue<OperationError>();
        var knownDirs = new ConcurrentDictionary<string, bool>();

        long extracted = 0, skipped = 0, failed = 0, processed = 0;

        void ProcessOne((string Path, string Hash, long Size) entry)
        {
            ct.ThrowIfCancellationRequested();
            string outPath = LongPath.Resolve(Path.Combine(outputDir, entry.Path));
            OperationOutcome outcome;
            string? detail = null;
            long bytes = 0;

            if (options.Existing != ExistingPolicy.Overwrite && File.Exists(outPath))
            {
                if (options.Existing == ExistingPolicy.Skip)
                {
                    Interlocked.Increment(ref skipped);
                    outcome = OperationOutcome.Skipped;
                    detail = "already exists";
                }
                else
                {
                    detail = "already exists";
                    lock (errLock) { errLog.WriteLine($"{entry.Path}\tALREADY_EXISTS"); }
                    Interlocked.Increment(ref failed);
                    outcome = OperationOutcome.Failed;
                    errors.Enqueue(new OperationError(entry.Path, detail));
                }
            }
            else
            {
                try
                {
                    string blobPath = Path.Combine(packDir, "data", entry.Hash[..2], entry.Hash + ".blte");
                    using var blteFile = File.OpenRead(blobPath);
                    byte[] content = Blte.Decode(blteFile);

                    string? dir = Path.GetDirectoryName(outPath);
                    if (dir is { Length: > 0 })
                    {
                        knownDirs.GetOrAdd(dir, d => { Directory.CreateDirectory(d); return true; });
                    }

                    File.WriteAllBytes(outPath, content);
                    bytes = content.Length;
                    Interlocked.Increment(ref extracted);
                    outcome = OperationOutcome.Succeeded;
                }
                catch (Exception ex)
                {
                    detail = $"{ex.GetType().Name}: {ex.Message}";
                    lock (errLock) { errLog.WriteLine($"{entry.Path}\t{detail}"); }
                    Interlocked.Increment(ref failed);
                    outcome = OperationOutcome.Failed;
                    errors.Enqueue(new OperationError(entry.Path, detail));
                }
            }

            long p = Interlocked.Increment(ref processed);
            progress?.Report(new OperationProgress(p, entries.Count, Interlocked.Read(ref extracted), Interlocked.Read(ref skipped), Interlocked.Read(ref failed), 0));
            FileProcessed?.Invoke(this, new FileOperationEventArgs(entry.Path, outcome, detail, bytes));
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
        return new UnpackResult(entries.Count, extracted, skipped, failed, stopwatch.Elapsed, errors.ToArray());
    }

    /// <summary>Async wrapper for <see cref="Unpack"/>, observing <paramref name="ct"/> inside the
    /// per-file work loop.</summary>
    public Task<UnpackResult> UnpackAsync(string packDir, string outputDir, UnpackOptions options, IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
        => Task.Run(() => Unpack(packDir, outputDir, options, progress, ct), ct);
}
