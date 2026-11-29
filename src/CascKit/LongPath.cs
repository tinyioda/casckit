using System.Runtime.InteropServices;

namespace CascKit;

/// <summary>Helper for working around Windows' 260-character <c>MAX_PATH</c> limit, which CASC
/// trees and content-addressed archives routinely exceed once nested a few levels deep.</summary>
public static class LongPath
{
    /// <summary>Prefixes a path with <c>\\?\</c> (or <c>\\?\UNC\</c> for a network path) on
    /// Windows, so it bypasses <c>MAX_PATH</c>. No-op on macOS/Linux, which have no such limit.</summary>
    public static string Resolve(string path)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return path;
        }

        string full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return full;
        }

        return full.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + full[2..]
            : @"\\?\" + full;
    }
}
