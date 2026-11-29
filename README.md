# CascKit

A pure-managed .NET library for reading CASC-format storage - the content-addressed storage
container format used by various applications to ship large, patchable asset sets. CascKit opens
a storage, enumerates its entries, extracts files, and reads/writes a simple pack/unpack archive
format of its own - all with a clean, async-friendly, CLI-agnostic API that's equally usable from
a console tool, a background service, or a GUI.

It is the engine behind [cascctl](https://github.com/tinyioda/cascctl), a command-line tool for
the same format, but has no dependency on `System.CommandLine`, never calls `Console.Write*`, and
has no argument-parsing code of its own - it's a plain class library.

## What is CASC storage?

CASC storage is a directory (typically containing a `.build.info` file and a `Data` subfolder)
holding content-addressed, encoded/compressed file data, plus a "root" index mapping names or
numeric IDs to that data. Two broad root shapes exist:

- **Self-describing roots** embed their own name database inside the storage - no extra input
  needed.
- **ID-indexed roots** only know files by a numeric ID; recovering human-readable paths needs an
  external *listfile* (a simple `id;path/to/file.ext` CSV).

## Installing

There's no published package feed yet. For now, add a project reference to a sibling checkout:

```
git clone https://github.com/tinyioda/casckit.git
dotnet add reference ../casckit/src/CascKit/CascKit.csproj
```

A `.nupkg` is also attached to every [GitHub Release](https://github.com/tinyioda/casckit/releases)
(see **Releases** below) if you'd rather install it as a local package than add a sibling
checkout - add it as a local NuGet source, or just unzip it and copy the DLL out.
(Future: published to a real feed, once cascctl's own `ProjectReference` can switch to a
`PackageReference` without needing the consumer to authenticate against it - see **Releases**.)

## Development / running the tests

```sh
git clone https://github.com/tinyioda/casckit.git
cd casckit
dotnet test
```

`dotnet test` runs the full `CascKit.Tests` suite (xUnit) from the repo root via `CascKit.slnx`.
Everything in it is self-contained - no real CASC storage is bundled or required. The one thing
that genuinely can't be unit-tested without one (`CascStorage.Open`/`GetInfo`, which need a real
`CASCHandler.OpenLocalStorage` call against genuine encoded data) is left explicitly `Skip`-marked
with a reason, rather than faked.

## Releases

Every push to `main` (i.e. every merged PR) automatically creates a
[GitHub Release](https://github.com/tinyioda/casckit/releases), tagged `v0.1.<N>` where `N` is
that release workflow run's auto-incrementing GitHub Actions run number - always increasing, never
reused, no manual version bumping. This is a simple placeholder scheme while the API is still
settling; it'll move to real semantic versioning once there's a 1.0 to version against. Each
release runs the full test suite first and attaches the `dotnet pack` output (`.nupkg`) as a
release asset (see `.github/workflows/release.yml`).

Publishing to a real NuGet feed (GitHub Packages or nuget.org) was considered for this release
automation but deliberately skipped for now: GitHub Packages' NuGet feed requires every puller -
including cascctl's own CI and any other consumer - to authenticate even for a public, read-only
pull, which is worse than the current sibling-checkout `ProjectReference` for anyone just trying to
build the thing; nuget.org publishing needs an account and API key this automation doesn't have.
The `.nupkg` release asset above is the practical middle ground until one of those is worth the
setup.

## Dependencies

- [CascLib](https://github.com/WoW-Tools/CascLib) by TOM_RUS - the underlying pure-managed CASC
  reader. CascKit only reads with it; CascLib itself has no write/encode support, which is why
  `PackArchive` exists as its own thing (see below).
- `Microsoft.Extensions.Logging.Abstractions` - for the optional `ILogger` diagnostic sink. This
  is the lightweight abstractions package only; CascKit never takes a dependency on a concrete
  logging provider, console or otherwise.

## Quick start

```csharp
using CascKit;

var storage = await CascStorage.OpenAsync(@"C:\MyStorage");

var result = await storage.ExtractAsync(
    @"C:\output",
    new ExtractOptions(Mask: "*.txt", Jobs: 8));

Console.WriteLine($"Extracted {result.Extracted} of {result.Total} in {result.Duration}");
```

## Opening a storage

```csharp
var storage = await CascStorage.OpenAsync(
    storagePath: @"C:\MyStorage",
    product: null,       // null auto-detects for a single-product storage
    listFile: null);      // only needed for an ID-indexed root
```

Storage that hosts more than one product under a shared `Data` folder needs an explicit `product`
code. You can inspect what's available *before* opening anything:

```csharp
foreach (var p in CascStorage.ListProducts(@"C:\MyStorage"))
{
    Console.WriteLine($"{p.Product} (branch {p.Branch}, version {p.Version})");
}
```

Once open, `GetInfo()`/`GetInfoAsync()` gives entry counts and whether names resolved - again,
without starting an extract:

```csharp
var info = await storage.GetInfoAsync();
Console.WriteLine($"{info.FileCount} files in {info.FolderCount} folders, names resolved: {info.NamesResolved}");
```

`storage.Handler` (the underlying CascLib `CASCHandler`) and `storage.Root` (the built entry tree)
are both exposed directly, so anything CascLib itself supports is reachable without CascKit having
to re-wrap every method.

## Enumerating entries

```csharp
// in-memory, if you want the whole list
var all = storage.Walk().ToList();

// or streamed, e.g. to start showing results in a UI before the whole tree is read
await foreach (var (path, file) in storage.WalkAsync(cancellationToken))
{
    Console.WriteLine(path);
}
```

## Extracting, with progress and per-file events

Extract methods report progress two ways, and you can use either or both:

- An `IProgress<OperationProgress>` parameter for aggregate running totals (processed/succeeded/
  skipped/failed/bytes) - good for a progress bar.
- A `FileProcessed` event for a per-file outcome - good for a live scrolling results list.

```csharp
var progress = new Progress<OperationProgress>(p =>
    Console.WriteLine($"{p.Processed}/{p.Total} ({p.Succeeded} ok, {p.Failed} failed)"));

storage.FileProcessed += (_, e) =>
    Console.WriteLine($"{e.Outcome}: {e.Path}" + (e.Detail is null ? "" : $" ({e.Detail})"));

var result = await storage.ExtractAsync(
    @"C:\output",
    new ExtractOptions(Mask: "*.dat", OnMissing: OnMissingPolicy.Skip, Existing: ExistingPolicy.Skip, Jobs: 8),
    progress);

// result.Errors and result.SkippedPaths carry the same detail that's also appended to
// _errors.log/_skipped.log in the output directory, as data instead of files to re-parse.
```

**Threading note:** when `Jobs > 1`, both `progress.Report(...)` and `FileProcessed` fire from
whichever background worker thread finished that entry - not necessarily the thread that started
the operation. CascKit has no UI-framework dependency and does not marshal these calls anywhere;
a UI consumer is responsible for dispatching to its own UI thread (e.g. a WPF/Avalonia dispatcher,
or a `SynchronizationContext.Post`) before touching UI state from inside a handler.

## Cancellation

Every async operation accepts a `CancellationToken` that's actually observed inside the per-file
work loop - via `Parallel.ForEach`'s own `CancellationToken` when `Jobs > 1`, or a per-entry check
otherwise - so cancelling stops further entries from starting promptly, not just at the start:

```csharp
using var cts = new CancellationTokenSource();
cts.CancelAfter(TimeSpan.FromSeconds(30));
try
{
    await storage.ExtractAsync(@"C:\output", options, ct: cts.Token);
}
catch (OperationCanceledException)
{
    Console.WriteLine("Extraction cancelled.");
}
```

An entry that's already mid-copy still finishes (or fails) rather than being torn mid-write.

## Logging

CascKit never writes to `Console` on its own. Pass a standard `Microsoft.Extensions.Logging.ILogger`
to `CascStorage.Open`/`OpenAsync` or the `PackArchive` constructor if you want its (`Debug`/`Trace`
level) diagnostic messages - route them into your own log viewer, a file, or nothing at all:

```csharp
using Microsoft.Extensions.Logging;

using var loggerFactory = LoggerFactory.Create(b => b.AddConsole());
ILogger logger = loggerFactory.CreateLogger("CascKit");

var storage = await CascStorage.OpenAsync(@"C:\MyStorage", logger: logger);
```

cascctl's own console output is built as a thin adapter over this `ILogger` contract, not a
separate parallel logging system.

## Pack / unpack: a non-CASC archive format

`PackArchive` is a *different* format: a plain folder of files turned into a content-addressed
archive (`data/<hash[0..2]>/<hash>.blte` blobs, SHA-256-addressed, plus a flat `manifest.csv`),
round-trippable with `Unpack`.

**This is deliberately not a real CASC writer.** A real CASC storage also needs a root/encoding/
index layer that varies per hosting product and isn't publicly documented or implemented by any
known open-source project (including CascLib, which this library only ever reads with) - producing
something that merely *resembles* a real CASC storage but isn't readable by real CASC tooling
would be worse than not having the feature. `PackArchive` instead reuses real BLTE block encoding
(see `Blte`) for its blobs, but is its own simple, honestly-documented, round-trip-correct archive
shape that only CascKit (or cascctl) reads back.

```csharp
var archive = new PackArchive();
archive.FileProcessed += (_, e) => Console.WriteLine($"{e.Outcome}: {e.Path}");

var packed = await archive.PackAsync(@"C:\input", @"C:\mypack", new PackOptions(Jobs: 8));
var unpacked = await archive.UnpackAsync(@"C:\mypack", @"C:\output", new UnpackOptions(Jobs: 8));
```

## Other utilities

- `Blte` - encode/decode the BLTE block container format (the content-encoding layer inside real
  CASC storage, beneath the much harder per-title root/encoding/index layer). Decoding uses
  CascLib's own `BLTEStream`; encoding is implemented from scratch since CascLib has no writer.
- `Glob.ToRegex(pattern)` - compiles a `*`/`?` wildcard mask into a matching `Regex`.
- `LongPath.Resolve(path)` - Windows `MAX_PATH` long-path prefixing (no-op elsewhere).

## License

MIT - see [LICENSE](LICENSE).
