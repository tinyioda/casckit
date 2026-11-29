using CascKit;

namespace CascKit.Tests;

public class LongPathTests
{
    [Fact]
    public void Resolve_RegularPath_PrefixesOnWindowsOnly()
    {
        string input = Path.Combine(Path.GetTempPath(), "foo", "bar.txt");
        string resolved = LongPath.Resolve(input);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(@"\\?\" + Path.GetFullPath(input), resolved);
        }
        else
        {
            Assert.Equal(input, resolved);
        }
    }

    [Fact]
    public void Resolve_AlreadyPrefixedPath_IsIdempotentOnWindows()
    {
        // This exact case - resolving a path that's already \\?\-prefixed - was a real bug
        // surface area earlier in this project: naive re-prefixing would double the marker.
        string input = @"\\?\C:\foo\bar.txt";
        string resolved = LongPath.Resolve(input);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(input, resolved);
            Assert.False(resolved.StartsWith(@"\\?\\\?\", StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(input, resolved);
        }
    }

    [Fact]
    public void Resolve_UncPath_UsesUncLongPathForm()
    {
        string input = @"\\server\share\file.txt";
        string resolved = LongPath.Resolve(input);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(@"\\?\UNC\server\share\file.txt", resolved);
        }
        else
        {
            Assert.Equal(input, resolved);
        }
    }

    [Fact]
    public void Resolve_RelativePath_ResolvesAgainstCurrentDirectoryOnWindows()
    {
        string input = Path.Combine("relative", "path.txt");
        string resolved = LongPath.Resolve(input);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(@"\\?\" + Path.GetFullPath(input), resolved);
        }
        else
        {
            Assert.Equal(input, resolved);
        }
    }
}
