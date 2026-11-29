using System.Security.Cryptography;
using CascKit;

namespace CascKit.Tests;

public class PackArchiveTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("casckit-tests-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best-effort cleanup */ }
    }

    private string Dir(string name) => Path.Combine(_root, name);

    /// <summary>Builds a small synthetic directory tree: an empty file, a small text file, a
    /// nested subdirectory file, a larger binary file, and two files with identical content (to
    /// exercise content-addressed dedup).</summary>
    private string CreateSyntheticInput()
    {
        string input = Dir("input");
        Directory.CreateDirectory(Path.Combine(input, "nested", "deeper"));

        File.WriteAllBytes(Path.Combine(input, "empty.bin"), Array.Empty<byte>());
        File.WriteAllText(Path.Combine(input, "hello.txt"), "hello, world");
        File.WriteAllText(Path.Combine(input, "nested", "deeper", "note.txt"), "a nested file");

        byte[] binary = new byte[50_000];
        new Random(7).NextBytes(binary);
        File.WriteAllBytes(Path.Combine(input, "data.bin"), binary);

        // Identical content under two different names/locations - should dedup to one blob.
        File.WriteAllText(Path.Combine(input, "dup1.txt"), "same content twice");
        File.WriteAllText(Path.Combine(input, "nested", "dup2.txt"), "same content twice");

        return input;
    }

    [Fact]
    public async Task PackThenUnpack_RoundTripsByteIdentical()
    {
        string input = CreateSyntheticInput();
        string packDir = Dir("pack");
        string outputDir = Dir("output");

        var archive = new PackArchive();
        var packResult = await archive.PackAsync(input, packDir, new PackOptions());
        Assert.Equal(0, packResult.Failed);
        Assert.Equal(6, packResult.Total); // empty, hello, nested/note, data.bin, dup1, nested/dup2
        Assert.Equal(6, packResult.Packed);

        var unpackResult = await archive.UnpackAsync(packDir, outputDir, new UnpackOptions());
        Assert.Equal(0, unpackResult.Failed);
        Assert.Equal(6, unpackResult.Total);
        Assert.Equal(6, unpackResult.Unpacked);

        foreach (string srcFile in Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(input, srcFile);
            string dstFile = Path.Combine(outputDir, rel);
            Assert.True(File.Exists(dstFile), $"expected {rel} to exist in unpacked output");
            Assert.Equal(File.ReadAllBytes(srcFile), File.ReadAllBytes(dstFile));
        }
    }

    [Fact]
    public async Task Pack_DeduplicatesIdenticalContentToOneBlob()
    {
        string input = CreateSyntheticInput();
        string packDir = Dir("pack");

        var archive = new PackArchive();
        await archive.PackAsync(input, packDir, new PackOptions());

        var manifestLines = File.ReadAllLines(Path.Combine(packDir, "manifest.csv")).Skip(1).ToList();
        var dupLines = manifestLines.Where(l => l.Contains("dup1.txt") || l.Contains("dup2.txt")).ToList();
        Assert.Equal(2, dupLines.Count);

        string hash1 = dupLines[0].Split(';')[1];
        string hash2 = dupLines[1].Split(';')[1];
        Assert.Equal(hash1, hash2);

        // Only one blob file should exist for that shared hash.
        int blobCount = Directory.EnumerateFiles(Path.Combine(packDir, "data"), $"{hash1}.blte", SearchOption.AllDirectories).Count();
        Assert.Equal(1, blobCount);
    }

    [Fact]
    public async Task Pack_ManifestRecordsCorrectPathHashAndSize()
    {
        string input = CreateSyntheticInput();
        string packDir = Dir("pack");

        var archive = new PackArchive();
        await archive.PackAsync(input, packDir, new PackOptions());

        var manifest = File.ReadAllLines(Path.Combine(packDir, "manifest.csv")).Skip(1)
            .Select(l => l.Split(';'))
            .ToDictionary(p => p[0], p => (Hash: p[1], Size: long.Parse(p[2])));

        Assert.True(manifest.ContainsKey("hello.txt"));
        byte[] expectedContent = File.ReadAllBytes(Path.Combine(input, "hello.txt"));
        Assert.Equal(expectedContent.Length, manifest["hello.txt"].Size);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(expectedContent)), manifest["hello.txt"].Hash);

        // Paths are stored with forward slashes for portability, even on Windows.
        Assert.True(manifest.ContainsKey("nested/deeper/note.txt"));

        // An empty file still gets a real (well-known) SHA-256 hash and a zero-byte blob.
        Assert.True(manifest.ContainsKey("empty.bin"));
        Assert.Equal(0, manifest["empty.bin"].Size);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Array.Empty<byte>())), manifest["empty.bin"].Hash);
    }

    [Fact]
    public async Task PackAsync_ReportsProgressAndFileProcessedEvents()
    {
        string input = CreateSyntheticInput();
        string packDir = Dir("pack");

        var archive = new PackArchive();
        var progressReports = new List<OperationProgress>();
        var fileEvents = new List<FileOperationEventArgs>();
        var progress = new RecordingProgress<OperationProgress>(progressReports);
        archive.FileProcessed += (_, e) => { lock (fileEvents) fileEvents.Add(e); };

        var result = await archive.PackAsync(input, packDir, new PackOptions(Jobs: 1), progress);

        Assert.Equal(6, result.Packed);
        Assert.NotEmpty(progressReports);
        var last = progressReports[^1];
        Assert.Equal(6, last.Processed);
        Assert.Equal(6, last.Total);
        Assert.Equal(6, last.Succeeded);
        Assert.Equal(0, last.Failed);

        Assert.Equal(6, fileEvents.Count);
        Assert.All(fileEvents, e => Assert.Equal(OperationOutcome.Succeeded, e.Outcome));
        var relPaths = Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(input, f))
            .ToHashSet();
        Assert.Equal(relPaths, fileEvents.Select(e => e.Path).ToHashSet());
    }

    [Fact]
    public async Task UnpackAsync_ReportsProgressAndFileProcessedEvents()
    {
        string input = CreateSyntheticInput();
        string packDir = Dir("pack");
        string outputDir = Dir("output");

        var archive = new PackArchive();
        await archive.PackAsync(input, packDir, new PackOptions());

        var fileEvents = new List<FileOperationEventArgs>();
        archive.FileProcessed += (_, e) => { lock (fileEvents) fileEvents.Add(e); };
        var result = await archive.UnpackAsync(packDir, outputDir, new UnpackOptions(Jobs: 1));

        Assert.Equal(6, result.Unpacked);
        Assert.Equal(6, fileEvents.Count);
        Assert.All(fileEvents, e => Assert.Equal(OperationOutcome.Succeeded, e.Outcome));
    }

    [Fact]
    public async Task PackAsync_CancellationStopsBeforeProcessingEveryFile()
    {
        // Enough files, processed one at a time (Jobs: 1), that cancelling partway through is
        // deterministic: we cancel from inside the progress callback once a known number of
        // files have been processed, and assert strictly fewer than the full set completed.
        string input = Dir("input");
        Directory.CreateDirectory(input);
        const int totalFiles = 20;
        for (int i = 0; i < totalFiles; i++)
        {
            File.WriteAllText(Path.Combine(input, $"file{i:D2}.txt"), $"content {i}");
        }
        string packDir = Dir("pack");

        using var cts = new CancellationTokenSource();
        var archive = new PackArchive();
        var progress = new CancelAfterNProgress<OperationProgress>(cts, cancelAfter: 5);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => archive.PackAsync(input, packDir, new PackOptions(Jobs: 1), progress, cts.Token));

        int blobsWritten = Directory.Exists(Path.Combine(packDir, "data"))
            ? Directory.EnumerateFiles(Path.Combine(packDir, "data"), "*.blte", SearchOption.AllDirectories).Count()
            : 0;

        Assert.True(blobsWritten > 0, "expected at least one file to have been packed before cancellation");
        Assert.True(blobsWritten < totalFiles, "expected cancellation to stop before all files were packed");
    }

    private sealed class RecordingProgress<T>(List<T> sink) : IProgress<T>
    {
        public void Report(T value) { lock (sink) sink.Add(value); }
    }

    private sealed class CancelAfterNProgress<T>(CancellationTokenSource cts, int cancelAfter) : IProgress<T>
    {
        private int _count;

        public void Report(T value)
        {
            if (Interlocked.Increment(ref _count) >= cancelAfter)
            {
                cts.Cancel();
            }
        }
    }
}
