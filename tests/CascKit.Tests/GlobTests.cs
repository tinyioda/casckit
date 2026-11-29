using CascKit;

namespace CascKit.Tests;

public class GlobTests
{
    [Theory]
    [InlineData("*", "anything", true)]
    [InlineData("*", "", true)]
    [InlineData("*.txt", "file.txt", true)]
    [InlineData("*.txt", "file.doc", false)]
    [InlineData("*.txt", "archive/file.txt", true)]
    [InlineData("file?.txt", "file1.txt", true)]
    [InlineData("file?.txt", "file12.txt", false)]
    [InlineData("file?.txt", "file.txt", false)]
    [InlineData("sound/*", "sound/ambient/rain.ogg", true)]
    [InlineData("sound/*", "music/theme.ogg", false)]
    [InlineData("FILE.TXT", "file.txt", true)] // case-insensitive
    [InlineData("abc", "abc", true)] // literal, no wildcards
    [InlineData("abc", "abcd", false)]
    [InlineData("a.b", "a.b", true)] // '.' is literal, not regex any-char
    [InlineData("a.b", "axb", false)]
    public void ToRegex_MatchesExpected(string pattern, string input, bool expectedMatch)
    {
        var regex = Glob.ToRegex(pattern);
        Assert.Equal(expectedMatch, regex.IsMatch(input));
    }

    [Fact]
    public void ToRegex_StarMatchesAcrossMultipleSegments()
    {
        var regex = Glob.ToRegex("a/*/c");
        Assert.Matches(regex, "a/b/c");
        Assert.Matches(regex, "a/b/extra/c");
        Assert.DoesNotMatch(regex, "a/c");
    }

    [Fact]
    public void ToRegex_IsAnchoredToFullString()
    {
        var regex = Glob.ToRegex("file.txt");
        Assert.DoesNotMatch(regex, "prefix_file.txt");
        Assert.DoesNotMatch(regex, "file.txt_suffix");
    }
}
